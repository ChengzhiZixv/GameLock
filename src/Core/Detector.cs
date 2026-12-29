using System.Text.RegularExpressions;

namespace GameLock.Core;

/// <param name="Folder">Folder name below steamapps\common.</param>
public sealed record FoundGame(string Name, string Folder);

/// <summary>Finds the Steam games on this computer, for the setup wizard. Reads only; nothing leaves the computer.</summary>
public static class Detector
{
    public static List<FoundGame> SteamGames(IEnumerable<string> commons)
    {
        var games = new List<FoundGame>();
        foreach (var common in commons)
        {
            var apps = Path.GetDirectoryName(common);
            if (apps is null || !Directory.Exists(apps)) continue;
            foreach (var f in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                string text;
                try { text = File.ReadAllText(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                string Value(string k) => Regex.Match(text, "\"" + k + "\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"").Groups[1].Value.Replace("\\\"", "\"").Replace(@"\\", @"\");
                var folder = Value("installdir");
                // State flag 4 means fully installed.
                if (!int.TryParse(Value("StateFlags"), out int flags) || (flags & 4) == 0) continue;
                if (folder.Length == 0 || folder.Equals(Allowed.Shared, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(Path.Combine(common, folder))) continue;
                games.Add(new(Value("name") is { Length: > 0 } n ? n : folder, folder));
            }
        }
        return [.. games.DistinctBy(g => g.Folder, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
}
