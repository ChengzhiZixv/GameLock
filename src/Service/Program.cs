using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ServiceProcess;
using GameLock.Core;
using Microsoft.Win32;

namespace GameLock.Service;

static class Program
{
    static void Main()
    {
        if (Environment.UserInteractive) { Console.Error.WriteLine(L.T("GameLock.Service 只能由 Windows 服务管理器启动。")); return; }
        ServiceBase.Run(new LockService());
    }
}

sealed class LockService : ServiceBase
{
    readonly CancellationTokenSource _stop = new();
    readonly List<Thread> _threads = [];
    readonly Lock _logGate = new();
    TrustedClock _clock = null!;
    Engine _engine = null!;
    RequestHandler _requests = null!;
    UninstallTimer _timer = null!;
    SiteBlocker _sites = null!;
    InstallGuard _installs = null!;
    DailyLimits _limits = null!;
    readonly AutoResetEvent _sitesChanged = new(true);
    ManagementEventWatcher? _starts;
    readonly List<FileSystemWatcher> _watchers = [];
    int _uninstalling;

    public LockService()
    {
        ServiceName = Install.ServiceName;
        CanStop = false;          // no Stop button; the supported way out is an accepted uninstall request
        CanShutdown = true;
        AutoLog = false;
    }

    protected override void OnStart(string[] args)
    {
        var store = new FileStateStore(Install.StateDir);
        _clock = TrustedClock.CreateDefault();
        var policy = new TargetPolicy(SteamLocator.InstallPath, store.Rules.AllowedGames, () => store.Marks, ExeInfoReader.Read, Paths.WindowsDir, Install.ProgramDir);
        _engine = new Engine(_clock, new WindowsTimeZoneSource(), store, policy,
            new Denier(new NtfsDenyAcl(), store, policy.IsBlocked), new WindowsProcesses(), new SystemMonotonicClock(), Log);
        var codes = new CodeGate(LoadKey(), _clock, store.LoadAttempts, store.SaveAttempts);
        _timer = new UninstallTimer(_clock, store.LoadUninstall, store.SaveUninstall);
        var loosening = new Loosening(store, _clock, new WindowsTimeZoneSource());
        _limits = new DailyLimits(store, _clock, new WindowsTimeZoneSource(), new SystemMonotonicClock(), new WindowsProcesses(), ExeInfoReader.Read,
            (path, i) => Protected.Is(path, i, Paths.WindowsDir, Install.ProgramDir), path => { Log("daily time used up, closed " + path); _engine.Announce(path, daily: true); }, () => _sitesChanged.Set());
        _requests = new RequestHandler(_engine, store, _clock, codes, ExeInfoReader.Read, Paths.WindowsDir, Install.ProgramDir, _timer, loosening, _limits, () => _sitesChanged.Set());
        _sites = new SiteBlocker(Registry.LocalMachine, @"SOFTWARE\Policies", Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts"), store.LoadSiteJournal, store.SaveSiteJournal, BrowserPolicies.Reload);
        _installs = new InstallGuard(store.Rules.AllowedGames, store.Journal("denied-new-folders.json"), store.Journal("denied-leftovers.json"), store.LoadAllowedGames, store.SaveAllowedGames);
        if (store.Damaged) Log("stored locks are damaged; staying locked");

        Loop("sync", TimeSpan.FromSeconds(1), SyncTick);
        Loop("enforce", Engine.PollEvery, _engine.Enforce);
        Loop("rescan", TimeSpan.FromSeconds(3), _engine.Rescan);
        Loop("watch", TimeSpan.FromMinutes(1), () => WatchFolders(policy.ScanRoots()));
        if (store.Rules.ForbidInstalls) Loop("installs", TimeSpan.FromSeconds(5), () => _installs.Apply(policy.ScanRoots(), SteamLocator.InstallPath() is { } s ? Path.Combine(s, "steamapps", "common") : null));
        Loop("sites", TimeSpan.Zero, () => { WaitHandle.WaitAny([_sitesChanged, _stop.Token.WaitHandle], TimeSpan.FromMinutes(1)); if (!_stop.IsCancellationRequested) _sites.Apply([.. store.BlockedSites.Union(_limits.ClosedSites)]); });
        Loop("limits", DailyLimits.Every, _limits.Tick);
        Loop("hours", TimeSpan.FromSeconds(1), () => { if (loosening.ApplyDueHours()) Log("new hours in force"); });
        Loop("removal", TimeSpan.FromSeconds(1), CheckRemoval);
        for (int i = 0; i < 4; i++) Loop("pipe", TimeSpan.Zero, ServePipe);
        WatchProcessStarts();
        Log("service started");
    }

    protected override void OnShutdown() => _stop.Cancel();

    void Loop(string name, TimeSpan pause, Action body)
    {
        var t = new Thread(() =>
        {
            while (!_stop.IsCancellationRequested)
            {
                // One failing pass must never end enforcement.
                try { body(); }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
                catch (Exception e) { Log($"{name}: {e.GetType().Name}: {e.Message}"); _stop.Token.WaitHandle.WaitOne(1000); }
                if (pause > TimeSpan.Zero) _stop.Token.WaitHandle.WaitOne(pause);
            }
        }) { IsBackground = true, Name = name };
        _threads.Add(t);
        t.Start();
    }

    void SyncTick()
    {
        if (!_clock.SyncDue) return;
        bool before = _clock.UtcNow is not null;
        bool ok = _clock.SyncAsync(_stop.Token).GetAwaiter().GetResult();
        if (ok && !before) Log("time synced");
        if (!ok) { if (before != _clock.UtcNow is not null) Log("time lost"); _stop.Token.WaitHandle.WaitOne(TrustedClock.RetryEvery); }
    }

    void WatchProcessStarts()
    {
        try
        {
            _starts = new ManagementEventWatcher("SELECT ProcessID FROM Win32_ProcessStartTrace");
            _starts.EventArrived += (_, e) =>
            {
                try { int pid = Convert.ToInt32(e.NewEvent["ProcessID"]); _engine.OnProcessStarted(pid); _limits.OnProcessStarted(pid); }
                catch (Exception x) { Log("process event: " + x.Message); }
            };
            _starts.Start();
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        { Log("process events unavailable, polling only: " + e.Message); }
    }

    void WatchFolders(IReadOnlyList<string> roots)
    {
        if (_watchers.Select(w => w.Path).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(roots)) return;
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        foreach (var r in roots)
        {
            var w = new FileSystemWatcher(r, "*.exe") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName, InternalBufferSize = 65536 };
            w.Created += (_, _) => _engine.NotifyFilesChanged();
            w.Renamed += (_, _) => _engine.NotifyFilesChanged();
            w.Error += (_, _) => _engine.NotifyFilesChanged();
            w.EnableRaisingEvents = true;
            _watchers.Add(w);
        }
        _engine.NotifyFilesChanged();
    }

    void ServePipe() => PipeServer.ServeOne(Wire.PipeName, _requests.Handle, _stop.Token);

    byte[] LoadKey()
    {
        try { return ProtectedData.Unprotect(File.ReadAllBytes(Install.KeyFile), null, DataProtectionScope.LocalMachine); }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException)
        {
            Log("uninstall key unreadable; no code will be accepted");
            return RandomNumberGenerator.GetBytes(32);
        }
    }

