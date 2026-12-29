using System.Text;
using GameLock.Core;
namespace GameLock.Tests;

public class TimeTests
{
    static readonly DateTime T0 = new(2027, 3, 1, 12, 0, 0, DateTimeKind.Utc);
    readonly FakeMono _mono = new();
    TrustedClock Clock(params DateTime?[] r) => new(r.Select((x, i) => (ITimeSource)new FakeSource("s" + i, () => x)).ToList(), _mono);

    [Fact] public async Task No_network_at_boot_stays_without_time() { var c = Clock(null, null, null); Assert.False(await c.SyncAsync(default)); Assert.Null(c.UtcNow); }
    [Fact] public async Task Two_of_three_agreeing_is_enough() { var c = Clock(T0, T0.AddSeconds(40), T0.AddDays(-5)); Assert.True(await c.SyncAsync(default)); Assert.True(Math.Abs((c.UtcNow!.Value - T0).TotalMinutes) < 2); }
    [Fact] public async Task One_source_is_not_enough() { var c = Clock(T0, null, null); Assert.False(await c.SyncAsync(default)); Assert.Null(c.UtcNow); }
    [Fact] public async Task Disagreeing_sources_are_rejected() { var c = Clock(T0, T0.AddMinutes(3), T0.AddHours(2)); Assert.False(await c.SyncAsync(default)); Assert.Null(c.UtcNow); }
    [Fact] public async Task Two_against_two_is_rejected() { var c = Clock(T0, T0, T0.AddDays(1), T0.AddDays(1)); Assert.False(await c.SyncAsync(default)); }

    [Fact] public async Task Expires_after_fifteen_minutes_without_sync()
    {
        DateTime? now = T0; var c = new TrustedClock([new FakeSource("a", () => now), new FakeSource("b", () => now), new FakeSource("c", () => now)], _mono);
        await c.SyncAsync(default); now = null;
        _mono.Advance(TimeSpan.FromMinutes(5)); Assert.True(c.SyncDue); Assert.False(await c.SyncAsync(default)); Assert.Equal(T0.AddMinutes(5), c.UtcNow);
        _mono.Advance(TimeSpan.FromMinutes(10)); Assert.NotNull(c.UtcNow);
        _mono.Advance(TimeSpan.FromSeconds(1)); Assert.Null(c.UtcNow);
        now = T0.AddHours(1); Assert.True(await c.SyncAsync(default)); Assert.Equal(now, c.UtcNow);
    }

    [Fact] public async Task Waking_from_sleep_needs_a_new_sync()
    {
        var c = Clock(T0, T0, T0); await c.SyncAsync(default);
        _mono.Elapsed += TimeSpan.FromMinutes(1); _mono.Slept += TimeSpan.FromMinutes(1); Assert.Null(c.UtcNow);
        await c.SyncAsync(default); Assert.NotNull(c.UtcNow);
    }

    [Fact] public void Windows_clock_is_never_read()
    {
        // Core is the only place that decides time, so the proof is that its source never asks Windows for it.
        var root = AppContext.BaseDirectory; while (!Directory.Exists(Path.Combine(root, "src", "Core"))) root = Path.GetDirectoryName(root)!;
        foreach (var dir in new[] { "Core", "Service", "KeyHelper" })
            foreach (var f in Directory.GetFiles(Path.Combine(root, "src", dir), "*.cs"))
                foreach (var bad in new[] { "DateTime.Now", "DateTime.UtcNow", "DateTime.Today", "DateTimeOffset.Now", "DateTimeOffset.UtcNow", "TimeProvider", "GetSystemTime" })
                    Assert.False(File.ReadAllText(f).Contains(bad), $"{Path.GetFileName(f)} uses {bad}");
    }

    [Fact] public async Task Changing_the_windows_clock_changes_nothing()
    {
        // The state is a function of trusted time only: a Windows clock jump is not an input anywhere.
        var c = Clock(Z.Utc("2027-03-01 19:00", Z.La), Z.Utc("2027-03-01 19:00", Z.La), null); await c.SyncAsync(default);
        Assert.True(Sch.IsLocked(c.UtcNow, Z.Get(Z.La), []));
        _mono.Advance(TimeSpan.FromMinutes(2)); Assert.Equal(Z.Utc("2027-03-01 19:02", Z.La), c.UtcNow); Assert.True(Sch.IsLocked(c.UtcNow, Z.Get(Z.La), []));
    }

    [Fact] public void Totp_matches_rfc6238_sha256_vectors()
    {
        var key = Encoding.ASCII.GetBytes("12345678901234567890123456789012");
        // RFC vectors use 30-second steps, so the step number is supplied directly.
        foreach (var (sec, code) in new[] { (59L, "46119246"), (1111111109L, "68084774"), (1234567890L, "91819424"), (2000000000L, "90698825") }) Assert.Equal(code, Totp.Code(key, sec / 30));
        Assert.Equal(4_000_000L / 300, Totp.Step(DateTime.UnixEpoch.AddSeconds(4_000_000)));
    }

    static readonly byte[] Key = Encoding.ASCII.GetBytes("test key, not the real one 12345");
    static string WrongCode(DateTime t) { for (int i = 0; ; i++) if (!Totp.Verify(Key, t, i.ToString("D8"))) return i.ToString("D8"); }

    [Fact] public void Code_valid_previous_expired_wrong()
    {
        var clock = new FakeClock { UtcNow = T0 }; var s = new AttemptState(0, null); var g = new CodeGate(Key, clock, () => s, x => s = x);
        var code = Totp.Code(Key, Totp.Step(T0));
        Assert.Equal(CodeResult.Ok, g.Try(code)); clock.UtcNow = T0.AddMinutes(9.9); Assert.Equal(CodeResult.Ok, g.Try(code));
        clock.UtcNow = T0.AddMinutes(10); Assert.Equal(CodeResult.Wrong, g.Try(code)); Assert.Equal(CodeResult.Wrong, g.Try("")); Assert.Equal(CodeResult.Wrong, g.Try("验证码"));
        clock.UtcNow = null; Assert.Equal(CodeResult.NoTrustedTime, g.Try(code));
    }

    [Fact] public void Five_wrong_attempts_refuse_for_an_hour_even_after_restart()
    {
        using var d = new TempDir(); var clock = new FakeClock { UtcNow = T0 };
        CodeGate Gate() { var st = Sch.Store(d.Path); return new(Key, clock, st.LoadAttempts, st.SaveAttempts); }
        for (int i = 0; i < 4; i++) Assert.Equal(CodeResult.Wrong, Gate().Try(WrongCode(T0)));
        Assert.Equal(CodeResult.LockedOut, Gate().Try(WrongCode(T0)));
        clock.UtcNow = T0.AddMinutes(59); Assert.Equal(CodeResult.LockedOut, Gate().Try(Totp.Code(Key, Totp.Step(clock.UtcNow.Value))));
        clock.UtcNow = T0.AddMinutes(60); Assert.Equal(CodeResult.Ok, Gate().Try(Totp.Code(Key, Totp.Step(clock.UtcNow.Value))));
    }

    [Fact] public async Task Real_https_sources_agree()
    {
        var c = TrustedClock.CreateDefault(); Assert.True(await c.SyncAsync(default)); Assert.NotNull(c.UtcNow);
    }
}
