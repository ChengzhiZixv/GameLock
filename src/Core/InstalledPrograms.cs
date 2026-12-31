using System.Text.RegularExpressions;

namespace GameLock.Core;

/// <summary>Finds the programs in the Start menu, so the user can tick them instead of looking for files. Reads only; nothing leaves the computer.</summary>
public static class InstalledPrograms
{
    static readonly string[] Helpers = ["unins", "卸载", "help", "帮助", "readme", "website", "官网", "修复", "repair"];

    public static List<LimitItem> Find() => From(new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs }.Select(Environment.GetFolderPath)
        .Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })), Resolve, ExeInfoReader.Read);

    public static List<LimitItem> From(IEnumerable<string> links, Func<string, (string Target, string Arguments)?> resolve, Func<string, ExeInfo> info)
    {
        var found = new List<LimitItem>();
        foreach (var link in links)
        {
            var title = Path.GetFileNameWithoutExtension(link);
            if (Helpers.Any(h => title.Contains(h, StringComparison.OrdinalIgnoreCase)) || resolve(link) is not { } to) continue;
            var path = Started(to.Target, to.Arguments);
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Helpers.Any(h => Path.GetFileName(path).Contains(h, StringComparison.OrdinalIgnoreCase)) || !File.Exists(path)) continue;
            if (path.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase)) continue; // listed as Steam games
            var i = info(path);
            if (!Protected.Is(path, i, Paths.WindowsDir, Install.ProgramDir)) found.Add(new(LimitKind.Program, Path.GetFileName(path), i.ProductName, title));
        }
        return [.. found.DistinctBy(p => p.Key).OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Some programs are started through an updater ("Update.exe --processStart Discord.exe"). What then runs is the newest version beside it.</summary>
    static string Started(string target, string arguments)
    {
        if (Regex.Match(arguments, "--processStart[= ]+\"?([^\"\\\\/]+?\\.exe)", RegexOptions.IgnoreCase) is not { Success: true } m || Path.GetDirectoryName(target) is not { } dir || !Directory.Exists(dir)) return target;
        return Directory.EnumerateDirectories(dir, "app-*").Select(d => Path.Combine(d, m.Groups[1].Value)).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() ?? target;
    }

    static dynamic? _shell;
    static (string, string)? Resolve(string link)
    {
        try
        {
            _shell ??= Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            var s = _shell!.CreateShortcut(link);
            return ((string)s.TargetPath, (string)s.Arguments);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or ArgumentException or UnauthorizedAccessException) { return null; }
    }
}
