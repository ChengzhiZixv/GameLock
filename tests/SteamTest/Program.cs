// Realistic test with the real Steam. Runs without administrator rights. Never part of dist.
// Usage: GameLock.SteamTest <evidence folder>        run
//        GameLock.SteamTest <evidence folder> restore  put permissions back after an interrupted run
using System.ComponentModel; using System.Diagnostics; using System.Drawing; using System.Drawing.Imaging; using System.Text.Json; using System.Text.RegularExpressions; using System.Windows.Forms;
using GameLock.Core; using Microsoft.Win32;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var evidence = Path.GetFullPath(args[0]); Directory.CreateDirectory(evidence);
var stateDir = Path.Combine(Path.GetTempPath(), "gamelock-steamtest"); var savedFile = Path.Combine(stateDir, "saved-permissions.json");
var steam = SteamLocator.InstallPath() ?? throw new Exception("no Steam"); var steamExe = Path.Combine(steam, "steam.exe"); var common = Path.Combine(steam, "steamapps", "common");
if (!FileStateStore.HasRules(stateDir)) FileStateStore.WriteRules(stateDir, new(new(new(2027, 1, 2, 20, 0, 0), TimeSpan.FromHours(20), TimeSpan.FromHours(22)), ["VRChat"], true, []));
var store = new FileStateStore(stateDir);
var policy = new TargetPolicy(() => steam, ["VRChat"], () => [], ExeInfoReader.Read, Paths.WindowsDir, Install.ProgramDir);
bool Blocked(string? p) => p is not null && Paths.IsUnder(p, steam) && policy.IsBlocked(p);
var denier = new Denier(new NtfsDenyAcl(), store, Blocked);
if (args.Length > 1 && args[1] == "restore") { denier.RemoveAll(); return VerifyRestore() ? 0 : 1; }

var win = new WindowsProcesses();
string[] Running() => [.. win.ListPids().Select(win.PathOf).OfType<string>().Where(p => Paths.IsUnder(p, steam))];
if (Running().Length > 0) { Console.WriteLine("SKIPPED: Steam or a game is already running."); return 2; }

var results = new List<string>(); bool all = true; int shot = 0;
void Row(string layer, string what, bool? pass, string detail) { if (pass == false) all = false; var l = $"{layer} | {what} | {detail} | {(pass is null ? "SKIP" : pass.Value ? "PASS" : "FAIL")}"; results.Add(l); Console.WriteLine(l); }
void Shot(string name)
{
    try { var b = Screen.PrimaryScreen!.Bounds; using var full = new Bitmap(b.Width, b.Height); using (var g = Graphics.FromImage(full)) g.CopyFromScreen(b.Location, Point.Empty, b.Size); using var half = new Bitmap(full, b.Width / 2, b.Height / 2); half.Save(Path.Combine(evidence, $"steam-{++shot:00}-{name}.jpg"), ImageFormat.Jpeg); }
    catch (Exception e) when (e is Win32Exception or System.Runtime.InteropServices.ExternalException) { Console.WriteLine("screenshot failed: " + e.Message); }
}

// Save permissions before anything changes them.
var files = ExeScanner.Find([common]); File.WriteAllText(savedFile, JsonSerializer.Serialize(files.ToDictionary(f => f, f => NtfsDenyAcl.RawSddl(f))));
var others = win.ListPids().Select(p => (p, path: win.PathOf(p))).Where(x => x.path is not null && Regex.IsMatch(Path.GetFileName(x.path), "^(chrome|msedge|code|claude)\\.exe$", RegexOptions.IgnoreCase)).ToList();

