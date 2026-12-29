using GameLock.Core;
namespace GameLock.Tests;

public sealed class FakeMono : IMonotonicClock
{
    public TimeSpan Elapsed { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan Slept { get; set; }
    public void Advance(TimeSpan t) => Elapsed += t;
}
public sealed class FakeSource(string name, Func<DateTime?> f) : ITimeSource
{
    public string Name => name;
    public Task<DateTime?> GetUtcAsync(CancellationToken ct) => Task.FromResult(f());
}
public sealed class FakeClock : ITrustedClock { public DateTime? UtcNow { get; set; } }
public sealed class FakeZone(string id) : ITimeZoneSource { public TimeZoneInfo Current { get; set; } = Z.Get(id); }
public sealed class FakeProcesses : IProcessSystem
{
    public Dictionary<int, string?> Running = [];
    public List<string> Killed = [];
    public Action? OnKill;
    public int[] ListPids() => [.. Running.Keys];
    public string? PathOf(int pid) => Running.GetValueOrDefault(pid);
    public bool Terminate(int pid, string p) { OnKill?.Invoke(); Killed.Add(p); return Running.Remove(pid); }
}
public sealed class FakeDenier : IDenier
{
    public List<string> Denied = []; public int Applies, Removes;
    public int Apply(IEnumerable<string> p) { Applies++; Denied = [.. p]; return Denied.Count; }
    public bool RemoveAll() { Removes++; Denied = []; return true; }
    public bool HasEntries => Denied.Count > 0;
}
public sealed class FakePolicy(Func<string, bool> f, params string[] roots) : ITargetPolicy
{
    public bool IsBlocked(string? p) => p is not null && f(p);
    public IReadOnlyList<string> ScanRoots() => roots;
}
public static class Z
{
    public const string La = "Pacific Standard Time", Cn = "China Standard Time", Ny = "Eastern Standard Time", Berlin = "W. Europe Standard Time", Az = "US Mountain Standard Time";
    public static TimeZoneInfo Get(string id) => TimeZoneInfo.FindSystemTimeZoneById(id);
    public static DateTime Utc(string local, string zone) => TimeZoneInfo.ConvertTimeToUtc(DateTime.Parse(local), Get(zone));
}
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gamelock-test-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string rel) { var p = System.IO.Path.Combine(Path, rel); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!); System.IO.File.WriteAllText(p, "x"); return p; }
    public void Dispose() { for (int i = 0; i < 20; i++) try { Directory.Delete(Path, true); return; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); } }
}
/// <summary>The schedule from the original specification, used by most tests.</summary>
public static class Sch
{
    public static readonly Hours H = new(new(2027, 1, 2, 20, 0, 0), TimeSpan.FromHours(20), TimeSpan.FromHours(22));
    public static readonly UserRules Rules = new(H, ["VRChat"], true, ["qidian.com"]);
    public static bool IsLocked(DateTime? u, TimeZoneInfo z, IReadOnlyList<OwnerLock> l) => Schedule.IsLocked(H, u, z, l);
    public static DateTime? NextChange(DateTime u, TimeZoneInfo z, IReadOnlyList<OwnerLock> l) => Schedule.NextChange(H, u, z, l);
    public static FileStateStore Store(string dir) { if (!FileStateStore.HasRules(dir)) FileStateStore.WriteRules(dir, Rules); return new(dir); }
}
