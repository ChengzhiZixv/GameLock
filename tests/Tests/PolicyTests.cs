using System.Diagnostics; using System.Text.Json;
using GameLock.Core;
namespace GameLock.Tests;

public class PolicyTests
{
    const string Steam = @"C:\Program Files (x86)\Steam", Win = @"C:\Windows", Install = @"C:\Program Files\GameLock";
    readonly List<ProgramMark> _marks = []; readonly Dictionary<string, ExeInfo> _info = new(StringComparer.OrdinalIgnoreCase);
    ExeInfo Info(string p) => _info.GetValueOrDefault(p) ?? new("", "", "");
    TargetPolicy Policy() => new(() => Steam, ["VRChat"], () => _marks, Info, Win, Install);

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", false)] [InlineData(@"D:\SteamLibrary\steamapps\common\VRChat\VRChat.exe", false)] [InlineData(@"d:\steamlibrary\STEAMAPPS\common\vrchat\Launch.exe", false)]
    [InlineData(@"D:\SteamLibrary\steamapps\common\VRChat\EasyAntiCheat\EasyAntiCheat_EOS_Setup.exe", false)] [InlineData(@"D:\SteamLibrary\steamapps\common\Steamworks Shared\_CommonRedist\vcredist\x.exe", false)]
    [InlineData(@"D:\SteamLibrary\steamapps\common\VRChat Fake\VRChat.exe", true)] [InlineData(@"D:\SteamLibrary\steamapps\common\Other\VRChat.exe", true)]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\YiXianPai\YiXianPai.exe", true)]
    [InlineData(@"C:\Program Files (x86)\Steam\bin\cef\cef.win64\steamwebhelper.exe", false)] [InlineData(@"C:\Program Files (x86)\Steam\uninstall.exe", false)]
    [InlineData(@"E:\Games\SteamLibrary\steamapps\common\Some Game\game.exe", true)] [InlineData(@"D:\x\STEAMAPPS\Common\g\uninstall.exe", true)]
    [InlineData(@"C:\Program Files (x86)\SteamVR Tools\tool.exe", false)] [InlineData(@"D:\steamapps\commonplace\a.exe", false)]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", false)] [InlineData(@"C:\Users\a\AppData\Local\Programs\Microsoft VS Code\Code.exe", false)]
    [InlineData(@"C:\Users\a\AppData\Local\AnthropicClaude\claude.exe", false)] [InlineData(@"C:\Windows\explorer.exe", false)]
    [InlineData(@"C:\Windows\Temp\steamapps\common\x\x.exe", false)] [InlineData(@"C:\Program Files (x86)\Steam\readme.txt", false)] [InlineData(null, false)] [InlineData("", false)]
    public void Path_matching(string? path, bool blocked) => Assert.Equal(blocked, Policy().IsBlocked(path));

    [Fact] public void Mark_follows_a_moved_program_but_not_a_namesake()
    {
        _marks.Add(new("Game.exe", "Fun Game", null)); _info[@"D:\new place\GAME.exe"] = new("Fun Game", "", ""); _info[@"D:\work\game.exe"] = new("Work Tool", "", "");
        Assert.True(Policy().IsBlocked(@"D:\new place\GAME.exe")); Assert.False(Policy().IsBlocked(@"D:\work\game.exe"));
    }

    [Fact] public void A_mark_can_still_lock_VRChat()
    {
        const string v = @"D:\SteamLibrary\steamapps\common\VRChat\VRChat.exe"; Assert.False(Policy().IsBlocked(v)); _marks.Add(new("VRChat.exe", "", null)); Assert.True(Policy().IsBlocked(v));
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\notepad.exe", "", "")] [InlineData(@"D:\a\chrome.exe", "", "")] [InlineData(@"D:\a\msedge.exe", "", "")] [InlineData(@"D:\a\firefox.exe", "", "")]
    [InlineData(@"D:\a\Code.exe", "", "")] [InlineData(@"D:\a\python.exe", "", "")] [InlineData(@"D:\a\WindowsTerminal.exe", "", "")] [InlineData(@"D:\a\pwsh.exe", "", "")]
    [InlineData(@"D:\a\claude.exe", "", "")] [InlineData(@"C:\Program Files\GameLock\GameLock.exe", "", "")]
    [InlineData(@"D:\a\renamed.exe", "Google Chrome", "")] [InlineData(@"D:\a\renamed.exe", "", "chrome.exe")] [InlineData(@"D:\a\renamed.exe", "Claude", "")] [InlineData(@"C:\Program Files\Huorong\Sysdiag\bin\HipsMain.exe", "", "")]
    public void Protected_programs(string path, string product, string original) => Assert.True(Protected.Is(path, new(product, original, ""), Win, Install));
    [Fact] public void Ordinary_program_is_not_protected() => Assert.False(Protected.Is(@"D:\Games\Foo\foo.exe", new("Foo", "foo.exe", "Bar"), Win, Install));
    [Fact] public void A_mark_never_matches_a_protected_program() { _marks.Add(new("chrome.exe", "", null)); Assert.False(Policy().IsBlocked(@"D:\a\chrome.exe")); }
}

/// <summary>Engine and pipe requests with fake clock, fake processes and a real state folder.</summary>
public class EngineTests : IDisposable
{
    readonly TempDir _d = new(); readonly FakeMono _mono = new(); readonly FakeClock _clock = new() { UtcNow = Z.Utc("2027-03-01 21:00", Z.La) };
    DailyLimits _limits = null!; readonly FakeZone _zone = new(Z.La); readonly FakeProcesses _procs = new(); readonly FakeDenier _denier = new(); int _siteChanges;
    static readonly byte[] Key = new byte[32]; FileStateStore _store; Engine _engine; RequestHandler _handler; readonly string _game;
    const string Game = @"D:\steamapps\common\G\g.exe";