var clock = new TestClock(); var closed = new List<string>(); var seen = new Dictionary<int, Life>(); var gate = new object(); var stop = new CancellationTokenSource(); var threads = new List<Thread>();
DateTime At(string local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.Parse(local), TimeZoneInfo.Local);
DateTime? locked = At("2027-03-01 12:00"), open = At("2027-03-01 21:00"), ten = At("2027-03-01 22:00");
clock.UtcNow = locked;
var swap = new Switch(denier); var engine = new Engine(clock, new WindowsTimeZoneSource(), store, new Scope(policy, Blocked, common), swap, new Fence(win, Blocked), new SystemMonotonicClock(), m => { if (m.StartsWith("closed ")) lock (gate) closed.Add(m[7..]); });
void Loop(Action a, int ms) { var t = new Thread(() => { while (!stop.IsCancellationRequested) { try { a(); } catch (Exception e) { Console.WriteLine("engine: " + e.Message); } Thread.Sleep(ms); } }) { IsBackground = true }; threads.Add(t); t.Start(); }
// Independent observer: notes every blocked program that exists, however briefly, and how long it lived.
void Observe() { var pids = win.ListPids(); lock (gate) { foreach (var id in pids) if (!seen.ContainsKey(id)) { var p = win.PathOf(id); seen[id] = new(Blocked(p) ? p : null, Stopwatch.StartNew()); } foreach (var id in seen.Keys.Except(pids).ToList()) { if (seen[id].Path is { } p) gone.Add((p, seen[id].Watch.ElapsedMilliseconds)); seen.Remove(id); } } }
int exitCode = 1;
// A banner on top tells whoever is at the screen what should be happening.
Label? banner = null; using var bannerUp = new ManualResetEventSlim();
var ui = new Thread(() => { var f = new Form { Text = "Game Lock 测试", TopMost = true, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, BackColor = Color.DarkBlue, ShowInTaskbar = false, Size = new(1100, 90) }; f.Location = new((Screen.PrimaryScreen!.Bounds.Width - f.Width) / 2, 0); banner = new Label { Dock = DockStyle.Fill, ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", 14), TextAlign = ContentAlignment.MiddleCenter }; f.Controls.Add(banner); f.Shown += (_, _) => bannerUp.Set(); Application.Run(f); }) { IsBackground = true }; ui.SetApartmentState(ApartmentState.STA); ui.Start(); bannerUp.Wait(5000);
void Say(string t) { if (banner is { IsHandleCreated: true } b) b.BeginInvoke(() => b.Text = "Game Lock 测试中，请不要关闭弹出的窗口\n" + t); }
try
{
    Say("锁定状态：Steam 能开，其他游戏应该打不开"); engine.Enforce(); engine.Rescan(); Loop(engine.Enforce, 200); Loop(engine.Rescan, 1000); Loop(Observe, 15);
    int deny = files.Count(f => NtfsDenyAcl.RawSddl(f)!.Contains("(D;;WP;;;WD)")), expect = files.Count(Blocked);
    Row("L1", "deny entries on every blocked file, none on VRChat", deny == expect && files.Where(f => !Blocked(f)).All(f => !NtfsDenyAcl.RawSddl(f)!.Contains("(D;;WP;;;WD)")), $"{deny}/{expect} files");
    if (deny != expect) throw new Exception("permissions cannot be changed here");

    Shell(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Steam", "Steam.lnk"));
    bool signedIn = Until(60, () => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", 0) is int u && u != 0);
    Thread.Sleep(8000); Shot("steam-started-while-locked");
    Row("L1", "Steam from its shortcut, locked: must run", Running().Contains(steamExe, StringComparer.OrdinalIgnoreCase), signedIn ? "running, signed in by its own saved login" : "running, not signed in");
    Shell("steam://open/games"); Thread.Sleep(3000); Shot("library"); Row("L1", "library link, locked: Steam must stay", Running().Contains(steamExe, StringComparer.OrdinalIgnoreCase), "Steam still running");

    var stardew = Path.Combine(common, "Stardew Valley", "Stardew Valley.exe"); var id = AppId("Stardew Valley"); var vr = AppId("VRChat");
    if (signedIn) Never("game link steam://rungameid/" + id, () => Shell("steam://rungameid/" + id), 10000, "game-link");
    else Row("L1", "game link", null, "Steam not signed in");
    foreach (var g in new[] { stardew, Path.Combine(common, "YiXianPai", "YiXianPai.exe"), Path.Combine(common, "Sid Meier's Civilization VI", "Base", "Binaries", "Win64Steam", "CivilizationVI.exe") })
        if (File.Exists(g)) Never("start directly: " + Path.GetFileName(g), () => Direct(g), 1500, "direct");
    Never("start a game 10 times quickly", () => { for (int i = 0; i < 10; i++) { Direct(stardew); Thread.Sleep(100); } }, 1500, "ten-times");
    clock.UtcNow = null; Never("game with no internet time", () => Direct(stardew), 1500, "no-time"); clock.UtcNow = locked;

    if (signedIn)
    {
        Say("锁定状态：VRChat 应该能打开，约 20 秒后测试自己关掉它"); Shell("steam://rungameid/" + vr); bool up = Until(75, () => Running().Any(p => p.EndsWith(@"\VRChat.exe", StringComparison.OrdinalIgnoreCase))); if (up) Thread.Sleep(20000); Shot("vrchat");
        bool still = Running().Any(p => p.EndsWith(@"\VRChat.exe", StringComparison.OrdinalIgnoreCase)); Row("L1", "VRChat through Steam, locked: must run", up && still, up ? still ? "running after 20 s" : "started, then exited" : "did not appear in 75 s");
        End(p => p.Contains(@"\common\VRChat\", StringComparison.OrdinalIgnoreCase));
    }

    Say("只测第二层：星露谷可能一闪，然后马上被关掉"); swap.On = false; denier.RemoveAll(); Row("L2", "layer 1 off", files.All(f => !NtfsDenyAcl.RawSddl(f)!.Contains("(D;;WP;;;WD)")), "no deny entries left");
    for (int i = 0; i < 3; i++) Quick("start directly, try " + (i + 1), () => Direct(stardew), 3000);
    if (signedIn) Quick("game link", () => Shell("steam://rungameid/" + id), 20000);
    Quick("start 10 times quickly", () => { for (int i = 0; i < 10; i++) { Direct(stardew); Thread.Sleep(100); } }, 3000);

    Say("模拟开放时段（21:00）：星露谷本来就应该打开，并保持 1 分钟"); swap.On = true; clock.UtcNow = open; Thread.Sleep(1500); int before; lock (gate) before = closed.Count;
    if (signedIn) Shell("steam://rungameid/" + id); else Direct(stardew);
    bool ran = Until(60, () => Running().Contains(stardew, StringComparer.OrdinalIgnoreCase)); if (ran) { Thread.Sleep(60000); Shot("open-window-60s"); }
    ran &= Running().Contains(stardew, StringComparer.OrdinalIgnoreCase); lock (gate) ran &= closed.Count == before; Row("OPEN", "game at 21:00 stays open for 60 s", ran, ran ? "running after 60 s" : "not running");
    var w = Stopwatch.StartNew(); clock.UtcNow = ten; bool shut = ran && Until(10, () => !Running().Any(Blocked)); Row("OPEN", "game closes at 22:00", shut && w.ElapsedMilliseconds < 1500, ran ? $"{w.ElapsedMilliseconds} ms after the clock moved" : "not tested: the game was not running"); Shot("closed-at-ten");
    bool sr = Running().Contains(steamExe, StringComparer.OrdinalIgnoreCase); Row("OPEN", "Steam still running after 22:00", sr, sr ? "running" : "not running");
    var wrong = closed.Where(p => !Blocked(p)).ToList(); Row("ALL", "nothing but blocked games was closed", wrong.Count == 0, $"{closed.Count} closed, all blocked games");
    var kinds = others.Select(o => Path.GetFileName(o.path!).ToLowerInvariant()).Distinct().ToList(); var after = win.ListPids().Select(win.PathOf).OfType<string>().Select(p => Path.GetFileName(p).ToLowerInvariant()).ToHashSet();
    Row("ALL", "browser, VS Code, Claude still running", kinds.All(after.Contains), kinds.Count == 0 ? "none were running" : string.Join(", ", kinds));
    exitCode = all ? 0 : 1;
}
catch (Exception e) { Row("ALL", "test aborted", false, e.Message); }
finally
{
    Say("正在还原权限并退出 Steam"); stop.Cancel(); foreach (var t in threads) t.Join(3000);
    denier.RemoveAll(); bool ok = VerifyRestore(); Row("ALL", "permissions identical to before", ok, $"{files.Count} files compared"); if (!ok) exitCode = 1;
    // Only what this test started: a game first, then Steam by its own shutdown command.
    End(p => p.StartsWith(common, StringComparison.OrdinalIgnoreCase)); if (Running().Length > 0) { Process.Start(steamExe, "-shutdown"); Until(30, () => Running().Length == 0); }
    Row("ALL", "Steam closed again", Running().Length == 0, Running().Length + " Steam processes left");
    File.WriteAllLines(Path.Combine(evidence, "steam-test.txt"), results);
}
return all ? exitCode : 1;

bool VerifyRestore() { var was = JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(savedFile))!; var bad = was.Where(x => File.Exists(x.Key) && NtfsDenyAcl.RawSddl(x.Key) != x.Value).Select(x => x.Key).ToList(); foreach (var b in bad) Console.WriteLine("DIFFERENT: " + b); return bad.Count == 0; }
static void Shell(string what) { using var p = Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); }
static string Direct(string exe) { try { using var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }); return "started"; } catch (Win32Exception e) { return "error " + e.NativeErrorCode; } }
static bool Until(int seconds, Func<bool> f) { var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < seconds) { if (f()) return true; Thread.Sleep(50); } return f(); }
string AppId(string dir) => Directory.GetFiles(Path.Combine(steam, "steamapps"), "appmanifest_*.acf").Where(f => Regex.IsMatch(File.ReadAllText(f), "\"installdir\"\\s+\"" + Regex.Escape(dir) + "\"")).Select(f => Regex.Match(f, "\\d+(?=\\.acf)").Value).First();
void End(Func<string, bool> f) { foreach (var pid in win.ListPids()) if (win.PathOf(pid) is { } p && Paths.IsUnder(p, steam) && f(p)) win.Terminate(pid, p); Thread.Sleep(1500); }
void Never(string what, Action go, int wait, string name)
{
    lock (gate) gone.Clear(); go(); Thread.Sleep(wait); Shot(name);
    lock (gate) { int n = gone.Count + seen.Values.Count(v => v.Path is not null); Row("L1", what, n == 0, n == 0 ? "never started" : n + " processes appeared"); }
}
void Quick(string what, Action go, int wait)
{
    int before; lock (gate) { gone.Clear(); before = closed.Count; }
    go(); var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < wait) { lock (gate) if (closed.Count > before && gone.Count > 0 && !seen.Values.Any(v => v.Path is not null) && w.ElapsedMilliseconds > 1500) break; Thread.Sleep(20); }
    Shot("layer2"); lock (gate) { int left = seen.Values.Count(v => v.Path is not null); long max = gone.Count > 0 ? gone.Max(g => g.Ms) : -1; Row("L2", what, left == 0 && closed.Count > before && max < 1000, closed.Count == before ? "no process seen by the engine" : $"{closed.Count - before} closed, longest life {(max < 0 ? "under 15" : max)} ms"); }
}

sealed record Life(string? Path, Stopwatch Watch);
sealed class TestClock : ITrustedClock { public DateTime? UtcNow { get; set; } }
sealed class Scope(ITargetPolicy p, Func<string?, bool> blocked, string root) : ITargetPolicy { public bool IsBlocked(string? x) => blocked(x) && p.IsBlocked(x); public IReadOnlyList<string> ScanRoots() => [root]; }
sealed class Fence(IProcessSystem w, Func<string?, bool> blocked) : IProcessSystem { public int[] ListPids() => w.ListPids(); public string? PathOf(int id) => w.PathOf(id) is { } p && blocked(p) ? p : null; public bool Terminate(int id, string p) => blocked(p) && w.Terminate(id, p); }
sealed class Switch(IDenier d) : IDenier { public volatile bool On = true; public int Apply(IEnumerable<string> p) => On ? d.Apply(p) : 0; public bool RemoveAll() => d.RemoveAll(); public bool HasEntries => d.HasEntries; }
static partial class Program { static readonly List<(string Path, long Ms)> gone = []; }
