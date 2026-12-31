using System.Text.Json;

namespace GameLock.Core;


public interface IStateStore : IJournalStore
{
    /// <summary>True when stored locks could not be read. The engine then stays locked rather than forget them.</summary>
    bool Damaged { get; }
    UserRules Rules { get; }
    IReadOnlyList<OwnerLock> Locks { get; }
    IReadOnlyList<ProgramMark> Marks { get; }
    IReadOnlyList<string> MarkedPaths { get; }
    /// <summary>Sites chosen at installation plus the ones added later.</summary>
    IReadOnlyList<string> BlockedSites { get; }
    void AddSite(string domain);
    SiteJournal LoadSiteJournal();
    void SaveSiteJournal(SiteJournal j);
    void AddLock(OwnerLock l);
    void AddMark(ProgramMark m, string path);
    void RememberPath(string path);
    AttemptState LoadAttempts();
    void SaveAttempts(AttemptState s);
    PendingUninstall? LoadUninstall();
    void SaveUninstall(PendingUninstall? p);
    void SetHours(Hours h);
    PendingHours? LoadPendingHours();
    void SavePendingHours(PendingHours? p);
    IReadOnlyList<GraceDay> Grace { get; }
    void AddGrace(GraceDay g);
    IReadOnlyList<DailyLimit> Limits { get; }
    void SaveLimits(IReadOnlyList<DailyLimit> l);
    IReadOnlyList<PendingLimit> LoadPendingLimits();
    void SavePendingLimits(IReadOnlyList<PendingLimit> p);
    DailyUsage LoadUsage();
    void SaveUsage(DailyUsage u);
}