    public EngineTests() { _game = _d.File(@"lib\steamapps\common\G\g.exe"); (_store, _engine, _handler) = Build(); }
    public void Dispose() => _d.Dispose();
    (FileStateStore, Engine, RequestHandler) Build()
    {
        var s = Sch.Store(Path.Combine(_d.Path, "state"));
        var p = new TargetPolicy(() => null, s.Rules.AllowedGames, () => s.Marks, ExeInfoReader.Read, Paths.WindowsDir, @"C:\Program Files\GameLock");
        var scan = new FakePolicy(p.IsBlocked, Path.Combine(_d.Path, "lib"));
        var e = new Engine(_clock, _zone, s, scan, _denier, _procs, _mono, _ => { });
        _limits = new(s, _clock, _zone, _mono, _procs, ExeInfoReader.Read, (path, i) => Protected.Is(path, i, Paths.WindowsDir, @"C:\Program Files\GameLock"), path => e.Announce(path, daily: true), () => _siteChanges++);
        return (s, e, new(e, s, _clock, new(Key, _clock, s.LoadAttempts, s.SaveAttempts), ExeInfoReader.Read, Paths.WindowsDir, @"C:\Program Files\GameLock", new(_clock, s.LoadUninstall, s.SaveUninstall), new(s, _clock, _zone), _limits, () => _siteChanges++));
    }
    Reply Send(object o) => _handler.Handle(JsonSerializer.Serialize(o));

    [Fact] public void Denies_before_terminating_and_reopens()
    {
        _procs.Running[10] = Game; _procs.Running[11] = @"C:\Program Files\Google\Chrome\Application\chrome.exe"; _procs.Running[12] = null;
        _engine.Enforce(); Assert.Empty(_procs.Killed); Assert.Empty(_denier.Denied);
        _clock.UtcNow = Z.Utc("2027-03-01 22:00", Z.La); _procs.OnKill = () => Assert.Contains(_game, _denier.Denied);
        _engine.Enforce(); Assert.Equal([Game], _procs.Killed); Assert.Contains(11, _procs.Running.Keys); Assert.Contains(12, _procs.Running.Keys);
        Assert.Single(_engine.RecentBlocks);
        _clock.UtcNow = Z.Utc("2027-03-02 20:00", Z.La); _procs.Running[13] = Game; _engine.Enforce(); Assert.Empty(_denier.Denied); Assert.Single(_procs.Killed);
    }

    [Fact] public void New_process_is_caught_on_the_next_quick_pass_and_new_files_on_rescan()
    {
        _clock.UtcNow = null; _engine.Enforce(); _engine.Rescan();
        _mono.Advance(TimeSpan.FromMilliseconds(200)); _procs.Running[20] = Game; _engine.Enforce(); Assert.Equal([Game], _procs.Killed);
        var n = _d.File(@"lib\steamapps\common\New\new.exe"); _engine.Rescan(); /* first follow-up */ _mono.Advance(TimeSpan.FromMinutes(1)); _engine.Rescan(); Assert.Contains(n, _denier.Denied);
    }

    [Fact] public void Losing_time_locks_at_once() { _engine.Enforce(); _procs.Running[5] = Game; _clock.UtcNow = null; _engine.Enforce(); Assert.Equal([Game], _procs.Killed); }

    [Fact] public void Zone_change_is_picked_up_within_a_minute_and_keeps_added_locks()
    {
        Assert.False(_engine.IsLocked()); _zone.Current = Z.Get(Z.Cn); _mono.Advance(TimeSpan.FromMinutes(1)); Assert.True(_engine.IsLocked());
        _clock.UtcNow = Z.Utc("2027-03-03 20:00", Z.Cn); Assert.False(_engine.IsLocked());
        Assert.True(Send(new { op = "addLock", start = "2027-03-03T20:00:00", end = "2027-03-03T22:00:00" }).Ok); Assert.True(_engine.IsLocked());
        _zone.Current = Z.Get(Z.La); _mono.Advance(TimeSpan.FromMinutes(1)); _clock.UtcNow = Z.Utc("2027-03-03 21:00", Z.La); Assert.True(_engine.IsLocked());
    }

    [Fact] public void Locks_and_marks_survive_restart_and_reinstall()
    {
        Send(new { op = "addLock", start = "2027-03-01T20:00:00", end = "2027-03-01T22:00:00" }); Assert.True(_engine.IsLocked());
        var dummy = Path.Combine(_d.Path, "marked.exe"); File.Copy(Path.Combine(AppContext.BaseDirectory, "dummy.exe"), dummy); Assert.True(Send(new { op = "addMark", path = dummy }).Ok);
        (_store, _engine, _handler) = Build(); // a reinstall reuses the same state folder
        Assert.True(_engine.IsLocked()); Assert.Single(_store.Locks); Assert.Equal("GameLock Test Dummy", Assert.Single(_store.Marks).ProductName);
        _procs.Running[9] = dummy; _engine.Enforce(); Assert.Equal([dummy], _procs.Killed);
        _clock.UtcNow = Z.Utc("2027-03-02 21:00", Z.La); Assert.False(_engine.IsLocked());
    }

