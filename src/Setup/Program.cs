using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using GameLock.Core;
using static GameLock.Core.L;
using GameLock.Wizard;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GameLock.Setup;

sealed class SetupException(string message) : Exception(message);

static class Program
{
    static IProgress _progress = null!;
    static void Say(string s) => _progress.Step(s);

    /// <summary>0 = installed and checked, 1 = something failed, 2 = the user left before anything changed.</summary>
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            var source = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            Before(args, source);
            // Rules from an earlier installation are kept as they are, so running the installer again cannot loosen them.
            bool update = FileStateStore.HasRules(Install.StateDir) || Exists(), started = false;
            var games = update ? [] : Detector.SteamGames(SteamLocator.Roots(SteamLocator.InstallPath()));
            using var w = new WizardForm(games, DateTime.Today, update, (rules, p) => { started = true; _progress = p; return Run(rules, source); });
            Application.Run(w);
            return w.Installed ? 0 : started ? 1 : 2;
        }
        catch (Exception e) { MessageBox.Show(T("安装失败：{0}", e.Message), "Game Lock", MessageBoxButtons.OK, MessageBoxIcon.Warning); return 2; }
    }

    static void Before(string[] args, string source)
    {
        if (!Environment.Is64BitOperatingSystem || !OperatingSystem.IsWindowsVersionAtLeast(10)) throw new SetupException(T("需要 64 位的 Windows 10 或 11。"));
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) throw new SetupException(T("需要管理员权限。"));
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // The key copy is sealed to one Windows account, so that must be the account that uses the computer.
        if (args.Length > 0 && !Paths.Trim(args[0]).Equals(Paths.Trim(profile), StringComparison.OrdinalIgnoreCase)) throw new SetupException(T("管理员提示里选了另一个账户。请用你平时使用的账户安装。"));
        foreach (var need in new[] { Install.AppExe, Install.ServiceExe, @"skill\SKILL.md", @"skill\GameLock.KeyHelper.exe" })
            if (!File.Exists(Path.Combine(source, need))) throw new SetupException(T("安装文件不完整，缺少 {0}。它可能被杀毒软件隔离了。", need));
    }

    static bool Run(UserRules? rules, string source)
    {
        if (Exists()) ReplaceExisting();
        bool registered = false;
        try
        {
            Say(T("正在准备数据文件夹…")); PrepareState(); SaveChoices(rules);
            Say(T("正在复制程序…")); CopyProgram(source);
            Say(T("正在安装技能…")); InstallSkill(source);
            Say(T("正在注册服务…")); Register(); registered = true;
            AddShortcuts();
            Say(T("正在启动服务…"));
            using var sc = new ServiceController(Install.ServiceName);
            sc.Start(); sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(60));
        }
        catch
        {
            // Do not leave a service that never worked.
            if (registered && !IsRunning()) Tool("sc.exe", false, "delete", Install.ServiceName);
            throw;
        }
        return CheckInstalled();
    }

    static bool Exists() => ServiceController.GetServices().Any(s => s.ServiceName.Equals(Install.ServiceName, StringComparison.OrdinalIgnoreCase));
    static bool IsRunning() { try { using var s = new ServiceController(Install.ServiceName); return s.Status == ServiceControllerStatus.Running; } catch (InvalidOperationException) { return false; } }
    static Reply? Ask(Request r) => PipeClient.SendAsync(r).GetAwaiter().GetResult();

    /// <summary>
    /// Swaps the program for the one in this package. Rules, waiting times and added locks live in the data folder and stay as they are,
    /// and files already locked stay locked meanwhile. No code is involved, so this cannot be used to get rid of the lock early.
    /// </summary>
    static void ReplaceExisting()
    {
        Say(T("正在停下旧版本…"));
        // Disabled first, so Windows does not restart the old one in between.
        Tool("sc.exe", true, "config", Install.ServiceName, "start=", "disabled");
        Tool("taskkill.exe", false, "/F", "/IM", Install.ServiceExe);
        Tool("taskkill.exe", false, "/F", "/IM", Install.AppExe);
        Tool("sc.exe", true, "delete", Install.ServiceName);
        for (int i = 0; Exists(); i++) { if (i > 30) throw new SetupException(T("旧服务没有移除，请重启电脑后再运行一次。")); Thread.Sleep(1000); }
    }

    static void PrepareState()
    {
        var dir = new DirectoryInfo(Install.StateDir);
        if (dir.Exists && dir.LinkTarget is not null) throw new SetupException(T("数据文件夹被换成了链接，已停止安装。"));
        dir.Create();
        // SYSTEM and administrators only. Everything the window needs comes through the service.
        Tool("icacls.exe", true, dir.FullName, "/setowner", "*S-1-5-32-544", "/T", "/L", "/C", "/Q");
        Tool("icacls.exe", true, dir.FullName, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F", "/Q");
        if (dir.EnumerateFileSystemInfos().Any()) Tool("icacls.exe", true, Path.Combine(dir.FullName, "*"), "/reset", "/T", "/L", "/C", "/Q");
        var allowed = new[] { "S-1-5-18", "S-1-5-32-544" };
        foreach (FileSystemAccessRule r in dir.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (!allowed.Contains(r.IdentityReference.Value)) throw new SetupException(T("数据文件夹的权限没有设好。"));

        // An existing key is never replaced.
        if (!File.Exists(Install.KeyFile)) File.WriteAllBytes(Install.KeyFile, ProtectedData.Protect(RandomNumberGenerator.GetBytes(32), null, DataProtectionScope.LocalMachine));
    }

    static void SaveChoices(UserRules? rules)
    {
        if (rules is not null) FileStateStore.WriteRules(Install.StateDir, rules);
        if (!FileStateStore.HasRules(Install.StateDir)) throw new SetupException(T("没有找到规则设置。"));
    }

    static void CopyProgram(string source)
    {
        var target = Install.ProgramDir;
        if (Directory.Exists(target)) Directory.Delete(target, true);
        foreach (var f in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, f);
            if (rel.StartsWith("skill\\", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("GameLock.Setup.", StringComparison.OrdinalIgnoreCase)) continue;
            var to = Path.Combine(target, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to);
        }
    }

    static void InstallSkill(string source)
    {
        Directory.CreateDirectory(Install.SkillDir);
        foreach (var f in new[] { "SKILL.md", "GameLock.KeyHelper.exe" }) File.Copy(Path.Combine(source, "skill", f), Path.Combine(Install.SkillDir, f), true);
        var key = ProtectedData.Unprotect(File.ReadAllBytes(Install.KeyFile), null, DataProtectionScope.LocalMachine);
        File.WriteAllBytes(Path.Combine(Install.SkillDir, "key.dat"), ProtectedData.Protect(Encoding.UTF8.GetBytes(Convert.ToBase64String(key)), null, DataProtectionScope.CurrentUser));
    }

    static void Register()
    {
        Tool("sc.exe", true, "create", Install.ServiceName, "binPath=", $"\"{Path.Combine(Install.ProgramDir, Install.ServiceExe)}\"", "start=", "auto", "obj=", "LocalSystem", "DisplayName=", "Game Lock");
        Tool("sc.exe", true, "failure", Install.ServiceName, "reset=", "0", "actions=", "restart/1000/restart/1000/restart/5000");
        Tool("sc.exe", true, "failureflag", Install.ServiceName, "1");
    }

    static void AddShortcuts()
    {
        var app = Path.Combine(Install.ProgramDir, Install.AppExe);
        using (var k = Registry.LocalMachine.CreateSubKey(Install.RunKey)) k.SetValue("GameLock", $"\"{app}\" --tray");
        using (var k = Registry.LocalMachine.CreateSubKey(Install.UninstallKey))
        {
            k.SetValue("DisplayName", "Game Lock"); k.SetValue("DisplayVersion", "1.0.0"); k.SetValue("Publisher", "Game Lock"); k.SetValue("DisplayIcon", app);
            k.SetValue("InstallLocation", Install.ProgramDir); k.SetValue("UninstallString", $"\"{app}\" --uninstall"); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
        }
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link = shell.CreateShortcut(Install.Shortcut);
        link.TargetPath = app; link.Save();
    }

    static void Tool(string exe, bool must, params string[] a)
    {
        var p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), a) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using var x = Process.Start(p)!;
        var text = x.StandardOutput.ReadToEnd(); x.WaitForExit();
        if (must && x.ExitCode != 0) throw new SetupException(T("{0} 返回 {1}：{2}", exe + " " + a[0], x.ExitCode, text.Trim()));
    }

    static bool CheckInstalled()
    {
        Say(T("正在检查安装结果，最多需要两分钟…"));
        var lines = new List<string>(); bool all = true;
        void Row(string name, bool? pass, string detail) { all &= pass != false; var l = $"[{(pass is null ? T("跳过") : pass.Value ? T("通过") : T("失败"))}] {name}{T("：")}{detail}"; lines.Add(l); _progress.Check(name, pass, detail); }

        bool running = IsRunning();
        Row(T("服务正在运行"), running, running ? T("是") : T("否"));
        Status? s = null;
        var wait = Stopwatch.StartNew();
        while (wait.Elapsed < TimeSpan.FromSeconds(75) && s is not { Synced: true }) { s = Ask(new("status"))?.Status ?? s; Thread.Sleep(1000); }
        Row(T("网络时间已同步"), s is { Synced: true }, s is null ? T("服务没有回应") : s.Synced ? T("当地时间 {0}", When(s.Local)) : T("没有取得，因此保持锁定；请检查网络"));
        if (s is null) Row(T("状态符合时间表"), false, T("服务没有回应"));
        else
        {
            var state = new FileStateStore(Install.StateDir);
            bool expected = Schedule.IsLocked(s.Rules.Hours, s.Utc, new WindowsTimeZoneSource().Current, state.Locks, state.Grace);
            Row(T("状态符合时间表"), s.Locked == expected, T("应为{0}，实际为{1}", expected ? T("锁定") : T("开放"), s.Locked ? T("锁定") : T("开放")));
        }

        CheckGames(s, Row);
        if (s is { Rules.ForbidInstalls: true }) CheckInstalls(Row);
        if (s is { Sites.Count: > 0 }) CheckSites(s.Sites, Row);

        var report = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), T("安装检查报告.txt"));
        lines.Insert(0, T("Game Lock 安装检查报告")); lines.Add(all ? T("结果：全部通过") : T("结果：有项目失败"));
        File.WriteAllLines(report, lines, new UTF8Encoding(true));
        return all;
    }

    static void CheckGames(Status? s, Action<string, bool?, string> row)
    {
        var name = T("锁定时其他游戏打不开");
        var policy = new TargetPolicy(SteamLocator.InstallPath, s?.Rules.AllowedGames ?? [], () => [], ExeInfoReader.Read, Paths.WindowsDir, Install.ProgramDir);
        var found = ExeScanner.Find(policy.ScanRoots());
        var acl = new NtfsDenyAcl();
        bool Denied(string f) => acl.Inspect(f) is { HasOurEntry: true };
        if (s is { Locked: false }) row(name, null, T("现在是开放时间"));
        else if (s is null) row(name, false, T("服务没有回应"));
        else if (found.FirstOrDefault(policy.IsBlocked) is not { } game) row(name, null, T("没有找到其他 Steam 游戏"));
        else
        {
            for (int i = 0; i < 30 && found.Any(f => policy.IsBlocked(f) && !Denied(f)); i++) Thread.Sleep(1000);
            int open = found.Count(f => policy.IsBlocked(f) && !Denied(f));
            if (open > 0) row(name, false, T("有 {0} 个游戏文件没有锁上", open));
            else
            {
                try { using var p = Process.Start(new ProcessStartInfo(game) { UseShellExecute = false }); row(name, false, T("{0} 启动了", Path.GetFileName(game))); }
                catch (Win32Exception e) { row(name, e.NativeErrorCode == 5, e.NativeErrorCode == 5 ? T("Windows 拒绝启动 {0}", Path.GetFileName(game)) : e.Message); }
            }
        }
        var allowed = found.Where(f => !policy.IsBlocked(f)).ToList();
        if (SteamLocator.InstallPath() is { } steam) allowed.Add(Path.Combine(steam, "steam.exe"));
        row(T("Steam 和允许的游戏没有被锁"), !allowed.Any(Denied), allowed.Any(Denied) ? T("有文件被误锁") : T("是"));
    }

    static void CheckInstalls(Action<string, bool?, string> row)
    {
        if (SteamLocator.InstallPath() is not { } steam || Path.Combine(steam, "steamapps", "common") is not { } common || !Directory.Exists(common)) { row(T("不能安装新游戏"), null, T("没有找到 Steam 游戏文件夹")); return; }
        var acl = new NtfsDenyAcl(NtfsDenyAcl.AddFolder); bool on = false;
        for (int i = 0; i < 15 && !(on = acl.Inspect(common) is { HasOurEntry: true }); i++) Thread.Sleep(1000);
        row(T("不能安装新游戏"), on, on ? T("已禁止新建游戏文件夹") : T("没有设置成功"));
    }

    static void CheckSites(IReadOnlyList<string> sites, Action<string, bool?, string> row)
    {
        foreach (var (browser, key) in new[] { ("Chrome", @"SOFTWARE\Policies\Google\Chrome\URLBlocklist"), ("Edge", @"SOFTWARE\Policies\Microsoft\Edge\URLBlocklist") })
        {
            bool set = false;
            for (int i = 0; i < 15 && !set; i++)
            {
                using (var k = Registry.LocalMachine.OpenSubKey(key)) set = k is not null && sites.All(d => k.GetValueNames().Any(n => k.GetValue(n) as string == d));
                if (!set) Thread.Sleep(1000);
            }
            row(T("{0} 的封网站设置", browser), set, set ? T("已写入；请重启浏览器后打开其中一个网站确认") : T("没有写入"));
        }
        bool hosts = false;
        try { hosts = File.ReadAllText(Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts")).Contains("0.0.0.0 " + sites[0]); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        row(T("hosts 文件"), hosts, hosts ? T("已写入") : T("没有写入，可能被杀毒软件拦住了"));
    }
}
