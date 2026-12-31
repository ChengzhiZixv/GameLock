using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameLock.Core;

public sealed record PolicyValue(string Key, string Name, string Data);
public sealed record SiteJournal(List<PolicyValue> Values, List<string> CreatedKeys);

public static partial class Sites
{
    // Blocking any of these would cut off trusted time (a lock that never opens) or Claude.
    static readonly string[] Needed =
    [
        "www.microsoft.com", "www.cloudflare.com", "www.apple.com", "www.google.com", "www.baidu.com", "www.qq.com",
        "claude.ai", "claude.com", "api.anthropic.com"
    ];
    static readonly HashSet<string> Suffixes = ["com.cn", "net.cn", "org.cn", "gov.cn", "edu.cn", "ac.cn", "com.hk", "com.tw", "co.uk", "ac.uk", "co.jp", "co.kr", "com.au", "github.io"];

    [GeneratedRegex(@"^(?=.{4,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+([a-z]{2,63}|xn--[a-z0-9-]{2,59})$")]
    private static partial Regex Domain();

    /// <summary>Turns an address or domain into a plain domain, or null when it is not one.</summary>
    public static string? Normalize(string? input)
    {
        var s = (input ?? "").Trim().ToLowerInvariant();
        // People paste whole links, sometimes with other words around them.
        if (s.IndexOf("://", StringComparison.Ordinal) is > 0 and var at) s = s[(at + 3)..];
        s = s.Split('/', '?', '#', ':', ' ')[0].Split('@')[^1].Trim('.');
        if (s.StartsWith("www.")) s = s[4..];
        try { s = new IdnMapping().GetAscii(s); } catch (ArgumentException) { return null; }
        return Domain().IsMatch(s) && !Suffixes.Contains(s) ? s : null;
    }

    /// <summary>The site a part belongs to: book.qidian.com gives qidian.com. Stays as it is when the whole site must not be blocked.</summary>
    public static string Whole(string domain)
    {
        var p = domain.Split('.');
        bool two = p.Length > 2 && (Suffixes.Contains(string.Join('.', p[^2..])) || p[^1].Length == 2 && p[^2] is ("com" or "net" or "org" or "gov" or "edu" or "co" or "ac"));
        var whole = string.Join('.', p[^Math.Min(p.Length, two ? 3 : 2)..]);
        return IsNeeded(whole) ? domain : whole;
    }

    public static bool IsNeeded(string domain) => Needed.Any(n => n == domain || n.EndsWith("." + domain, StringComparison.Ordinal));

    /// <summary>The hosts file has no wildcards, so it lists the names people actually open.</summary>
    public static IEnumerable<string> HostNames(string domain) =>
        (domain == "qidian.com" ? ["", "www.", "m.", "book.", "read.", "vipreader.", "my.", "wap.", "h5.", "passport."] : new[] { "", "www.", "m." }).Select(p => p + domain);
}

public interface ISiteBlocker { void Apply(IReadOnlyList<string> domains); bool RemoveAll(); }

/// <summary>
/// Blocks sites in Chrome, Edge and Firefox through their own policy lists, which cover subdomains, private windows and VPNs.
/// The hosts file is a weaker second layer for other programs. Every added value is recorded before it is written.
/// </summary>
public sealed class SiteBlocker(RegistryKey root, string policies, string hostsFile, Func<SiteJournal> load, Action<SiteJournal> save, Action? changed = null) : ISiteBlocker
{
    static readonly (string Key, Func<string, string> Pattern)[] Lists =
    [
        (@"Google\Chrome\URLBlocklist", d => d),
        (@"Microsoft\Edge\URLBlocklist", d => d),
        (@"Mozilla\Firefox\WebsiteFilter\Block", d => $"*://*.{d}/*"),
    ];
    const string Begin = "\r\n# GameLock begin\r\n", End = "# GameLock end\r\n";
    readonly Lock _gate = new();