    [Fact] public void No_request_can_remove_or_shorten_a_lock()
    {
        Send(new { op = "addLock", start = "2027-03-01T00:00:00", end = "2027-04-01T00:00:00" });
        var before = _store.Locks[0]; var id = before.Id;
        string[] evil = [
            "", "null", "[]", "{", "{\"op\":null}", "{\"op\":\"unlock\"}", "{\"op\":\"removeLock\",\"id\":\"" + id + "\"}", "{\"op\":\"deleteLock\"}", "{\"op\":\"clear\"}", "{\"op\":\"setLocks\",\"locks\":[]}", "{\"op\":\"removeMark\"}", "{\"op\":\"removeSite\",\"site\":\"qidian.com\"}", "{\"op\":\"setSites\",\"sites\":[]}", "{\"op\":\"allowGame\",\"path\":\"x\"}", "{\"op\":\"stop\"}", "{\"op\":\"setTime\",\"utc\":\"2027-03-01\"}",
            "{\"op\":\"addLock\",\"id\":\"" + id + "\",\"start\":\"2027-03-01T00:00:00\",\"end\":\"2027-03-01T00:01:00\"}", "{\"op\":\"addLock\",\"start\":\"2027-03-05T00:00:00\",\"end\":\"2027-03-02T00:00:00\"}",
            "{\"op\":\"addLock\"}", "{\"op\":\"addLock\",\"start\":\"0001-01-01T00:00:00\",\"end\":\"9999-12-31T00:00:00\"}", "{\"op\":\"addLock\",\"permanent\":false}", "{\"op\":\"status\"}", "{\"op\":\"ADDLOCK\"}", "{\"op\":\"uninstall\",\"code\":\"x\"}", "{\"op\":\"uninstall\"}",
            "{\"op\":\"grace\"}", "{\"op\":\"setHours\"}", "{\"op\":\"setHours\",\"slots\":[]}", "{\"op\":\"setHours\",\"slots\":[null]}", "{\"op\":\"setHours\",\"slots\":[{\"days\":[9],\"from\":\"00:00:00\",\"until\":\"23:00:00\"}]}", "{\"op\":\"resumeUninstall\"}", "{\"op\":\"uninstall\",\"upgrade\":true}" ];
        foreach (var e in evil)
        {
            _handler.Handle(e); Assert.Equal(before, _store.Locks[0]); Assert.Equal(before, Sch.Store(Path.Combine(_d.Path, "state")).Locks[0]);
            for (int day = 1; day < 31; day++) Assert.True(Sch.IsLocked(Z.Utc($"2027-03-{day:00} 21:00", Z.La), Z.Get(Z.La), _store.Locks));
        }
        Assert.Null(_store.LoadUninstall()); Assert.Null(_store.LoadPendingHours()); Assert.Empty(_store.Grace); Assert.Equal(["qidian.com"], _store.BlockedSites);
    }

    [Fact] public void Mark_requests_are_validated()
    {
        foreach (var p in new[] { @"C:\Windows\System32\cmd.exe", @"C:\Windows\explorer.exe", @"\\server\share\a.exe", "relative.exe", @"C:\nope\missing.exe", "", "\0", @"C:\Windows\win.ini" }) Assert.False(Send(new { op = "addMark", path = p }).Ok, p);
        Assert.Empty(_store.Marks);
    }

    static readonly int[] Answers = [0, 1, 2, 3, 0, 1, 2, 3, 0, 3];
    string Valid => Totp.Code(Key, Totp.Step(_clock.UtcNow!.Value));
    Status Now => Send(new { op = "status" }).Status!;

    const string Vr = @"D:\steamapps\common\VRChat\vrchat.exe";
    LimitView Limit(int i = 0) => Now.Limits![i];
    void Run(double minutes) { for (int i = 0; i < minutes * 60; i++) { _mono.Advance(TimeSpan.FromSeconds(1)); if (_clock.UtcNow is { } t) _clock.UtcNow = t.AddSeconds(1); _limits.Tick(); } }

    [Fact] public void A_limited_game_is_closed_when_its_time_is_used_and_comes_back_the_next_day()
    {
        _procs.Running[1] = Vr; _procs.Running[2] = @"D:\steamapps\common\VRChat Tools\x.exe"; _procs.Running[3] = @"C:\Program Files\Google\Chrome\Application\chrome.exe"; _limits.Tick();
        Assert.True(Send(new { op = "setLimit", game = "VRChat", minutes = 10 }).Ok); Run(4); Assert.InRange(Limit().UsedSeconds, 235, 241); Assert.True(Limit().Running); Assert.Empty(_procs.Killed);
        _procs.Running.Remove(1); Run(5); Assert.InRange(Limit().UsedSeconds, 235, 241); Assert.False(Limit().Running); // only time in the game counts
        _procs.Running[4] = Vr; Run(5.8); Assert.Empty(_procs.Killed); Run(0.5); Assert.Equal([Vr], _procs.Killed); Assert.True(Assert.Single(_engine.RecentBlocks).Daily); Assert.Equal([2, 3], _procs.Running.Keys.Order());
        _procs.Running[5] = Vr; _limits.OnProcessStarted(5); _procs.Running[6] = Vr; _limits.Tick(); Assert.Equal(3, _procs.Killed.Count);
        (_store, _engine, _handler) = Build(); _procs.Running[7] = Vr; _limits.Tick(); Assert.Equal(4, _procs.Killed.Count); // a restart gives nothing back
        _clock.UtcNow = Z.Utc("2027-03-01 23:59", Z.La); _procs.Running[8] = Vr; _limits.Tick(); Assert.Equal(5, _procs.Killed.Count);
        _clock.UtcNow = Z.Utc("2027-03-02 00:00", Z.La); _procs.Running[9] = Vr; Run(1); Assert.Equal(5, _procs.Killed.Count); Assert.InRange(Limit().UsedSeconds, 55, 61);
    }

    static readonly object VrItem = new { kind = 0, target = "VRChat", product = "", title = "VRChat" }, GItem = new { kind = 0, target = "G", product = "", title = "G" };

