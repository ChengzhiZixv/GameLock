using GameLock.Core;
namespace GameLock.Tests;

public class UserRulesTests : IDisposable
{
    readonly TempDir _d = new(); public void Dispose() => _d.Dispose();
    static UserRules R(double from = 20, double until = 22, string game = "G", string site = "example.com") => new(new(new(2027, 1, 1), TimeSpan.FromHours(from), TimeSpan.FromHours(until)), [game], false, [site]);

    [Fact] public void Bad_choices_are_refused()
    {
        Assert.Null(R().Problem()); Assert.Null(R(0, 24).Problem());
        foreach (var bad in new[] { R(22, 20), R(20, 20), R(20, 20.1), R(-1, 3), R(20, 25), R(game: ".."), R(game: @"a\b"), R(game: ""), R(site: "not a site"), R(site: "WWW.x.com"), R(site: "google.com") }) { Assert.NotNull(bad.Problem()); Assert.Throws<ArgumentException>(() => FileStateStore.WriteRules(_d.Path, bad)); }
    }

    [Fact] public void Rules_are_written_once_and_kept()
    {
        FileStateStore.WriteRules(_d.Path, R()); Assert.Throws<InvalidOperationException>(() => FileStateStore.WriteRules(_d.Path, R(0, 24)));
        var s = new FileStateStore(_d.Path); Assert.False(s.Damaged); Assert.Equal(TimeSpan.FromHours(20), Assert.Single(s.Rules.Hours.Slots).From); Assert.Equal(["G"], s.Rules.AllowedGames); Assert.Equal(["example.com"], s.BlockedSites);
        s.AddSite("other.com"); Assert.Equal(["example.com", "other.com"], new FileStateStore(_d.Path).BlockedSites);
    }

    [Theory] [InlineData(null)] [InlineData("garbage")] [InlineData("{}")] [InlineData("{\"Hours\":{\"FirstOpenLocal\":\"2020-01-01T00:00:00\",\"From\":\"22:00:00\",\"Until\":\"20:00:00\"},\"AllowedGames\":[],\"ForbidInstalls\":false,\"Sites\":[]}")]
    public void Missing_or_broken_rules_mean_locked(string? content) { if (content is not null) File.WriteAllText(Path.Combine(_d.Path, "rules.json"), content); Assert.True(new FileStateStore(_d.Path).Damaged); }

    [Theory] [InlineData(0, 24)] [InlineData(6.5, 7.25)] [InlineData(22, 24)]
    public void Any_window_agrees_with_a_minute_by_minute_search(double from, double until)
    {
        var h = new Hours(new(2027, 3, 10), TimeSpan.FromHours(from), TimeSpan.FromHours(until)); var tz = Z.Get(Z.La); var rnd = new Random(3);
        for (int run = 0; run < 25; run++)
        {
            var utc = Z.Utc("2027-03-08", Z.La).AddMinutes(rnd.Next(10000)); bool now = Schedule.IsLocked(h, utc, tz, []); var t = utc; int guard = 0;
            do t = t.AddMinutes(1); while (Schedule.IsLocked(h, t, tz, []) == now && guard++ < 20000);
            if (guard < 20000) Assert.Equal(t, Schedule.NextChange(h, utc, tz, [])); else Assert.True(Schedule.NextChange(h, utc, tz, []) is null, "open all day never changes");
        }
    }

    [Fact] public void Freely_added_periods_agree_with_a_minute_by_minute_search()
    {
        var rnd = new Random(7); var tz = Z.Get(Z.La); int far = 0;
        for (int run = 0; run < 60; run++)
        {
            var slots = Enumerable.Range(0, rnd.Next(1, 4)).Select(_ => { int a = rnd.Next(0, 92); return new Slot([.. Enumerable.Range(0, 7).Where(_ => rnd.Next(4) == 0).DefaultIfEmpty(rnd.Next(7))], TimeSpan.FromMinutes(15 * a), TimeSpan.FromMinutes(15 * rnd.Next(a + 1, 97))); }).ToList();
            var h = new Hours(new(2027, 3, 10), slots); Assert.Null(new UserRules(h, [], false, []).Problem());
            var utc = Z.Utc("2027-03-08", Z.La).AddMinutes(rnd.Next(12000)); bool now = Schedule.IsLocked(h, utc, tz, []); var t = utc; int guard = 0;
            do t = t.AddMinutes(1); while (Schedule.IsLocked(h, t, tz, []) == now && guard++ < 20000);
            if (guard < 20000) Assert.Equal(t, Schedule.NextChange(h, utc, tz, [])); if ((t - utc).TotalDays > 2) far++;
        }
        Assert.True(far > 0); // some cases must really cross whole locked days
    }

