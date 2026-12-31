namespace GameLock.Core;

public enum LimitKind { Game, Program, Site }

/// <summary>So many minutes a day for one game, program or website. It only takes time away: whatever is locked anyway stays locked.</summary>
/// <param name="Target">Folder below steamapps\common, file name of the program, or domain.</param>
/// <param name="Product">Product name, for programs only.</param>
public sealed record DailyLimit(LimitKind Kind, string Target, string Product, int Minutes)
{
    public const int Most = 24 * 60 - 1;
    [System.Text.Json.Serialization.JsonIgnore] public string Key => $"{Kind}|{Target}|{Product}".ToLowerInvariant();
    [System.Text.Json.Serialization.JsonIgnore] public string Name => Kind == LimitKind.Program && Product != "" ? Product : Target;
}

/// <summary>More time, or no limit any more (0 minutes). Has to wait.</summary>
public sealed record PendingLimit(string Key, int Minutes, DateTime DueUtc);
public sealed record DailyUsage(DateTime? Day, Dictionary<string, double> Seconds);
/// <param name="Running">Time is being counted right now.</param>
public sealed record LimitView(DailyLimit Limit, int UsedSeconds, bool Running, int? NewMinutes = null, DateTime? NewLocal = null)
{
    [System.Text.Json.Serialization.JsonIgnore] public int LeftSeconds => Math.Max(0, Limit.Minutes * 60 - UsedSeconds);
}

public enum LimitResult { Applied, Waiting, Unchanged, Unknown, Invalid, TooMany, NoTrustedTime }

