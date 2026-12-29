using GameLock.Core;
namespace GameLock.Tests;

public class RuleTests
{
    static bool Locked(string local, string zone, params OwnerLock[] l) => Sch.IsLocked(Z.Utc(local, zone), Z.Get(zone), l);

    [Theory]
    [InlineData("2027-01-02 19:59", true)] [InlineData("2027-01-02 20:00", false)] [InlineData("2027-01-02 21:59", false)] [InlineData("2027-01-02 22:00", true)]
    [InlineData("2026-12-31 20:30", true)] [InlineData("2027-01-01 21:00", true)]
    [InlineData("2027-06-15 19:59", true)] [InlineData("2027-06-15 20:00", false)] [InlineData("2027-06-15 22:00", true)] [InlineData("2027-06-15 03:00", true)]
    public void Base_schedule(string local, bool locked) { foreach (var z in new[] { Z.La, Z.Cn, Z.Berlin }) Assert.Equal(locked, Locked(local, z)); }

    [Fact] public void No_trusted_time_is_locked() => Assert.True(Sch.IsLocked(null, Z.Get(Z.La), []));

    [Theory] // UTC moment of 20:00 on both sides of each daylight saving change
    [InlineData(Z.La, "2027-03-13", 28)] [InlineData(Z.La, "2027-03-14", 27)] [InlineData(Z.La, "2027-11-06", 27)] [InlineData(Z.La, "2027-11-07", 28)]
    [InlineData(Z.Berlin, "2027-03-27", 19)] [InlineData(Z.Berlin, "2027-03-28", 18)]
    public void Daylight_saving(string zone, string day, int utcHour)
    {
        var open = DateTime.SpecifyKind(DateTime.Parse(day), DateTimeKind.Utc).AddHours(utcHour); var tz = Z.Get(zone);
        Assert.True(Sch.IsLocked(open.AddSeconds(-1), tz, []));
        Assert.False(Sch.IsLocked(open, tz, []));
        Assert.False(Sch.IsLocked(open.AddMinutes(119), tz, []));
        Assert.True(Sch.IsLocked(open.AddHours(2), tz, []));
    }

    [Fact] public void Zone_change_moves_window_but_never_shortens_added_lock()
    {
        var added = Schedule.MakeRange(DateTime.Parse("2027-02-01 20:00"), DateTime.Parse("2027-02-01 22:00"), Z.Get(Z.La), null);
        // Local reading in Beijing still locked, although the original UTC interval is over.
        Assert.False(Locked("2027-02-01 20:30", Z.Cn)); Assert.True(Locked("2027-02-01 20:30", Z.Cn, added));
        // Original UTC interval still locked, seen from any zone.
        for (var t = added.UtcStart; t < added.UtcEnd; t = t.AddMinutes(1))
            foreach (var z in TimeZoneInfo.GetSystemTimeZones()) Assert.True(Sch.IsLocked(t, z, [added]));
    }

    [Fact] public void Overlapping_locks_only_add()
    {
        var tz = Z.Get(Z.La); var rnd = new Random(7); var baseT = Z.Utc("2027-02-01 00:00", Z.La); var locks = new List<OwnerLock>();
        for (int i = 0; i < 25; i++)
        {
            var before = locks.ToArray(); var s = DateTime.Parse("2027-02-01").AddMinutes(rnd.Next(10000));
            locks.Add(Schedule.MakeRange(s, s.AddMinutes(rnd.Next(1, 4000)), tz, null));
            for (int m = 0; m < 14 * 1440; m += 13) { var t = baseT.AddMinutes(m); if (Sch.IsLocked(t, tz, before)) Assert.True(Sch.IsLocked(t, tz, locks)); }
        }
    }

    [Fact] public void Permanent_lock_never_opens()
    {
        var p = Schedule.MakePermanent(null);
        Assert.True(Locked("2027-06-15 21:00", Z.La, p)); Assert.True(Locked("2150-06-15 21:00", Z.Cn, p));
        Assert.Null(Sch.NextChange(Z.Utc("2027-06-15 21:00", Z.La), Z.Get(Z.La), [p]));
    }

    [Theory] [InlineData(Z.La)] [InlineData(Z.Cn)] [InlineData(Z.Berlin)] [InlineData("Lord Howe Standard Time")]
    public void Next_change_matches_minute_by_minute_search(string zone)
    {
        var tz = Z.Get(zone); var rnd = new Random(zone.Length);
        for (int run = 0; run < 40; run++)
        {
            var from = DateTime.Parse(run % 2 == 0 ? "2026-12-30" : "2027-03-10").AddMinutes(rnd.Next(30000));
            var locks = Enumerable.Range(0, run % 5).Select(_ => { var s = from.AddMinutes(rnd.Next(-3000, 6000)); return Schedule.MakeRange(s, s.AddMinutes(rnd.Next(1, 3000)), Z.Get(run % 3 == 0 ? Z.Ny : zone), null); }).ToArray();
            var utc = DateTime.SpecifyKind(from, DateTimeKind.Utc); bool now = Sch.IsLocked(utc, tz, locks);
            var t = utc; do t = t.AddMinutes(1); while (Sch.IsLocked(t, tz, locks) == now);
            Assert.Equal(t, Sch.NextChange(utc, tz, locks));
        }
    }

    [Fact] public void Next_change_is_the_first_opening_when_installed_today() =>
        Assert.Equal(Z.Utc("2027-01-02 20:00", Z.La), Sch.NextChange(Z.Utc("2026-12-28 17:00", Z.La), Z.Get(Z.La), []));
}