    [Fact] public void Comparing_hours_joins_overlapping_periods()
    {
        static Hours H(params (int Day, int From, int Until)[] s) => new(new(2027, 1, 1), [.. s.Select(x => new Slot([x.Day], TimeSpan.FromHours(x.From), TimeSpan.FromHours(x.Until)))]);
        Assert.True(Loosening.Within(H((1, 9, 15)), H((1, 8, 12), (1, 12, 16)))); Assert.True(Loosening.Within(H((1, 9, 10), (1, 14, 15)), H((1, 9, 15)))); Assert.True(Loosening.Within(H((1, 9, 15)), H((1, 9, 15), (2, 0, 24))));
        Assert.False(Loosening.Within(H((1, 9, 15)), H((1, 8, 12), (1, 13, 16)))); Assert.False(Loosening.Within(H((2, 9, 10)), H((1, 9, 10)))); Assert.False(Loosening.Within(H((1, 9, 10)) with { FirstOpenLocal = new(2026, 1, 1) }, H((1, 9, 10))));
    }

    [Fact] public void Hours_count_only_between_the_start_and_the_end_date()
    {
        var tz = Z.Get(Z.La); var h = new Hours(DateTime.MinValue, [new([0, 1, 2, 3, 4, 5, 6], TimeSpan.FromHours(20), TimeSpan.FromHours(22))], new(2027, 3, 1), new(2027, 3, 11)); // last day is March 10
        bool Locked(string local) => Schedule.IsLocked(h, Z.Utc(local, Z.La), tz, []);
        Assert.False(Locked("2027-02-28 23:59")); Assert.True(Locked("2027-03-01 00:00")); Assert.False(Locked("2027-03-05 21:00")); Assert.True(Locked("2027-03-10 23:59")); Assert.False(Locked("2027-03-11 00:00")); Assert.False(Locked("2028-01-01 12:00"));
        Assert.True(Schedule.IsLocked(h, null, tz, [])); // no trusted time still means locked
        Assert.Equal(Z.Utc("2027-03-01 00:00", Z.La), Schedule.NextChange(h, Z.Utc("2027-01-05 12:00", Z.La), tz, [])); Assert.Equal(Z.Utc("2027-03-11 00:00", Z.La), Schedule.NextChange(h, Z.Utc("2027-03-10 22:30", Z.La), tz, [])); Assert.Null(Schedule.NextChange(h, Z.Utc("2027-03-11 00:00", Z.La), tz, []));
        var added = Schedule.MakeRange(new(2027, 4, 1), new(2027, 4, 2), tz, null); Assert.True(Schedule.IsLocked(h, Z.Utc("2027-04-01 12:00", Z.La), tz, [added])); Assert.Equal(Z.Utc("2027-04-01 00:00", Z.La), Schedule.NextChange(h, Z.Utc("2027-03-20 00:00", Z.La), tz, [added]));
        var open = h with { EndLocal = null }; Assert.True(Schedule.IsLocked(open, Z.Utc("2060-01-01 12:00", Z.La), tz, [])); Assert.Equal(Z.Utc("2060-01-01 20:00", Z.La), Schedule.NextChange(open, Z.Utc("2060-01-01 12:00", Z.La), tz, []));
        Assert.False(Loosening.Within(h, open)); Assert.False(Loosening.Within(h with { StartLocal = new(2027, 3, 2) }, h)); Assert.True(Loosening.Within(h, h));
        Assert.Null(new UserRules(h, [], false, []).Problem()); Assert.NotNull(new UserRules(h with { EndLocal = h.StartLocal }, [], false, []).Problem()); Assert.NotNull(new UserRules(h with { EndLocal = new(2027, 2, 1) }, [], false, []).Problem());
    }

