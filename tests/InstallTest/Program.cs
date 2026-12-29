// Checks with the real Steam that a new game cannot be installed. The person at the screen clicks "install"; this program never does.
using System.Diagnostics; using System.Drawing; using System.Text.RegularExpressions; using System.Windows.Forms; using GameLock.Core;
Console.OutputEncoding = System.Text.Encoding.UTF8;
var steam = SteamLocator.InstallPath()!; var apps = Path.Combine(steam, "steamapps"); var common = Path.Combine(apps, "common"); var log = Path.Combine(steam, "logs", "content_log.txt"); var win = new WindowsProcesses();
int Running() => win.ListPids().Select(win.PathOf).Count(p => p is not null && Paths.IsUnder(p, steam));
if (Running() > 0) { Console.WriteLine("SKIPPED: Steam is already running."); return 2; }
var store = new FileStateStore(Path.Combine(Path.GetTempPath(), "gamelock-installtest")); // no rules needed here
 var guard = new InstallGuard(["VRChat"], store.Journal("a.json"), store.Journal("b.json"), store.LoadAllowedGames, store.SaveAllowedGames);
Label? banner = null; using var up = new ManualResetEventSlim();
var ui = new Thread(() => { var f = new Form { TopMost = true, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, BackColor = Color.DarkBlue, ShowInTaskbar = false, Size = new(1100, 90) }; f.Location = new((Screen.PrimaryScreen!.Bounds.Width - f.Width) / 2, 0); banner = new Label { Dock = DockStyle.Fill, ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", 14), TextAlign = ContentAlignment.MiddleCenter }; f.Controls.Add(banner); f.Shown += (_, _) => up.Set(); Application.Run(f); }) { IsBackground = true }; ui.SetApartmentState(ApartmentState.STA); ui.Start(); up.Wait(5000);
void Say(string t) => banner!.BeginInvoke(() => banner.Text = t);
string[] Manifests() => Directory.GetFiles(apps, "appmanifest_*.acf"); string[] Dirs(string d) => Directory.Exists(d) ? Directory.GetDirectories(d) : [];
var manifests = Manifests(); var folders = Dirs(common); var staging = Dirs(Path.Combine(apps, "downloading")); var before = folders.Append(common).ToDictionary(p => p, NtfsDenyAcl.RawSddl); long logStart = new FileInfo(log).Length; int code = 1;
bool Until(int s, Func<bool> f) { var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < s) { if (f()) return true; Thread.Sleep(500); } return f(); }
string NewLog() { using var s = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); s.Seek(Math.Min(logStart, s.Length), SeekOrigin.Begin); return new StreamReader(s).ReadToEnd(); }
try
{
    guard.Apply([common], common); Say("Game Lock 测试：正在打开 Steam…");
    Process.Start(new ProcessStartInfo(Path.Combine(steam, "steam.exe")) { UseShellExecute = true }); Thread.Sleep(20000); Process.Start(new ProcessStartInfo("steam://open/games") { UseShellExecute = true });
    Say("请在 Steam 库里选一个没有安装的游戏，点“安装”。预期：装不上。\n测试最多等 3 分钟，结束后会自动退出 Steam。");
    string Attempted() => string.Join(",", Regex.Matches(NewLog(), @"AppID (\d+) ").Select(m => m.Groups[1].Value).Distinct().Where(id => !manifests.Any(m => m.EndsWith($"_{id}.acf"))));
    bool tried = Until(180, () => { guard.Apply([common], common); return Attempted() != "" || Manifests().Except(manifests).Any(); });
    if (!tried) { Console.WriteLine("SKIPPED: nobody clicked install within 3 minutes."); code = 2; }
    else
    {
        Say("已看到安装请求，再观察 40 秒…"); var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < 40) { guard.Apply([common], common); Thread.Sleep(1000); }
        var id = Attempted(); var text = string.Join("\n", NewLog().Split('\n').Where(l => id.Split(',').Any(i => i != "" && l.Contains("AppID " + i)))); Console.WriteLine(text);
        var added = Dirs(common).Except(folders).ToList(); long bytes = Dirs(Path.Combine(apps, "downloading")).Except(staging).SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)).Sum(f => new FileInfo(f).Length);
        bool started = Regex.IsMatch(text, "update started"), held = NtfsDenyAcl.RawSddl(common)!.Contains("(D;;LC;;;WD)"); bool ok = added.Count == 0 && !text.Contains("Fully Installed") && !started;
        Console.WriteLine($"app {id}: new folders {added.Count}, download started {started}, staged {bytes / 1e6:F0} MB, entry still in place {held} -> {(ok ? "PASS" : "FAIL")}"); code = ok ? 0 : 1;
    }
}
finally
{
    Say("正在退出 Steam 并还原权限…"); if (Running() > 0) { Process.Start(Path.Combine(steam, "steam.exe"), "-shutdown"); Until(40, () => Running() == 0); }
    guard.RemoveAll(); bool same = before.All(b => !Directory.Exists(b.Key) || NtfsDenyAcl.RawSddl(b.Key) == b.Value); Console.WriteLine($"permissions identical {same}, Steam processes left {Running()}");
    foreach (var m in Manifests().Except(manifests)) Console.WriteLine("LEFT BY THIS TEST: " + m); foreach (var d in Dirs(Path.Combine(apps, "downloading")).Except(staging).Concat(Dirs(common).Except(folders))) Console.WriteLine("LEFT BY THIS TEST: " + d);
    if (!same) code = 1;
}
return code;
