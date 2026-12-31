using System.ComponentModel; using System.Diagnostics;
using GameLock.Core; using Xunit.Abstractions;
namespace GameLock.Tests;

/// <summary>Real permissions and real processes, but only ever inside one temporary folder. Not named like a Steam folder, or an installed Game Lock would close the dummy first.</summary>
public class EndToEndTests(ITestOutputHelper output) : IDisposable
{
    readonly TempDir _d = new(); readonly FakeClock _clock = new(); readonly SystemMonotonicClock _mono = new(); readonly CancellationTokenSource _stop = new(); Thread? _loop; Engine? _engine; string _exe = ""; int _closed;

    sealed class Fenced(string root) : IProcessSystem
    {
        readonly WindowsProcesses _w = new();
        public int[] ListPids() => _w.ListPids();
        public string? PathOf(int pid) => _w.PathOf(pid) is { } p && Paths.IsUnder(p, root) ? p : null;
        public bool Terminate(int pid, string p) => Paths.IsUnder(p, root) && _w.Terminate(pid, p);
    }

    void Start(bool layer1, bool open)
    {
        _exe = Path.Combine(_d.Path, "games", "Dummy", "dummy.exe"); Directory.CreateDirectory(Path.GetDirectoryName(_exe)!); File.Copy(Path.Combine(AppContext.BaseDirectory, "dummy.exe"), _exe);
        _clock.UtcNow = Z.Utc(open ? "2027-03-01 21:00" : "2027-03-01 12:00", Z.La);
        var store = Sch.Store(Path.Combine(_d.Path, "state")); var policy = new FakePolicy(p => Paths.IsUnder(p, _d.Path) && p.Contains(@"\games\", StringComparison.OrdinalIgnoreCase), _d.Path);
        _engine = new Engine(_clock, new FakeZone(Z.La), store, policy, layer1 ? new Denier(new NtfsDenyAcl(), store, policy.IsBlocked) : new FakeDenier(), new Fenced(_d.Path), _mono, m => { if (m == "closed " + _exe) Interlocked.Increment(ref _closed); });
        _engine.Enforce();
        _loop = new Thread(() => { while (!_stop.IsCancellationRequested) { _engine.Enforce(); _engine.Rescan(); Thread.Sleep(Engine.PollEvery); } }); _loop.Start();
    }
    public void Dispose() { _stop.Cancel(); _loop?.Join(); _engine?.ReleaseForUninstall(); foreach (var p in Process.GetProcessesByName("dummy")) if (new WindowsProcesses().PathOf(p.Id) is { } x && Paths.IsUnder(x, _d.Path)) p.Kill(); _d.Dispose(); }

    [Fact] public void Layer1_stops_the_game_from_starting()
    {
        Start(layer1: true, open: false);
        for (int i = 0; i < 10; i++) { var e = Assert.Throws<Win32Exception>(() => Process.Start(_exe)); Assert.Equal(5, e.NativeErrorCode); }
        output.WriteLine("10 launches refused by Windows, error 5 (access denied)");
    }

    [Fact] public void Layer2_alone_closes_the_game_within_a_second()
    {
        Start(layer1: false, open: false);
        for (int i = 0; i < 5; i++)
        {
            int before = _closed; var w = Stopwatch.StartNew();
            // Closing can win the race against CreateProcess itself, which then reports error 5. The engine's own record must prove it was the engine.
            try { using var p = Process.Start(_exe)!; Assert.True(p.WaitForExit(5000)); } catch (Win32Exception e) when (e.NativeErrorCode == 5) { output.WriteLine("closed while still starting"); }
            Assert.True(SpinWait.SpinUntil(() => _closed > before, 300), "not closed by the engine"); output.WriteLine($"closed after {w.ElapsedMilliseconds} ms"); Assert.True(w.ElapsedMilliseconds < 1000, $"{w.ElapsedMilliseconds} ms"); Thread.Sleep(37 * i);
        }
    }

    [Theory] [InlineData(false)] [InlineData(true)] public void A_limited_program_runs_for_its_minute_and_is_then_closed(bool folder)
    {
        _exe = Path.Combine(_d.Path, "games", "Dummy", "dummy.exe"); Directory.CreateDirectory(Path.GetDirectoryName(_exe)!); File.Copy(Path.Combine(AppContext.BaseDirectory, "dummy.exe"), _exe); _clock.UtcNow = Z.Utc("2027-03-01 21:00", Z.La);
        var store = Sch.Store(Path.Combine(_d.Path, "state")); var limits = new DailyLimits(store, _clock, new FakeZone(Z.La), _mono, new Fenced(_d.Path), ExeInfoReader.Read, (_, _) => false, _ => Interlocked.Increment(ref _closed), () => { });
        Assert.Equal(LimitResult.Applied, limits.Set(folder ? new(LimitKind.Folder, "Games", "", 1, null, [new(LimitKind.Game, "Other"), new(LimitKind.Program, "dummy.exe", "GameLock Test Dummy")]) : new(LimitKind.Program, "dummy.exe", "GameLock Test Dummy", 1))); _loop = new Thread(() => { while (!_stop.IsCancellationRequested) { limits.Tick(); Thread.Sleep(DailyLimits.Every); } }); _loop.Start();
        var w = Stopwatch.StartNew(); using var p = Process.Start(_exe)!; Assert.True(p.WaitForExit(70_000)); output.WriteLine($"closed after {w.Elapsed.TotalSeconds:0.0} s, limit 60 s"); Assert.InRange(w.Elapsed.TotalSeconds, 58, 63); Assert.Equal(1, _closed);
        w.Restart(); try { using var q = Process.Start(_exe)!; Assert.True(q.WaitForExit(5000)); } catch (Win32Exception e) when (e.NativeErrorCode == 5) { } Assert.True(SpinWait.SpinUntil(() => _closed > 1, 300)); output.WriteLine($"second start closed after {w.ElapsedMilliseconds} ms"); Assert.True(w.ElapsedMilliseconds < 1000);
    }

    [Fact] public void Left_alone_while_open_then_closed_at_ten()
    {
        Start(layer1: true, open: true); using var p = Process.Start(_exe)!; Assert.False(p.WaitForExit(6000));
        _clock.UtcNow = Z.Utc("2027-03-01 22:00", Z.La); var w = Stopwatch.StartNew(); Assert.True(p.WaitForExit(5000)); output.WriteLine($"closed {w.ElapsedMilliseconds} ms after 22:00"); Assert.True(w.ElapsedMilliseconds < 1000);
        Assert.Throws<Win32Exception>(() => Process.Start(_exe));
        _clock.UtcNow = Z.Utc("2027-03-02 20:00", Z.La); Thread.Sleep(1000); using var q = Process.Start(_exe)!; Assert.False(q.WaitForExit(1500)); q.Kill(); q.WaitForExit();
    }
}
