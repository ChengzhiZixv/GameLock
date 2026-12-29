using GameLock.Core;
namespace GameLock.Tests;

public class InstallGuardTests : IDisposable
{
    readonly TempDir _d = new(); readonly string _common; public void Dispose() { Guard().RemoveAll(); _d.Dispose(); }
    public InstallGuardTests()
    {
        _common = Path.Combine(_d.Path, "steamapps", "common"); _d.File(@"steamapps\common\Stardew Valley\a.exe"); _d.File(@"steamapps\common\VRChat\VRChat.exe"); _d.File(@"steamapps\common\Diablo IV\left.txt"); _d.File(@"steamapps\common\Half\x");
        Manifest(1, "Stardew Valley", 4); Manifest(2, "VRChat", 4); Manifest(3, "Half", 1026); // Half: download not finished
    }
    void Manifest(int id, string dir, int flags) => File.WriteAllText(Path.Combine(_d.Path, "steamapps", $"appmanifest_{id}.acf"), $"\"AppState\"\n{{\n\t\"StateFlags\"\t\t\"{flags}\"\n\t\"installdir\"\t\t\"{dir}\"\n}}");
    InstallGuard Guard() { var s = Sch.Store(Path.Combine(_d.Path, "state")); return new(["VRChat"], s.Journal("a.json"), s.Journal("b.json"), s.LoadAllowedGames, s.SaveAllowedGames); }
    string P(string rel) => Path.Combine(_common, rel);
    static void Refused(Action a) => Assert.Throws<UnauthorizedAccessException>(a);

    [Fact] public void New_games_cannot_be_installed_but_existing_ones_can_update()
    {
        var before = Directory.GetDirectories(_common).Append(_common).ToDictionary(p => p, NtfsDenyAcl.RawSddl); var g = Guard(); g.Apply([_common], _common); g.Apply([_common], _common);
        Refused(() => Directory.CreateDirectory(P("New Game")));
        Refused(() => File.WriteAllText(P(@"Diablo IV\game.exe"), "x")); Refused(() => Directory.CreateDirectory(P(@"Diablo IV\data"))); Refused(() => File.WriteAllText(P(@"Half\y"), "x"));
        foreach (var ok in new[] { "Stardew Valley", "VRChat" }) { File.WriteAllText(P(ok + @"\new.bin"), "x"); Directory.CreateDirectory(P(ok + @"\newdir")); File.WriteAllText(P(ok + @"\newdir\f"), "x"); File.Delete(P(ok + @"\new.bin")); }
        Assert.Equal("x", File.ReadAllText(P(@"Diablo IV\left.txt")));
        Assert.True(Guard().RemoveAll()); foreach (var (p, s) in before) if (p != P("Steamworks Shared")) Assert.Equal(s, NtfsDenyAcl.RawSddl(p)); Directory.CreateDirectory(P("New Game"));
    }

    [Fact] public void The_list_of_existing_games_is_fixed_at_first_run()
    {
        Guard().Apply([_common], _common); Manifest(3, "Half", 4); Guard().Apply([_common], _common); Refused(() => File.WriteAllText(P(@"Half\y"), "x"));
        Directory.Delete(P("Stardew Valley"), true); Guard().Apply([_common], _common); Refused(() => Directory.CreateDirectory(P("Stardew Valley"))); // removed games cannot come back
    }

    [Fact] public void VRChat_can_be_installed_again()
    {
        Guard().Apply([_common], _common); Directory.Delete(P("VRChat"), true); Guard().Apply([_common], _common);
        Assert.True(Directory.Exists(P("VRChat"))); File.WriteAllText(P(@"VRChat\VRChat.exe"), "x"); Refused(() => Directory.CreateDirectory(P("Another")));
    }

    [Fact] public void Unrelated_folders_are_never_touched() { var other = Path.Combine(_d.Path, "other"); Directory.CreateDirectory(other); Guard().Apply([other], null); Directory.CreateDirectory(Path.Combine(other, "fine")); }
}