    [Fact] public void Everything_in_a_folder_shares_one_time()
    {
        const string g = @"D:\steamapps\common\G\other.exe", rest = @"D:\steamapps\common\Else\x.exe";
        Assert.True(Send(new { op = "setLimit", folder = " Games ", minutes = 10, items = new[] { VrItem, GItem } }).Ok); Assert.Equal("Games", Limit().Limit.Name);
        _procs.Running[1] = Vr; _procs.Running[3] = rest; Run(4); _procs.Running[2] = g; Run(2); Assert.InRange(Limit().UsedSeconds, 355, 362); // both at once count once
        _procs.Running.Remove(1); Run(3.8); Assert.Empty(_procs.Killed); _procs.Running[4] = Vr; Run(0.5); Assert.Equal([g, Vr], _procs.Killed.Order()); Assert.Equal([3], _procs.Running.Keys);
        _procs.Running[5] = Vr; _limits.OnProcessStarted(5); Assert.Equal(3, _procs.Killed.Count); (_store, _engine, _handler) = Build(); _procs.Running[6] = g; _limits.Tick(); Assert.Equal(4, _procs.Killed.Count); Assert.Equal(2, Limit().Limit.Items!.Count);
        _clock.UtcNow = Z.Utc("2027-03-03 21:00", Z.La); _procs.Running[7] = g; _limits.Tick(); Assert.Equal(4, _procs.Killed.Count);
    }

    [Fact] public void A_game_in_a_folder_still_obeys_its_own_limit_and_other_folders()
    {
        Send(new { op = "setLimit", game = "VRChat", minutes = 5 }); Send(new { op = "setLimit", folder = "A", minutes = 20, items = new[] { VrItem, GItem } }); Send(new { op = "setLimit", folder = "B", minutes = 8, items = new[] { GItem } });
        _procs.Running[1] = Vr; Run(5.2); Assert.Equal([Vr], _procs.Killed); Assert.InRange(Limit(1).UsedSeconds, 298, 303); Assert.Equal(0, Limit(2).UsedSeconds);
        _procs.Running[2] = @"D:\steamapps\common\G\other.exe"; Run(7.8); Assert.Single(_procs.Killed); Run(0.5); Assert.Equal(2, _procs.Killed.Count); Assert.True(Limit(1).LeftSeconds > 0);
    }

    [Fact] public void Putting_into_a_folder_counts_at_once_and_taking_out_waits()
    {
        var t = _clock.UtcNow!.Value; Send(new { op = "setLimit", folder = "A", minutes = 60, items = new[] { VrItem } }); var key = Limit().Limit.Key;
        Send(new { op = "setLimit", key, minutes = 60, items = new[] { VrItem, GItem } }); Assert.Equal(2, Limit().Limit.Items!.Count); Assert.Null(Limit().New);
        Send(new { op = "setLimit", key, minutes = 30, items = new[] { GItem } }); Assert.Equal((2, 60), (Limit().Limit.Items!.Count, Limit().Limit.Minutes)); Assert.Single(Limit().New!.Items!); // stricter time does not hide taking something out
        (_store, _engine, _handler) = Build(); _clock.UtcNow = t.AddHours(6).AddSeconds(-1); _limits.Tick(); Assert.Equal(2, Limit().Limit.Items!.Count);
        _clock.UtcNow = t.AddHours(6); _limits.Tick(); Assert.Equal(("G", 30), (Assert.Single(Limit().Limit.Items!).Target, Limit().Limit.Minutes));
        Send(new { op = "setLimit", key }); Assert.True(Limit().New!.Removes); Assert.Single(Now.Limits!); _clock.UtcNow = t.AddHours(12); _limits.Tick(); Assert.Empty(Now.Limits!);
    }

    [Fact] public void Websites_in_a_folder_share_its_time_and_open_only_when_started()
    {
        object Web(string d) => new { kind = 2, target = d, product = "", title = d }; int[] all = [0, 1, 2, 3, 4, 5, 6];
        Assert.True(Send(new { op = "setLimit", folder = "A", minutes = 10, items = new[] { VrItem, Web("example.com"), Web("example.org") } }).Ok); var key = Limit().Limit.Key; string[] both = ["example.com", "example.org"]; Assert.Equal(both, _limits.ClosedSites);
        _procs.Running[1] = Vr; Run(3); Assert.Equal(both, _limits.ClosedSites); Assert.False(Limit().SitesOpen); Assert.True(Limit().Running); // a game does not open the websites
        Assert.True(Send(new { op = "openSite", key }).Ok); Assert.Empty(_limits.ClosedSites); Run(2); Assert.InRange(Limit().UsedSeconds, 295, 302); // both at once count once
        _procs.Running.Remove(1); Run(2); Assert.InRange(Limit().UsedSeconds, 415, 423); Send(new { op = "closeSite", key }); Assert.Equal(both, _limits.ClosedSites); Run(5); Assert.InRange(Limit().UsedSeconds, 415, 423);
        Send(new { op = "openSite", key }); _procs.Running[2] = Vr; int told = _siteChanges; Run(3.2); Assert.Equal([Vr], _procs.Killed); Assert.Equal(both, _limits.ClosedSites); Assert.True(_siteChanges > told); Assert.False(Send(new { op = "openSite", key }).Ok);
        // Its own limit still counts: the website opens only when both are started.
        _clock.UtcNow = Z.Utc("2027-03-02 12:00", Z.La); Send(new { op = "setLimit", site = "example.com", minutes = 5 }); Send(new { op = "openSite", key }); Assert.Equal(["example.com"], _limits.ClosedSites); Send(new { op = "openSite", key = Limit(1).Limit.Key }); Assert.Empty(_limits.ClosedSites); Run(5.2); Assert.Equal(["example.com"], _limits.ClosedSites);
        // Set hours open and close by themselves; a folder without websites has nothing to start.
        Send(new { op = "setLimit", folder = "B", items = new[] { Web("example.net") }, slots = new[] { Slot(all, 13, 14) } }); _limits.Tick(); Assert.Contains("example.net", _limits.ClosedSites); _clock.UtcNow = Z.Utc("2027-03-02 13:00", Z.La); told = _siteChanges; _limits.Tick(); Assert.DoesNotContain("example.net", _limits.ClosedSites); Assert.True(_siteChanges > told);
        Send(new { op = "setLimit", folder = "C", minutes = 5, items = new[] { GItem } }); Assert.False(Send(new { op = "openSite", key = Limit(3).Limit.Key }).Ok);
        // Taking a website out waits, and until then it stays limited.
        Send(new { op = "closeSite", key }); Send(new { op = "setLimit", key, minutes = 10, items = new[] { VrItem, Web("example.com") } }); Assert.Contains("example.org", _limits.ClosedSites); _clock.UtcNow = _clock.UtcNow!.Value.AddHours(6); _limits.Tick(); Assert.DoesNotContain("example.org", _limits.ClosedSites);
    }

