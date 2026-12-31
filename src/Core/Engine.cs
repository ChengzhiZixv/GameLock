namespace GameLock.Core;

/// <param name="Daily">Closed because the day's time is used up, not because everything is locked.</param>
public sealed record BlockEvent(long Seq, string Program, DateTime? Utc, bool Daily = false);
public sealed record EngineState(bool Locked, DateTime? Utc, TimeZoneInfo Zone, DateTime? NextChangeUtc);

/// <summary>Decides the state and enforces it. Contains no way to switch enforcement off.</summary>
public sealed class Engine(
    ITrustedClock clock, ITimeZoneSource zones, IStateStore store, ITargetPolicy policy,
    IDenier denier, IProcessSystem processes, IMonotonicClock mono, Action<string> log)
{
    public static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(200);
    static readonly TimeSpan FullScanEvery = TimeSpan.FromSeconds(2);
    static readonly TimeSpan RescanEvery = TimeSpan.FromMinutes(1);
    static readonly TimeSpan ZoneEvery = TimeSpan.FromSeconds(5);

    readonly Lock _enforce = new(), _layer1 = new(), _zoneGate = new(), _events = new();
    HashSet<int> _seen = [];
    TimeSpan _lastFull = TimeSpan.MinValue, _lastRescan = TimeSpan.MinValue, _lastOpenRetry = TimeSpan.MinValue, _zoneRead = TimeSpan.MinValue;
    TimeZoneInfo _zone = TimeZoneInfo.Utc;
    List<string> _known = [];
    bool? _applied; // null until the first pass, so leftovers from a crash are always reconciled
    volatile bool _filesChanged;
    long _seq;
    readonly LinkedList<BlockEvent> _recent = new();
    readonly Dictionary<string, TimeSpan> _lastNotified = new(StringComparer.OrdinalIgnoreCase);

    static bool Due(TimeSpan now, TimeSpan last, TimeSpan every) => last == TimeSpan.MinValue || now - last >= every;

    TimeZoneInfo Zone()
    {
        lock (_zoneGate)
        {
            var now = mono.Elapsed;
            if (Due(now, _zoneRead, ZoneEvery)) { _zone = zones.Current; _zoneRead = now; }
            return _zone;
        }
    }

    public bool IsLocked() => store.Damaged || Schedule.IsLocked(store.Rules.Hours, clock.UtcNow, Zone(), store.Locks, store.Grace);

    public EngineState State()
    {
        var utc = clock.UtcNow; var zone = Zone(); var locks = store.Locks;
        bool locked = store.Damaged || Schedule.IsLocked(store.Rules.Hours, utc, zone, locks, store.Grace);
        return new(locked, utc, zone, utc is { } u && !store.Damaged ? Schedule.NextChange(store.Rules.Hours, u, zone, locks, store.Grace) : null);
    }

    public int DeniedFiles { get; private set; }
    public IReadOnlyList<BlockEvent> RecentBlocks { get { lock (_events) return [.. _recent]; } }
    public void NotifyFilesChanged() => _filesChanged = true;

    /// <summary>One quick pass. Called about five times a second.</summary>
    public void Enforce()
    {
        lock (_enforce)
        {
            var now = mono.Elapsed;
            if (IsLocked())
            {
                bool closing = _applied != true;
                if (closing)
                {
                    // Deny first, then terminate, so nothing can restart in between.
                    lock (_layer1) ApplyDenials(rescan: _known.Count == 0);
                    _applied = true;
                    _filesChanged = true; // follow with a full rescan
                    log("locked");
                }
                bool full = closing || Due(now, _lastFull, FullScanEvery);
                if (full) _lastFull = now;
                var pids = processes.ListPids();
                foreach (var pid in pids) if (full || !_seen.Contains(pid)) CloseIfBlocked(pid);
                _seen = [.. pids];
            }
            else if (_applied != false || (denier.HasEntries && Due(now, _lastOpenRetry, FullScanEvery)))
            {
                _lastOpenRetry = now;
                lock (_layer1) { if (!denier.RemoveAll()) log("some files could not be reopened yet; will retry"); DeniedFiles = 0; }
                if (_applied != false) log("open");
                _applied = false;
                _seen = [];
            }
        }
    }

    /// <summary>Looks for new or replaced files. Slow on large libraries, so it runs on its own thread.</summary>
    public void Rescan()
    {
        var now = mono.Elapsed;
        if (!_filesChanged && !Due(now, _lastRescan, RescanEvery)) return;
        _filesChanged = false;
        _lastRescan = now;
        var found = FindTargets();
        lock (_layer1)
        {
            _known = found;
            if (_applied == true && IsLocked()) ApplyDenials(rescan: false);
        }
    }

    List<string> FindTargets() =>
        [.. ExeScanner.Find(policy.ScanRoots()).Concat(store.MarkedPaths).Where(policy.IsBlocked).Distinct(StringComparer.OrdinalIgnoreCase)];

    void ApplyDenials(bool rescan)
    {
        if (rescan) _known = FindTargets();
        DeniedFiles = denier.Apply(_known);
    }

    /// <summary>Entry point for process-start events.</summary>
    public void OnProcessStarted(int pid) { if (IsLocked()) CloseIfBlocked(pid); }

    void CloseIfBlocked(int pid)
    {
        if (pid == Environment.ProcessId || processes.PathOf(pid) is not { } path || !policy.IsBlocked(path)) return;
        if (!processes.Terminate(pid, path)) { if (processes.PathOf(pid) is not null) log("could not close " + path); return; }
        log("closed " + path);
        // Remember where it was, so layer 1 stops it next time. Scanned folders are covered already.
        if (!_known.Contains(path, StringComparer.OrdinalIgnoreCase)) { store.RememberPath(path); _filesChanged = true; }
        Announce(path);
    }

    /// <summary>Lets the window tell the user what was closed.</summary>
    public void Announce(string path, bool daily = false)
    {
        var name = ExeInfoReader.Read(path).ProductName is { Length: > 0 } p ? p : Path.GetFileNameWithoutExtension(path);
        lock (_events)
        {
            var now = mono.Elapsed;
            if (_lastNotified.TryGetValue(name, out var last) && now - last < TimeSpan.FromSeconds(10)) return;
            _lastNotified[name] = now;
            _recent.AddLast(new BlockEvent(++_seq, name, clock.UtcNow, daily));
            while (_recent.Count > 20) _recent.RemoveFirst();
        }
    }

    /// <summary>Lifts every permission entry. Used only by the verified uninstall, after enforcement has stopped.</summary>
    public bool ReleaseForUninstall() { lock (_enforce) lock (_layer1) return denier.RemoveAll(); }
}