    // Reached only when an accepted request has waited its full time.
    void CheckRemoval()
    {
        if (!_timer.IsDue || Interlocked.Exchange(ref _uninstalling, 1) != 0) return;
        // The window sees "Removing" in the meantime and tidies up the files in the user's own folder.
        new Thread(() => { Thread.Sleep(8000); FinishUninstall(); }).Start();
    }

    void FinishUninstall()
    {
        try
        {
            Log("waiting time over; uninstalling");
            _stop.Cancel();
            _starts?.Dispose();
            foreach (var t in _threads) t.Join(3000);
            bool clean = false;
            for (int i = 0; i < 10 && !(clean = _engine.ReleaseForUninstall() & _installs.RemoveAll()); i++) Thread.Sleep(1000);
            // Keep the record if a file could not be released, so a later install can finish the job.
            if (!clean) Log("some permission entries remain");

            try { _sites.RemoveAll(); } catch (Exception e) { Log("site entries: " + e.Message); }

            using (var k = Registry.LocalMachine.OpenSubKey(Install.RunKey, true)) k?.DeleteValue("GameLock", false);
            Registry.LocalMachine.DeleteSubKeyTree(Install.UninstallKey, false);
            File.Delete(Install.Shortcut);
            // Added locks, marks and sites stay. The key and the wizard's choices belong to this installation only.
            foreach (var f in Install.ChosenOnce) File.Delete(Path.Combine(Install.StateDir, f));
            Unregister();
            RemoveProgramFolder();
        }
        catch (Exception e) { Log("uninstall: " + e); }
        Stop();
    }

    static void RemoveProgramFolder()
    {
        var dir = Install.ProgramDir;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Install.AppExe)))
            using (p) new WindowsProcesses().Terminate(p.Id, Path.Combine(dir, Install.AppExe));
        // This process still runs from the folder, so a short-lived command deletes it once we are gone.
        Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c for /L %i in (1,1,30) do @(if exist \"{dir}\" (rmdir /s /q \"{dir}\" & ping -n 2 127.0.0.1 >nul))")
        { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
    }

    static void Unregister()
    {
        var scm = OpenSCManagerW(null, null, 1);
        var svc = OpenServiceW(scm, Install.ServiceName, 0x10000);
        if (svc != 0) { DeleteService(svc); CloseServiceHandle(svc); }
        if (scm != 0) CloseServiceHandle(scm);
    }

    void Log(string message)
    {
        lock (_logGate)
        {
            try
            {
                var path = Path.Combine(Install.StateDir, "log.txt");
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".old", true);
                var at = _clock?.UtcNow is { } t ? t.ToString("yyyy-MM-dd HH:mm:ss'Z'") : "(no trusted time)   ";
                File.AppendAllText(path, $"{at} {message}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint OpenSCManagerW(string? m, string? d, uint a);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint OpenServiceW(nint scm, string n, uint a);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool DeleteService(nint s);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(nint s);
}