    [Fact] public void Bad_folders_are_refused()
    {
        object Of(string target, int kind = 1, string product = "P") => new { kind, target, product, title = "" };
        object[] bad = [new { op = "setLimit", folder = "A", minutes = 5 }, new { op = "setLimit", folder = "A", minutes = 5, items = Array.Empty<object>() }, new { op = "setLimit", folder = " ", minutes = 5, items = new[] { VrItem } }, new { op = "setLimit", folder = new string('x', 41), minutes = 5, items = new[] { VrItem } },
            new { op = "setLimit", folder = "A", items = new[] { VrItem } }, new { op = "setLimit", folder = "A", minutes = 5, items = new object?[] { null } }, new { op = "setLimit", folder = "A", minutes = 5, items = Enumerable.Range(0, 101).Select(i => Of(i + ".exe")).ToArray() },
            .. new[] { Of("chrome.exe"), Of("x.exe", 1, "Windows Terminal"), Of("gamelock.exe"), Of(@"a\b.exe"), Of("x.txt"), Of("www.microsoft.com", 2, ""), Of("https://example.com/a", 2, ""), Of("example.com", 2), Of("x", 2, ""), Of("A", 3), Of("..", 0), Of("x.exe", 1, null!) }.Select(i => (object)new { op = "setLimit", folder = "A", minutes = 5, items = new[] { VrItem, i } })];
        foreach (var b in bad) Assert.False(Send(b).Ok, b.ToString()); Assert.Empty(Now.Limits!);
        Assert.True(Send(new { op = "setLimit", folder = "A", minutes = 5, items = new[] { VrItem } }).Ok); Assert.False(Send(new { op = "setLimit", folder = "a", minutes = 50, items = new[] { GItem } }).Ok); Assert.Equal(5, Assert.Single(Now.Limits!).Limit.Minutes);
        Send(new { op = "setLimit", game = "G", minutes = 5 }); Assert.False(Send(new { op = "setLimit", key = Limit(1).Limit.Key, minutes = 5, items = new[] { VrItem } }).Ok);
    }