/// <summary>
/// Counts how long limited games and programs run and closes them once the day's time is used. The service cannot see what a browser shows,
/// so a limited website stays blocked until the user starts its time, which then runs down until stopped.
/// </summary>
public sealed class DailyLimits(
    IStateStore store, ITrustedClock clock, ITimeZoneSource zones, IMonotonicClock mono, IProcessSystem processes,
    Func<string, ExeInfo> info, Func<string, ExeInfo, bool> isProtected, Action<string> closed, Action sitesChanged)
{
    public static readonly TimeSpan Every = TimeSpan.FromMilliseconds(500);
    static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(15), LongestStep = TimeSpan.FromSeconds(5);
    readonly Lock _gate = new();
    readonly HashSet<string> _open = [];
    HashSet<string> _running = [];
    Dictionary<int, (string Path, string? Key)> _seen = [];
    DailyUsage? _usage;
    TimeSpan? _last;
    TimeSpan _saved;

    DailyUsage Usage => _usage ??= store.LoadUsage();
    double Used(string key) => Usage.Seconds.GetValueOrDefault(key);
    bool UsedUp(DailyLimit l) => Used(l.Key) >= l.Minutes * 60;

    /// <summary>Limited websites that must be blocked at this moment.</summary>
    public List<string> ClosedSites { get { lock (_gate) return [.. store.Limits.Where(l => l.Kind == LimitKind.Site && !_open.Contains(l.Key)).Select(l => l.Target)]; } }

    public List<LimitView> Views()
    {
        lock (_gate)
        {
            var waiting = store.LoadPendingLimits(); var zone = zones.Current;
            return [.. store.Limits.Select(l =>
            {
                var p = waiting.FirstOrDefault(p => p.Key == l.Key);
                return new LimitView(l, (int)Used(l.Key), _running.Contains(l.Key) || _open.Contains(l.Key), p?.Minutes, p is null ? null : Schedule.ToLocal(p.DueUtc, zone));
            })];
        }
    }

    /// <summary>One pass, about twice a second.</summary>
    public void Tick()
    {
        lock (_gate)
        {
            var now = mono.Elapsed;
            // Never a long step at once, so time asleep is not counted.
            var passed = _last is { } l ? TimeSpan.FromTicks(Math.Clamp((now - l).Ticks, 0, LongestStep.Ticks)) : TimeSpan.Zero;
            _last = now;
            ApplyDue();
            var limits = store.Limits.ToDictionary(x => x.Key);
            if (limits.Count == 0) { _running = []; _seen = []; return; }
            NewDay();

            var active = _open.Where(limits.ContainsKey).ToHashSet(); var running = new HashSet<string>();
            foreach (var (pid, path, key) in Processes(limits))
                if (UsedUp(limits[key])) Close(pid, path); else running.Add(key);
            _running = running; active.UnionWith(running);

            bool ended = false;
            foreach (var key in active)
            {
                Usage.Seconds[key] = Used(key) + passed.TotalSeconds;
                if (!UsedUp(limits[key])) continue;
                ended = true;
                if (_open.Remove(key)) sitesChanged();
                foreach (var (pid, path, k) in Processes(limits)) if (k == key) Close(pid, path);
            }
            if (active.Count > 0 && (ended || now - _saved >= SaveEvery)) Save();
        }
    }

    /// <summary>Entry point for process-start events.</summary>
    public void OnProcessStarted(int pid)
    {
        lock (_gate)
            if (store.Limits.Count > 0 && processes.PathOf(pid) is { } path && KeyOf(path, store.Limits) is { } key && UsedUp(store.Limits.First(l => l.Key == key))) Close(pid, path);
    }

    List<(int Pid, string Path, string Key)> Processes(Dictionary<string, DailyLimit> limits)
    {
        var next = new Dictionary<int, (string Path, string? Key)>(); var found = new List<(int, string, string)>();
        if (limits.Values.All(l => l.Kind == LimitKind.Site)) return found;
        foreach (var pid in processes.ListPids())
        {
            if (pid == Environment.ProcessId || processes.PathOf(pid) is not { } path) continue;
            // Reading a program's details costs a disk access, so each process is judged once.
            var key = _seen.TryGetValue(pid, out var s) && s.Path == path ? s.Key : KeyOf(path, limits.Values);
            next[pid] = (path, key);
            if (key is not null && limits.ContainsKey(key)) found.Add((pid, path, key));
        }
        _seen = next;
        return found;
    }

    string? KeyOf(string path, IEnumerable<DailyLimit> limits)
    {
        ExeInfo? details = null;
        foreach (var l in limits)
        {
            if (l.Kind == LimitKind.Game && Allowed.InGame(path, l.Target)) return l.Key;
            if (l.Kind != LimitKind.Program || !Path.GetFileName(path).Equals(l.Target, StringComparison.OrdinalIgnoreCase)) continue;
            details ??= info(path);
            if (details.ProductName.Equals(l.Product, StringComparison.OrdinalIgnoreCase) && !isProtected(path, details)) return l.Key;
        }
        return null;
    }

    void Close(int pid, string path) { if (processes.Terminate(pid, path)) closed(path); }
    void Save() { store.SaveUsage(Usage); _saved = mono.Elapsed; }

    /// <summary>A new day gives new time. Only forwards: moving the time zone back and forth must not give a day twice.</summary>
    void NewDay()
    {
        if (clock.UtcNow is not { } utc) return;
        var day = Schedule.ToLocal(utc, zones.Current).Date;
        if (Usage.Day is { } d && day <= d) return;
        _usage = new(day, Usage.Day is null ? Usage.Seconds : []);
        Save();
    }

    /// <summary>A new or stricter limit counts at once. More time, or none (0 minutes), waits.</summary>
    public LimitResult Set(DailyLimit wanted)
    {
        lock (_gate)
        {
            var now = store.Limits.FirstOrDefault(l => l.Key == wanted.Key);
            if (wanted.Minutes is < 0 or > DailyLimit.Most || now is null && wanted.Minutes == 0) return LimitResult.Invalid;
            if (now is null && store.Limits.Count >= 100) return LimitResult.TooMany;
            var waiting = store.LoadPendingLimits().Where(p => p.Key != wanted.Key).ToList();
            if (now is not null && (wanted.Minutes == 0 || wanted.Minutes > now.Minutes))
            {
                if (clock.UtcNow is not { } utc) return LimitResult.NoTrustedTime;
                store.SavePendingLimits([.. waiting, new(now.Key, wanted.Minutes, utc + UninstallTimer.Wait)]);
                return LimitResult.Waiting;
            }
            store.SavePendingLimits(waiting); // asking for the present or for less time drops a request for more
            if (now?.Minutes == wanted.Minutes) return LimitResult.Unchanged;
            Put(wanted.Key, wanted);
            return LimitResult.Applied;
        }
    }

    /// <summary>The limit with this key and other minutes.</summary>
    public LimitResult Change(string key, int minutes)
    {
        lock (_gate) return store.Limits.FirstOrDefault(l => l.Key == key) is { } l ? Set(l with { Minutes = minutes }) : LimitResult.Unknown;
    }

    void Put(string key, DailyLimit? limit)
    {
        var all = store.Limits.ToList(); int at = all.FindIndex(l => l.Key == key);
        if (at >= 0) all.RemoveAt(at);
        if (limit is not null) all.Insert(at >= 0 ? at : all.Count, limit); else _open.Remove(key);
        store.SaveLimits(all); _seen = [];
        sitesChanged();
    }

    void ApplyDue()
    {
        if (clock.UtcNow is not { } now) return;
        var waiting = store.LoadPendingLimits(); var due = waiting.Where(p => now >= p.DueUtc).ToList();
        if (due.Count == 0) return;
        foreach (var p in due) if (store.Limits.FirstOrDefault(l => l.Key == p.Key) is { } l) Put(p.Key, p.Minutes == 0 ? null : l with { Minutes = p.Minutes });
        store.SavePendingLimits([.. waiting.Except(due)]);
    }

    /// <returns>Null when the site is open now, otherwise the reason.</returns>
    public string? OpenSite(string key)
    {
        lock (_gate)
        {
            if (store.Limits.FirstOrDefault(l => l.Key == key && l.Kind == LimitKind.Site) is not { } l) return "找不到这个限时";
            if (store.BlockedSites.Any(b => l.Target == b || l.Target.EndsWith("." + b, StringComparison.Ordinal))) return "这个网站已经全天封掉了";
            NewDay();
            if (UsedUp(l)) return "今天的时长已经用完，明天恢复";
            if (_open.Add(key)) sitesChanged();
            return null;
        }
    }

    public void CloseSite(string key) { lock (_gate) if (_open.Remove(key)) { Save(); sitesChanged(); } }
}
