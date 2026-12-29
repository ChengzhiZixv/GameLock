using System.Text.RegularExpressions;

namespace GameLock.Core;

/// <summary>
/// Stops new Steam games from being installed, at all hours, if the user chose so. Steam creates steamapps\common\[game] before it downloads
/// anything, so new folders there are refused. Games present when Game Lock was first installed keep updating normally.
/// Uses the same recorded, exactly reversible permission entries as layer 1.
/// </summary>
public sealed class InstallGuard(IReadOnlyList<string> allowedGames, IJournalStore newFolders, IJournalStore leftovers, Func<IReadOnlyList<string>?> loadAllowed, Action<IReadOnlyList<string>> saveAllowed)
{
    // These may always be installed again: the games left open, and the runtimes Steam installs beside them.
    readonly string[] Always = [.. allowedGames, Allowed.Shared];
    static bool IsCommon(string p) => p.EndsWith(@"\steamapps\common", StringComparison.OrdinalIgnoreCase) && !Paths.IsUnder(p, Paths.WindowsDir);

    readonly Denier _folders = new(new NtfsDenyAcl(NtfsDenyAcl.AddFolder), newFolders, IsCommon);
    readonly Denier _leftovers = new(new NtfsDenyAcl(NtfsDenyAcl.AddFile | NtfsDenyAcl.AddFolder), leftovers, p => Path.GetDirectoryName(p) is { } parent && IsCommon(parent));

    /// <param name="commons">Every existing steamapps\common folder.</param>
    /// <param name="main">The one belonging to the Steam installation itself.</param>
    public void Apply(IReadOnlyList<string> commons, string? main)
    {
        var allowed = loadAllowed();
        if (allowed is null)
        {
            allowed = [.. commons.SelectMany(Installed)];
            saveAllowed(allowed);
        }
        if (main is not null && Directory.Exists(main))
            foreach (var name in Always)
                if (!Directory.Exists(Path.Combine(main, name))) MakeRoom(main, name);

        _folders.Apply(commons);
        var ok = allowed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // An uninstalled game can leave its folder behind, and Steam would reuse it.
        _leftovers.Apply(commons.SelectMany(c => Directory.EnumerateDirectories(c))
            .Where(d => !ok.Contains(d) && !Always.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)));
    }

    void MakeRoom(string main, string name)
    {
        _folders.RemoveAll();
        Directory.CreateDirectory(Path.Combine(main, name));
    }

    static IEnumerable<string> Installed(string common)
    {
        var apps = Path.GetDirectoryName(common)!;
        foreach (var f in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
        {
            var text = File.ReadAllText(f);
            var dir = Regex.Match(text, "\"installdir\"\\s+\"([^\"\\\\/]+)\"").Groups[1].Value;
            // State flag 4 means fully installed; a half-finished download does not count.
            bool done = int.TryParse(Regex.Match(text, "\"StateFlags\"\\s+\"(\\d+)\"").Groups[1].Value, out int flags) && (flags & 4) != 0;
            if (done && dir.Length > 0 && Directory.Exists(Path.Combine(common, dir))) yield return Path.Combine(common, dir);
        }
    }

    public bool RemoveAll() => _folders.RemoveAll() & _leftovers.RemoveAll();
}