    [Fact] public void Programs_are_found_from_their_shortcuts()
    {
        var dir = Directory.CreateTempSubdirectory("gl-links").FullName;
        try
        {
            string Exe(string name) { var p = Path.Combine(dir, name); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, ""); return p; }
            string update = Exe(@"D\Update.exe"), chat = Exe(@"D\app-1.0\Chat.exe"); Exe(@"D\packages\Chat.exe");
            var links = new Dictionary<string, (string, string)?> { ["Chat"] = (update, "--processStart Chat.exe"), ["Zed"] = (Exe("zed.exe"), ""), ["Zed again"] = (Exe("zed.exe"), "-x"), ["Uninstall Zed"] = (Exe("zed2.exe"), ""), ["Other"] = (Exe("unins000.exe"), ""),
                ["Chrome"] = (Exe("chrome.exe"), ""), ["Gone"] = (Path.Combine(dir, "gone.exe"), ""), ["Page"] = ("https://example.com", ""), ["Broken"] = null, ["Steam game"] = (Exe(@"steamapps\common\G\g.exe"), "") };
            var found = InstalledPrograms.From(links.Keys.Select(k => k + ".lnk"), l => links[l[..^4]], p => new(Path.GetFileNameWithoutExtension(p), "", ""));
            Assert.Equal([("Chat", "Chat.exe"), ("Zed", "zed.exe")], found.Select(f => (f.Title, f.Target)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact] public void A_limit_never_opens_anything()
    {
        Send(new { op = "setLimit", game = "G", minutes = 600 }); _clock.UtcNow = Z.Utc("2027-03-01 23:00", Z.La); _procs.Running[1] = Game; _limits.Tick(); _engine.Enforce(); Assert.Equal([Game], _procs.Killed); Assert.Contains(_game, _denier.Denied);
        Assert.False(Send(new { op = "setLimit", site = "https://book.qidian.com/x", minutes = 60 }).Ok); Assert.False(Send(new { op = "openSite", key = "site|qidian.com|" }).Ok); Assert.Single(Now.Limits!); Assert.Empty(_limits.ClosedSites);
        Send(new { op = "setLimit", site = "example.com", minutes = 60 }); Send(new { op = "addSite", site = "example.com" }); Assert.False(Send(new { op = "openSite", key = "site|example.com|" }).Ok);
    }

    [Fact] public void Neither_sleep_nor_lost_time_nor_a_moved_time_zone_gives_or_takes_a_day()
    {
        _procs.Running[1] = Vr; Send(new { op = "setLimit", game = "VRChat", minutes = 10 }); Run(2); _mono.Advance(TimeSpan.FromHours(8)); _limits.Tick(); Assert.InRange(Limit().UsedSeconds, 115, 126);
        _clock.UtcNow = null; Run(9); Assert.Equal([Vr], _procs.Killed); _clock.UtcNow = Z.Utc("2027-03-01 21:30", Z.La); _limits.Tick(); Assert.Equal(0, Limit().LeftSeconds);
        _zone.Current = Z.Get(Z.Cn); _procs.Running[2] = Vr; Run(11); Assert.Equal(2, _procs.Killed.Count); // already 2 March in China
        _zone.Current = Z.Get(Z.La); _procs.Running[3] = Vr; _limits.Tick(); Assert.Equal(3, _procs.Killed.Count); _clock.UtcNow = Z.Utc("2027-03-02 12:00", Z.La); _procs.Running[4] = Vr; _limits.Tick(); Assert.Equal(4, _procs.Killed.Count);
        _clock.UtcNow = Z.Utc("2027-03-03 00:01", Z.La); _procs.Running[5] = Vr; _limits.Tick(); Assert.Equal(4, _procs.Killed.Count);
    }

    [Fact] public void Less_time_counts_at_once_and_more_waits_six_hours()
    {
        var t = _clock.UtcNow!.Value; Send(new { op = "setLimit", game = "VRChat", minutes = 60 }); var key = Limit().Limit.Key;
        Send(new { op = "setLimit", game = "vrchat", minutes = 30 }); Assert.Equal(30, Limit().Limit.Minutes); // the same game, not a second limit
        foreach (int more in new[] { 90, 0 })
        {
            Assert.True(Send(new { op = "setLimit", key, minutes = more }).Ok); Assert.Equal((30, (int?)more), (Limit().Limit.Minutes, Limit().New?.Minutes));
        }
        Send(new { op = "setLimit", key, minutes = 30 }); Assert.Null(Limit().New?.Minutes); Send(new { op = "setLimit", key, minutes = 90 }); (_store, _engine, _handler) = Build();
        _clock.UtcNow = t.AddHours(6).AddSeconds(-1); _limits.Tick(); Assert.Equal(30, Limit().Limit.Minutes); _clock.UtcNow = t.AddHours(6); _limits.Tick(); Assert.Equal(90, Limit().Limit.Minutes); Assert.Null(Limit().New?.Minutes);
        Send(new { op = "setLimit", key, minutes = 0 }); _clock.UtcNow = null; Assert.False(Send(new { op = "setLimit", key, minutes = 1000 }).Ok); _limits.Tick(); Assert.Single(Now.Limits!);
        _clock.UtcNow = t.AddHours(12); _limits.Tick(); Assert.Empty(Now.Limits!); (_store, _engine, _handler) = Build(); Assert.Empty(Now.Limits!);
    }

    [Fact] public void A_game_with_its_own_hours_runs_only_in_them()
    {
        int[] all = [0, 1, 2, 3, 4, 5, 6]; DateTime At(string t) => Z.Utc("2027-03-02 " + t, Z.La); _clock.UtcNow = At("12:59"); _procs.Running[1] = Vr;
        Assert.True(Send(new { op = "setLimit", game = "VRChat", slots = new[] { Slot(all, 13, 14), Slot([1], 15, 16) } }).Ok); _limits.Tick(); Assert.Equal([Vr], _procs.Killed); Assert.Equal(0, Limit().LeftSeconds);
        _clock.UtcNow = At("13:00"); _procs.Running[2] = Vr; _limits.Tick(); Assert.Single(_procs.Killed); Assert.Equal(3600, Limit().LeftSeconds); Assert.True(Limit().Running);
        (_store, _engine, _handler) = Build(); _limits.Tick(); Assert.Single(_procs.Killed); _clock.UtcNow = At("14:00"); _limits.Tick(); Assert.Equal(2, _procs.Killed.Count);
        _clock.UtcNow = At("15:30"); _procs.Running[3] = Vr; _limits.OnProcessStarted(3); Assert.Equal(3, _procs.Killed.Count); // Tuesday
        _clock.UtcNow = null; _procs.Running[4] = Vr; _limits.Tick(); Assert.Equal(4, _procs.Killed.Count); // no trusted time: closed
        _clock.UtcNow = Z.Utc("2027-03-02 15:00", Z.La); Send(new { op = "setLimit", game = "G", slots = new[] { Slot(all, 15, 16) } }); _procs.Running[5] = Game; _limits.Tick(); _engine.Enforce(); Assert.Equal(Game, _procs.Killed[^1]); // the general hours still count
    }

    [Fact] public void Changing_own_hours_or_the_kind_of_limit_waits_unless_stricter()
    {
        int[] all = [0, 1, 2, 3, 4, 5, 6]; var t = _clock.UtcNow!.Value; Send(new { op = "setLimit", game = "VRChat", slots = new[] { Slot(all, 13, 16) } }); var key = Limit().Limit.Key;
        Send(new { op = "setLimit", key, slots = new[] { Slot(all, 14, 16) } }); Assert.Null(Limit().New); Assert.Equal(TimeSpan.FromHours(14), Limit().Limit.Slots![0].From);
        Send(new { op = "setLimit", key, slots = new[] { Slot(all, 14, 17) } }); Assert.NotNull(Limit().New!.Slots); Assert.Equal(TimeSpan.FromHours(16), Limit().Limit.Slots![0].Until);
        Send(new { op = "setLimit", key, slots = new[] { Slot(all, 14, 16) } }); Assert.Null(Limit().New); // the present hours again: withdrawn
        Send(new { op = "setLimit", key, minutes = 60 }); Assert.Equal(60, Limit().New!.Minutes); Assert.NotNull(Limit().Limit.Slots); (_store, _engine, _handler) = Build();
        _clock.UtcNow = t.AddHours(6); _limits.Tick(); Assert.Equal((60, null), (Limit().Limit.Minutes, Limit().Limit.Slots));
        Send(new { op = "setLimit", key, slots = new[] { Slot(all, 14, 15) } }); Assert.Null(Limit().Limit.Slots); _clock.UtcNow = t.AddHours(12); _limits.Tick(); Assert.NotNull(Limit().Limit.Slots);
        Send(new { op = "setLimit", key }); Assert.True(Limit().New!.Removes); _clock.UtcNow = t.AddHours(18); _limits.Tick(); Assert.Empty(Now.Limits!);
        foreach (var bad in new object[] { Array.Empty<object>(), new object?[] { null }, new[] { Slot([], 1, 2) }, new[] { Slot([9], 1, 2) }, new[] { Slot(all, 3, 3) } }) Assert.False(Send(new { op = "setLimit", game = "VRChat", slots = bad }).Ok); Assert.Empty(Now.Limits!);
    }

    [Fact] public void A_site_with_its_own_hours_opens_and_closes_by_itself()
    {
        _clock.UtcNow = Z.Utc("2027-03-02 12:59", Z.La); Send(new { op = "setLimit", site = "example.com", slots = new[] { Slot([0, 1, 2, 3, 4, 5, 6], 13, 14) } }); _limits.Tick(); Assert.Equal(["example.com"], _limits.ClosedSites); Assert.False(Send(new { op = "openSite", key = Limit().Limit.Key }).Ok);
        int told = _siteChanges; _limits.Tick(); Assert.Equal(told, _siteChanges); _clock.UtcNow = Z.Utc("2027-03-02 13:00", Z.La); _limits.Tick(); Assert.Empty(_limits.ClosedSites); Assert.Equal(told + 1, _siteChanges);
        _clock.UtcNow = Z.Utc("2027-03-02 14:00", Z.La); _limits.Tick(); Assert.Equal(["example.com"], _limits.ClosedSites); Assert.Equal(told + 2, _siteChanges); _clock.UtcNow = null; Assert.Equal(["example.com"], _limits.ClosedSites);
    }

    [Fact] public void A_limited_site_opens_only_while_its_time_runs()
    {
        int told = _siteChanges; Assert.True(Send(new { op = "setLimit", site = "https://www.example.com/a", minutes = 10 }).Ok); Assert.Equal(["example.com"], _limits.ClosedSites); Assert.True(_siteChanges > told); var key = Limit().Limit.Key;
        Run(3); Assert.Equal(0, Limit().UsedSeconds); Assert.True(Send(new { op = "openSite", key }).Ok); Assert.Empty(_limits.ClosedSites); Run(4); Assert.InRange(Limit().UsedSeconds, 235, 241);
        Send(new { op = "closeSite", key }); Assert.Equal(["example.com"], _limits.ClosedSites); Run(3); Assert.InRange(Limit().UsedSeconds, 235, 241);
        Send(new { op = "openSite", key }); (_store, _engine, _handler) = Build(); Assert.Equal(["example.com"], _limits.ClosedSites); // blocked again after a restart
        Send(new { op = "openSite", key }); told = _siteChanges; Run(6.2); Assert.Equal(["example.com"], _limits.ClosedSites); Assert.True(_siteChanges > told); Assert.False(Send(new { op = "openSite", key }).Ok);
        _clock.UtcNow = Z.Utc("2027-03-02 08:00", Z.La); Assert.True(Send(new { op = "openSite", key }).Ok);
    }

    [Fact] public void A_limited_program_is_recognised_by_name_and_product_and_bad_limits_are_refused()
    {
        var dummy = Path.Combine(_d.Path, "app.exe"); File.Copy(Path.Combine(AppContext.BaseDirectory, "dummy.exe"), dummy); var other = _d.File(@"other\app.exe");
        Assert.True(Send(new { op = "setLimit", path = dummy, minutes = 1 }).Ok); Assert.Equal("GameLock Test Dummy", Limit().Limit.Name);
        _procs.Running[1] = dummy; _procs.Running[2] = other; Run(1.2); Assert.Equal([dummy], _procs.Killed);
        object[] bad = [new { op = "setLimit" }, new { op = "setLimit", minutes = 5 }, new { op = "setLimit", game = "..", minutes = 5 }, new { op = "setLimit", game = @"a\b", minutes = 5 }, new { op = "setLimit", game = "New" }, new { op = "setLimit", game = "New", minutes = -1 }, new { op = "setLimit", game = "New", minutes = 1440 },
            new { op = "setLimit", key = "nothing", minutes = 5 }, new { op = "setLimit", key = Limit().Limit.Key, minutes = -5 }, new { op = "setLimit", site = "www.microsoft.com", minutes = 5 }, new { op = "setLimit", site = "x", minutes = 5 }, new { op = "setLimit", path = @"C:\Windows\explorer.exe", minutes = 5 }, new { op = "openSite" }, new { op = "openSite", key = Limit().Limit.Key }];
        foreach (var b in bad) Assert.False(Send(b).Ok, b.ToString()); Assert.Equal(1, Assert.Single(Now.Limits!).Limit.Minutes);
    }

    [Fact] public void Uninstall_needs_all_answers_and_a_valid_code_and_then_six_hours()
    {
        foreach (var bad in new int[]?[] { null, [], Answers[..9], [.. Answers[..9], 4], [.. Answers[..9], -1] }) Assert.False(Send(new { op = "uninstall", code = Valid, answers = bad }).Ok);
        Assert.False(Send(new { op = "uninstall", code = Valid == "00000000" ? "11111111" : "00000000", answers = Answers }).Ok); Assert.Null(_store.LoadUninstall());
        var asked = _clock.UtcNow!.Value; Assert.True(Send(new { op = "uninstall", code = Valid, answers = Answers }).Ok);
        Assert.Equal(asked.AddHours(6), Now.Removal!.DueUtc); Assert.False(Now.Removing); Assert.False(Send(new { op = "uninstall", code = Valid, answers = Answers }).Ok);
        _clock.UtcNow = asked.AddHours(6).AddSeconds(-1); Assert.False(Now.Removing); Assert.True(_engine.IsLocked()); // still enforcing at the end of the wait
        _clock.UtcNow = null; Assert.False(Now.Removing); _clock.UtcNow = asked.AddHours(6); Assert.True(Now.Removing); Assert.False(Send(new { op = "pauseUninstall" }).Ok); Assert.False(Send(new { op = "cancelUninstall" }).Ok);
    }

    [Fact] public void Uninstall_can_be_paused_continued_and_withdrawn_across_restarts()
    {
        var t = _clock.UtcNow!.Value; Assert.False(Send(new { op = "pauseUninstall" }).Ok); Assert.False(Send(new { op = "cancelUninstall" }).Ok);
        Send(new { op = "uninstall", code = Valid, answers = Answers }); _clock.UtcNow = t.AddHours(2); Assert.True(Send(new { op = "pauseUninstall" }).Ok); Assert.False(Send(new { op = "pauseUninstall" }).Ok);
        (_store, _engine, _handler) = Build(); _clock.UtcNow = t.AddDays(3); Assert.False(Now.Removing); Assert.Equal(TimeSpan.FromHours(4), Now.Removal!.Left);
        Assert.True(Send(new { op = "resumeUninstall" }).Ok); Assert.False(Send(new { op = "resumeUninstall" }).Ok); _clock.UtcNow = t.AddDays(3).AddHours(3.9); Assert.False(Now.Removing);
        Assert.True(Send(new { op = "cancelUninstall" }).Ok); _clock.UtcNow = t.AddDays(9); Assert.False(Now.Removing); Assert.Null(Now.Removal); (_store, _engine, _handler) = Build(); Assert.Null(Now.Removal);
    }

    static object Slot(int[] days, int from, int until) => new { days, from = TimeSpan.FromHours(from), until = until == 24 ? "1.00:00:00" : TimeSpan.FromHours(until).ToString() };

    [Fact] public void Stricter_hours_start_at_once_and_looser_ones_wait_six_hours()
    {
        int[] all = [0, 1, 2, 3, 4, 5, 6]; _clock.UtcNow = Z.Utc("2027-03-01 20:30", Z.La); Assert.False(_engine.IsLocked()); var loosening = new Loosening(_store, _clock, _zone);
        Assert.True(Send(new { op = "setHours", slots = new[] { Slot(all, 21, 22) } }).Ok); Assert.True(_engine.IsLocked()); Assert.Null(Now.NewHours);
        Assert.True(Send(new { op = "setHours", slots = new[] { Slot(all, 20, 24) } }).Ok); Assert.True(_engine.IsLocked()); Assert.NotNull(Now.NewHours);
        _clock.UtcNow = Z.Utc("2027-03-02 02:29", Z.La); Assert.False(loosening.ApplyDueHours()); _clock.UtcNow = null; Assert.False(loosening.ApplyDueHours());
        _clock.UtcNow = Z.Utc("2027-03-02 02:30", Z.La); Assert.True(loosening.ApplyDueHours()); Assert.Null(Now.NewHours); _clock.UtcNow = Z.Utc("2027-03-02 23:30", Z.La); Assert.False(_engine.IsLocked());
        Send(new { op = "setHours", slots = new[] { Slot(all, 0, 24) } }); Assert.True(Send(new { op = "cancelHours" }).Ok); _clock.UtcNow = Z.Utc("2027-03-03 12:00", Z.La); Assert.False(loosening.ApplyDueHours()); Assert.True(_engine.IsLocked());
        Send(new { op = "setHours", slots = new[] { Slot(all, 0, 24) } }); Send(new { op = "setHours", slots = new[] { Slot(all, 20, 21) } }); Assert.Null(Now.NewHours); // a stricter choice drops the looser one that was waiting
        (_store, _engine, _handler) = Build(); Assert.Equal(TimeSpan.FromHours(21), Assert.Single(Now.Rules.Hours.Slots).Until); Assert.Equal(["VRChat"], Now.Rules.AllowedGames);
    }

    [Fact] public void Three_exception_days_a_month_and_never_through_an_added_lock()
    {
        _clock.UtcNow = Z.Utc("2027-03-01 10:00", Z.La); Assert.True(_engine.IsLocked()); Assert.Equal(3, Now.GraceLeft);
        Assert.True(Send(new { op = "grace" }).Ok); Assert.False(_engine.IsLocked()); Assert.Equal(2, Now.GraceLeft); Assert.Equal(Z.Utc("2027-03-02 00:00", Z.La), Now.NextChangeUtc); Assert.False(Send(new { op = "grace" }).Ok);
        _clock.UtcNow = Z.Utc("2027-03-01 23:59", Z.La); Assert.False(_engine.IsLocked()); _clock.UtcNow = Z.Utc("2027-03-02 00:00", Z.La); Assert.True(_engine.IsLocked());
        Send(new { op = "addLock", start = "2027-03-02T00:00:00", end = "2027-03-03T00:00:00" }); Assert.False(Send(new { op = "grace" }).Ok); Assert.Equal(2, Now.GraceLeft);
        foreach (var d in new[] { "2027-03-05", "2027-03-14" }) { _clock.UtcNow = Z.Utc(d + " 09:00", Z.La); Assert.True(Send(new { op = "grace" }).Ok); }
        (_store, _engine, _handler) = Build(); _clock.UtcNow = Z.Utc("2027-03-20 09:00", Z.La); Assert.Equal(0, Now.GraceLeft); Assert.False(Send(new { op = "grace" }).Ok); Assert.True(_engine.IsLocked());
        _clock.UtcNow = Z.Utc("2027-04-01 09:00", Z.La); Assert.Equal(3, Now.GraceLeft); Assert.True(Send(new { op = "grace" }).Ok);
        Send(new { op = "addLock", start = "2027-04-01T00:00:00", end = "2027-04-02T00:00:00" }); Assert.True(_engine.IsLocked()); // a lock added later wins over the exception
        _clock.UtcNow = null; Assert.False(Send(new { op = "grace" }).Ok); Assert.Equal(0, Now.GraceLeft);
    }

    [Fact] public void Unreadable_lock_file_keeps_everything_locked()
    {
        Send(new { op = "addLock", start = "2027-03-01T20:00:00", end = "2027-03-01T22:00:00" });
        var f = Path.Combine(_d.Path, "state", "locks.json"); File.WriteAllText(f, "garbage"); File.WriteAllText(f + ".bak", "garbage");
        (_store, _engine, _handler) = Build(); _clock.UtcNow = Z.Utc("2027-05-01 21:00", Z.La); Assert.True(_engine.IsLocked());
    }
}