    public void Apply(IReadOnlyList<string> domains)
    {
        lock (_gate)
        {
            var j = load(); bool added = Withdraw(j, domains);
            foreach (var (list, pattern) in Lists)
            {
                var key = policies + "\\" + list;
                List<string> missing;
                HashSet<string> used;
                using (var k = root.OpenSubKey(key))
                {
                    used = [.. k?.GetValueNames() ?? []];
                    var present = used.Select(n => k!.GetValue(n) as string).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    missing = [.. domains.Select(pattern).Where(p => !present.Contains(p))];
                }
                if (missing.Count == 0) continue;

                var path = policies;
                foreach (var part in list.Split('\\'))
                {
                    path += "\\" + part;
                    using var k = root.OpenSubKey(path);
                    if (k is null && !j.CreatedKeys.Contains(path)) j.CreatedKeys.Add(path);
                }
                var add = new List<PolicyValue>();
                int n = 1;
                foreach (var data in missing)
                {
                    while (!used.Add(n.ToString())) n++;
                    add.Add(new(key, n.ToString(), data));
                }
                j.Values.AddRange(add.Where(v => !j.Values.Contains(v)));
                save(j);
                using var w = root.CreateSubKey(key);
                foreach (var v in add) w.SetValue(v.Name, v.Data, RegistryValueKind.String);
                added = true;
            }
            WriteHosts(domains);
            if (added) changed?.Invoke();
        }
    }

    /// <summary>Takes back our own values for sites no longer listed, which happens when a limited site is opened for its time.</summary>
    bool Withdraw(SiteJournal j, IReadOnlyList<string> domains)
    {
        var wanted = Lists.SelectMany(l => domains.Select(d => (policies + "\\" + l.Key, l.Pattern(d)))).ToHashSet();
        var old = j.Values.Where(v => !wanted.Contains((v.Key, v.Data))).ToList();
        if (old.Count == 0) return false;
        Delete(old);
        j.Values.RemoveAll(old.Contains);
        save(j);
        return true;
    }

    void Delete(IEnumerable<PolicyValue> values)
    {
        foreach (var v in values)
        {
            using var k = root.OpenSubKey(v.Key, true);
            if (k?.GetValue(v.Name) as string == v.Data) k!.DeleteValue(v.Name, false);
        }
    }

    public bool RemoveAll()
    {
        lock (_gate)
        {
            var j = load();
            Delete(j.Values);
            foreach (var c in j.CreatedKeys.OrderByDescending(c => c.Length))
            {
                bool empty;
                using (var k = root.OpenSubKey(c)) empty = k is { ValueCount: 0, SubKeyCount: 0 };
                if (empty) root.DeleteSubKey(c, false);
            }
            save(new([], []));
            WriteHosts([]);
            changed?.Invoke();
            return true;
        }
    }

    void WriteHosts(IReadOnlyList<string> domains)
    {
        var bytes = File.Exists(hostsFile) ? File.ReadAllBytes(hostsFile) : [];
        if (bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..]) return; // UTF-16: Windows ignores such a file anyway
        var now = Encoding.Latin1.GetString(bytes); // one byte per character, so everything else is kept exactly
        var want = Strip(now);
        if (domains.Count > 0) want += Begin + string.Concat(domains.SelectMany(Sites.HostNames).Select(h => $"0.0.0.0 {h}\r\n:: {h}\r\n")) + End;
        if (want == now) return;
        var tmp = hostsFile + ".gamelock";
        File.WriteAllBytes(tmp, Encoding.Latin1.GetBytes(want));
        if (File.Exists(hostsFile)) File.Replace(tmp, hostsFile, null, true); else File.Move(tmp, hostsFile);
    }

    static string Strip(string text)
    {
        int a = text.IndexOf(Begin, StringComparison.Ordinal);
        if (a < 0) return text;
        int b = text.IndexOf(End, a, StringComparison.Ordinal);
        return b < 0 ? text : text.Remove(a, b + End.Length - a);
    }
}

/// <summary>An open Chrome or Edge otherwise notices new policies only after up to 15 minutes. Windows sends them this signal at once.</summary>
public static partial class BrowserPolicies
{
    [System.Runtime.InteropServices.LibraryImport("userenv.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool RefreshPolicyEx([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool machine, uint options);
    public static void Reload() => RefreshPolicyEx(true, 1);
}
