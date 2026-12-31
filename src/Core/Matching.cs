using System.Diagnostics;

namespace GameLock.Core;

public sealed record ProgramMark(string FileName, string ProductName, DateTime? AddedUtc);

public interface ITargetPolicy
{
    /// <summary>Whether this executable must not run while locked.</summary>
    bool IsBlocked(string? path);
    /// <summary>Folders to scan for executables.</summary>
    IReadOnlyList<string> ScanRoots();
}

public sealed record ExeInfo(string ProductName, string OriginalFileName, string Company);

public static class ExeInfoReader
{
    public static ExeInfo Read(string path)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path);
            return new((v.ProductName ?? "").Trim(), (v.OriginalFilename ?? "").Trim(), (v.CompanyName ?? "").Trim());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new("", "", ""); }
    }
}

public static class Paths
{
    public static string Trim(string p) => p.TrimEnd('\\', '/');
    public static bool IsUnder(string path, string folder) =>
        path.StartsWith(Trim(folder) + "\\", StringComparison.OrdinalIgnoreCase);
    public static string WindowsDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
}

public static class Protected
{
    static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe","msedge.exe","firefox.exe","opera.exe","brave.exe","vivaldi.exe","iexplore.exe","arc.exe","chromium.exe",
        "360se.exe","360chrome.exe","360chromex.exe","qqbrowser.exe","sogouexplorer.exe","liebao.exe","2345explorer.exe","ucbrowser.exe","doubao.exe","tor.exe",
        "code.exe","code - insiders.exe","vscodium.exe","cursor.exe","devenv.exe",
        "python.exe","pythonw.exe","py.exe","pyw.exe","python3.exe",
        "cmd.exe","powershell.exe","powershell_ise.exe","pwsh.exe","wt.exe","windowsterminal.exe","openconsole.exe","conhost.exe",
        "bash.exe","sh.exe","mintty.exe","git-bash.exe","git-cmd.exe","wsl.exe","alacritty.exe","wezterm-gui.exe","explorer.exe",
        "claude.exe","gamelock.exe","gamelock.service.exe","gamelock.setup.exe","gamelock.keyhelper.exe",
    };
    static readonly string[] Products =
    [
        "Microsoft® Windows® Operating System", "Windows Terminal", "Google Chrome", "Chromium", "Microsoft Edge", "Firefox", "Opera", "Brave Browser",
        "Vivaldi", "Internet Explorer", "Visual Studio Code", "Python", "PowerShell", "Claude", "GameLock"
    ];

    // Security software must always be able to run.
    static readonly string[] SecurityMakers = ["huorong", "火绒", "360.cn", "qihoo", "奇虎", "kaspersky", "eset", "avast", "avg tech", "bitdefender", "mcafee", "norton", "symantec", "malwarebytes", "kingsoft security"];

    public static bool Is(string path, ExeInfo info, string windowsDir, string installDir) =>
        Paths.IsUnder(path, windowsDir) || Paths.IsUnder(path, installDir)
        || Names.Contains(Path.GetFileName(path))
        || Names.Contains(info.OriginalFileName)
        || SecurityMakers.Any(m => info.Company.Contains(m, StringComparison.OrdinalIgnoreCase) || path.Contains(@"\" + m, StringComparison.OrdinalIgnoreCase))
        || Products.Any(p => info.ProductName.Equals(p, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Steam games the user chose to leave open at every hour.</summary>
public static class Allowed
{
    const string Common = @"\steamapps\common\";
    // Steam's shared runtime installers: an update of an allowed game may need them.
    public const string Shared = "Steamworks Shared";

    /// <summary>Whether the program belongs to the game in this folder below steamapps\common.</summary>
    public static bool InGame(string path, string game) =>
        path.IndexOf(Common, StringComparison.OrdinalIgnoreCase) is >= 0 and var i && path[(i + Common.Length)..].StartsWith(game + "\\", StringComparison.OrdinalIgnoreCase);

    public static bool Is(string path, IEnumerable<string> games)
    {
        int i = path.IndexOf(Common, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return false;
        var rest = path[(i + Common.Length)..];
        return games.Any(g => rest.StartsWith(g + "\\", StringComparison.OrdinalIgnoreCase))
            || rest.StartsWith(Shared + @"\_CommonRedist\", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class TargetPolicy(
    Func<string?> steamRoot, IReadOnlyList<string> allowedGames, Func<IReadOnlyList<ProgramMark>> marks, Func<string, ExeInfo> info,
    string windowsDir, string installDir) : ITargetPolicy
{
    public bool IsBlocked(string? path)
    {
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        if (Paths.IsUnder(path, windowsDir)) return false;

        // Steam itself stays usable, because allowed games start through it.
        if (path.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) && !Allowed.Is(path, allowedGames)) return true;

        // Marks come last and win over the allowance: the owner may always lock more.
        var name = Path.GetFileName(path);
        var candidates = marks().Where(m => m.FileName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (candidates.Count == 0) return false;
        var i = info(path);
        return candidates.Any(m => m.ProductName.Equals(i.ProductName, StringComparison.OrdinalIgnoreCase))
            && !Protected.Is(path, i, windowsDir, installDir);
    }

    public IReadOnlyList<string> ScanRoots() => SteamLocator.Roots(steamRoot());
}

public static class SteamLocator
{
    public static string? InstallPath()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
            return k?.GetValue("InstallPath") is string s && s.Length > 3 ? Path.GetFullPath(Paths.Trim(s)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { return null; }
    }

    /// <summary>Each library's steamapps\common, and the usual library places on every fixed drive.</summary>
    public static IReadOnlyList<string> Roots(string? steam)
    {
        var roots = new List<string>();
        if (steam is not null)
        {
            roots.Add(Path.Combine(steam, "steamapps", "common"));
            foreach (var lib in Libraries(steam)) roots.Add(Path.Combine(lib, "steamapps", "common"));
        }
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.DriveType != DriveType.Fixed) continue;
            foreach (var guess in new[] { "SteamLibrary", "Steam", @"Games\Steam", @"Games\SteamLibrary", @"Program Files (x86)\Steam", @"Program Files\Steam" })
                roots.Add(Path.Combine(d.Name, guess, "steamapps", "common"));
        }
        var distinct = roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return distinct.Where(r => !distinct.Any(o => o.Length < r.Length && Paths.IsUnder(r, o))).ToList();
    }

    static IEnumerable<string> Libraries(string steam)
    {
        string text;
        try { text = File.ReadAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            var p = m.Groups[1].Value.Replace(@"\\", @"\");
            // Local drives only: the service must not be steered to a network share.
            if (p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '\\') yield return p;
        }
    }
}