    [Fact] public void Start_and_end_dates_survive_a_restart()
    {
        var h = new Hours(DateTime.MinValue, [new([1], TimeSpan.FromHours(20), TimeSpan.FromHours(24))], new(2027, 3, 1), new(2027, 3, 11)); FileStateStore.WriteRules(_d.Path, new(h, [], false, []));
        var s = new FileStateStore(_d.Path); Assert.False(s.Damaged); Assert.Equal((h.FirstOpenLocal, h.StartLocal, h.EndLocal), (s.Rules.Hours.FirstOpenLocal, s.Rules.Hours.StartLocal, s.Rules.Hours.EndLocal));
    }

    [Fact] public void Random_dates_agree_with_a_minute_by_minute_search()
    {
        var rnd = new Random(11); var tz = Z.Get(Z.La); int found = 0;
        for (int run = 0; run < 60; run++)
        {
            int a = rnd.Next(0, 92); var start = new DateTime(2027, 3, 9).AddDays(rnd.Next(6)); // around the clock change of March 14
            var h = new Hours(DateTime.MinValue, [new([.. Enumerable.Range(0, 7).Where(_ => rnd.Next(2) == 0).DefaultIfEmpty(3)], TimeSpan.FromMinutes(15 * a), TimeSpan.FromMinutes(15 * rnd.Next(a + 1, 97)))], start, rnd.Next(3) == 0 ? null : start.AddDays(rnd.Next(1, 6)));
            var utc = Z.Utc("2027-03-07", Z.La).AddMinutes(rnd.Next(14000)); bool now = Schedule.IsLocked(h, utc, tz, []); var t = utc; int guard = 0;
            do t = t.AddMinutes(1); while (Schedule.IsLocked(h, t, tz, []) == now && guard++ < 20000);
            if (guard < 20000) { Assert.Equal(t, Schedule.NextChange(h, utc, tz, [])); found++; } else Assert.Null(Schedule.NextChange(h, utc, tz, []));
        }
        Assert.True(found > 20);
    }

    [Fact] public void Periods_are_described_monday_first()
    {
        string D(params int[] d) => new Slot([.. d], TimeSpan.FromHours(20), TimeSpan.FromHours(24)).Describe();
        Assert.Equal(L.T("每天") + " 20:00-24:00", D(0, 1, 2, 3, 4, 5, 6)); Assert.Equal(L.T("{0}到{1}", L.T("周一"), L.T("周五")) + L.T("、") + L.T("周日") + " 20:00-24:00", D(0, 5, 4, 3, 2, 1)); Assert.Equal(L.T("周六") + L.T("、") + L.T("周日") + " 20:00-24:00", D(0, 6));
    }

    [Fact] public void Another_user_can_allow_other_games()
    {
        var p = new TargetPolicy(() => null, ["Stardew Valley"], () => [], _ => new("", "", ""), @"C:\Windows", @"C:\Program Files\GameLock");
        Assert.False(p.IsBlocked(@"D:\L\steamapps\common\Stardew Valley\Stardew Valley.exe")); Assert.True(p.IsBlocked(@"D:\L\steamapps\common\VRChat\VRChat.exe")); Assert.True(p.IsBlocked(@"D:\L\steamapps\common\Stardew Valley 2\a.exe"));
    }

    [Fact] public void Detects_installed_steam_games()
    {
        void App(int id, string name, string dir, int flags, bool folder) { var a = Path.Combine(_d.Path, "steamapps"); Directory.CreateDirectory(a); if (folder) Directory.CreateDirectory(Path.Combine(a, "common", dir)); File.WriteAllText(Path.Combine(a, $"appmanifest_{id}.acf"), $"\"AppState\"\n{{\n\t\"name\"\t\t\"{name}\"\n\t\"StateFlags\"\t\t\"{flags}\"\n\t\"installdir\"\t\t\"{dir}\"\n}}"); }
        App(1, "B \\\"Q\\\"", "b", 4, true); App(2, "甲", "a", 4, true); App(3, "Half", "h", 1026, true); App(4, "Gone", "g", 4, false); App(5, "Redist", "Steamworks Shared", 4, true);
        Assert.Equal([("a", "甲"), ("b", "B \"Q\"")], Detector.SteamGames([Path.Combine(_d.Path, "steamapps", "common")]).Select(g => (g.Folder, g.Name)).OrderBy(x => x.Folder));
    }
}