public sealed class FileStateStore : IStateStore
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    readonly string _dir;
    readonly Lock _gate = new();
    List<OwnerLock> _locks;
    List<ProgramMark> _marks;
    List<string> _paths, _sites;

    // Used only when the real rules are missing or unreadable. Damaged then keeps everything locked.
    static readonly UserRules Nothing = new(new Hours(DateTime.MaxValue, TimeSpan.Zero, TimeSpan.FromHours(1)), [], false, []);
    public bool Damaged { get; private set; }
    public UserRules Rules { get; private set; }
    List<GraceDay> _grace;
    List<DailyLimit> _limits;
    List<PendingLimit> _pendingLimits;
    public IReadOnlyList<GraceDay> Grace => _grace;
    public static bool HasRules(string dir) => File.Exists(Path.Combine(dir, "rules.json"));
    public IReadOnlyList<OwnerLock> Locks => _locks;
    public IReadOnlyList<ProgramMark> Marks => _marks;
    public IReadOnlyList<string> MarkedPaths => _paths;

    public FileStateStore(string dir)
    {
        _dir = dir;
        Directory.CreateDirectory(dir);
        Rules = Load<UserRules>("rules.json", vital: true) is { } r && r.Problem() is null ? r : Nothing;
        if (ReferenceEquals(Rules, Nothing)) Damaged = true;
        _locks = Load<List<OwnerLock>>("locks.json", vital: true) ?? [];
        _marks = Load<List<ProgramMark>>("marks.json", vital: true) ?? [];
        _sites = Load<List<string>>("sites.json", vital: true) ?? [];
        _grace = Load<List<GraceDay>>("grace.json", vital: true) ?? [];
        _limits = Load<List<DailyLimit>>("limits.json", vital: true) ?? [];
        _pendingLimits = Load<List<PendingLimit>>("limit-changes.json", vital: false) ?? [];
        _paths = Load<List<string>>("marked-paths.json", vital: false) ?? [];
    }

    /// <summary>Stores the wizard's choices. Refuses when rules already exist, so reinstalling cannot loosen them.</summary>
    public static void WriteRules(string dir, UserRules rules)
    {
        if (HasRules(dir)) throw new InvalidOperationException("rules already exist");
        if (rules.Problem() is { } p) throw new ArgumentException(p);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "rules.json");
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(rules, Json));
        File.Move(path + ".tmp", path);
    }

    // Lists are replaced, never changed in place, so readers on other threads always see a complete one.
    public void AddLock(OwnerLock l) { lock (_gate) { var n = new List<OwnerLock>(_locks) { l }; Save("locks.json", n); _locks = n; } }
    public void AddMark(ProgramMark m, string path)
    {
        lock (_gate)
        {
            if (!_marks.Any(x => Same(x, m))) { var n = new List<ProgramMark>(_marks) { m }; Save("marks.json", n); _marks = n; }
        }
        RememberPath(path);
    }
    public IReadOnlyList<string> BlockedSites => [.. Rules.Sites.Concat(_sites).Distinct()];
    public void AddSite(string domain)
    {
        lock (_gate)
        {
            if (BlockedSites.Contains(domain)) return;
            var n = new List<string>(_sites) { domain }; Save("sites.json", n); _sites = n;
        }
    }
    public SiteJournal LoadSiteJournal() => Load<SiteJournal>("site-entries.json", vital: false) ?? new([], []);
    public void SaveSiteJournal(SiteJournal j) { lock (_gate) Save("site-entries.json", j); }
    /// <summary>Folders of the games present at first installation. Null until recorded.</summary>
    public IReadOnlyList<string>? LoadAllowedGames() => Load<List<string>>("installed-games.json", vital: false);
    public void SaveAllowedGames(IReadOnlyList<string> g) { lock (_gate) Save("installed-games.json", g); }
    public IJournalStore Journal(string name) => new NamedJournal(this, name);
    sealed class NamedJournal(FileStateStore s, string name) : IJournalStore
    {
        public IReadOnlyList<JournalEntry> LoadJournal() => s.Load<List<JournalEntry>>(name, vital: false) ?? [];
        public void SaveJournal(IReadOnlyList<JournalEntry> e) { lock (s._gate) s.Save(name, e); }
    }

    static bool Same(ProgramMark a, ProgramMark b) =>
        a.FileName.Equals(b.FileName, StringComparison.OrdinalIgnoreCase) && a.ProductName.Equals(b.ProductName, StringComparison.OrdinalIgnoreCase);

    public void RememberPath(string path)
    {
        lock (_gate)
        {
            if (_paths.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
            var n = new List<string>(_paths.TakeLast(499)) { path };
            Save("marked-paths.json", n); _paths = n;
        }
    }

    public AttemptState LoadAttempts() => Load<AttemptState>("attempts.json", vital: false) ?? new(0, null);
    public void SaveAttempts(AttemptState s) { lock (_gate) Save("attempts.json", s); }
    public PendingUninstall? LoadUninstall() => Load<PendingUninstall>("uninstall.json", vital: false);
    public void SaveUninstall(PendingUninstall? p)
    {
        lock (_gate)
        {
            if (p is not null) Save("uninstall.json", p); else Drop("uninstall.json");
        }
    }
    void Drop(string name) { File.Delete(Path.Combine(_dir, name + ".bak")); File.Delete(Path.Combine(_dir, name)); }
    public PendingHours? LoadPendingHours() => Load<PendingHours>("hours-change.json", vital: false);
    public void SavePendingHours(PendingHours? p) { lock (_gate) { if (p is not null) Save("hours-change.json", p); else Drop("hours-change.json"); } }
    public void SetHours(Hours h)
    {
        lock (_gate)
        {
            var n = Rules with { Hours = h };
            Save("rules.json", n);
            File.Delete(Path.Combine(_dir, "rules.json.bak")); // the backup would hold the old, possibly looser hours
            Rules = n;
        }
    }
    public void AddGrace(GraceDay g) { lock (_gate) { var n = new List<GraceDay>(_grace.TakeLast(99)) { g }; Save("grace.json", n); _grace = n; } }
    public IReadOnlyList<DailyLimit> Limits => _limits;
    public void SaveLimits(IReadOnlyList<DailyLimit> l)
    {
        lock (_gate) { List<DailyLimit> n = [.. l]; Save("limits.json", n); File.Delete(Path.Combine(_dir, "limits.json.bak")); _limits = n; } // the backup would hold the old, possibly looser limits
    }
    public IReadOnlyList<PendingLimit> LoadPendingLimits() => _pendingLimits;
    public void SavePendingLimits(IReadOnlyList<PendingLimit> p)
    {
        lock (_gate)
        {
            if (p.Count == 0 && _pendingLimits.Count == 0) return;
            List<PendingLimit> n = [.. p]; if (n.Count > 0) { Save("limit-changes.json", n); File.Delete(Path.Combine(_dir, "limit-changes.json.bak")); } else Drop("limit-changes.json");
            _pendingLimits = n;
        }
    }
    public DailyUsage LoadUsage() => Load<DailyUsage>("usage.json", vital: false) is { Seconds: not null } u ? u : new(null, []);
    public void SaveUsage(DailyUsage u) { lock (_gate) Save("usage.json", u); }
    public IReadOnlyList<JournalEntry> LoadJournal() => Load<List<JournalEntry>>("denied-files.json", vital: false) ?? [];
    public void SaveJournal(IReadOnlyList<JournalEntry> e) { lock (_gate) Save("denied-files.json", e); }

    T? Load<T>(string name, bool vital) where T : class
    {
        var path = Path.Combine(_dir, name);
        bool seen = false;
        foreach (var p in new[] { path, path + ".bak" })
        {
            if (!File.Exists(p)) continue;
            seen = true;
            try { if (JsonSerializer.Deserialize<T>(File.ReadAllBytes(p), Json) is { } v) return v; }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        }
        if (seen && vital)
        {
            Damaged = true;
            try { File.Copy(path, path + ".damaged", overwrite: false); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    void Save<T>(string name, T value)
    {
        var path = Path.Combine(_dir, name);
        var tmp = path + ".tmp";
        using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(f, value, Json);
            f.Flush(flushToDisk: true);
        }
        if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
        else File.Move(tmp, path);
    }
}
