// Shows the setup wizard with what is really on this computer. Installs nothing.
// With a folder argument it walks through the wizard and the main window by itself, in every language, and saves pictures.
using System.Drawing.Imaging; using System.Reflection; using System.Windows.Forms; using GameLock.App; using GameLock.Core; using GameLock.Wizard;
static class P
{
    static T Get<T>(object o, string n) => (T)o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(o)!;
    static void Shot(Form f, string file) { Application.DoEvents(); using var b = new Bitmap(f.Width, f.Height); f.DrawToBitmap(b, new(0, 0, f.Width, f.Height)); b.Save(file, ImageFormat.Png); }
    static bool Pretend(UserRules? r, IProgress p) { p.Step(L.T("正在复制程序…")); Thread.Sleep(300); p.Check(L.T("服务正在运行"), true, L.T("是")); p.Check(L.T("网络时间已同步"), true, L.T("当地时间 {0}", L.When(DateTime.Now))); p.Check(L.T("锁定时其他游戏打不开"), null, L.T("现在是开放时间")); return true; }
    static IEnumerable<T> All<T>(Control c) where T : Control => c.Controls.Cast<Control>().SelectMany(x => All<T>(x)).Concat(c.Controls.OfType<T>());
    static void Wait(Func<bool> done) { for (var end = DateTime.UtcNow.AddSeconds(5); !done() && DateTime.UtcNow < end; Thread.Sleep(20)) Application.DoEvents(); Application.DoEvents(); }
    static void During(Form f, Action a) { f.Shown += (_, _) => { a(); if (f.Visible && f.DialogResult == DialogResult.None) f.Dispose(); }; f.ShowDialog(); }

    /// <summary>Every page: no visible row may be cut off, no two may overlap, and the hours must have room for several periods.</summary>
    static void Check(Form m, string state)
    {
        var wrong = new List<string>();
        for (int page = 0; page < 5; page++)
        {
            All<NavItem>(m).ElementAt(page).Checked = true; Application.DoEvents();
            var table = Get<Panel>(m, "_body").Controls.OfType<TableLayoutPanel>().Single(); var rows = table.Controls.Cast<Control>().Where(c => c.Visible).OrderBy(c => c.Top).ToList();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Right > table.ClientSize.Width || rows[i].Controls.OfType<Control>().Any(c => c.Visible && c.Right > rows[i].Width)) wrong.Add($"page {page}: {rows[i].GetType().Name} is too wide");
                if (rows[i].Bottom > table.ClientSize.Height) wrong.Add($"page {page}: {rows[i].GetType().Name} is cut off");
                if (i > 0 && rows[i].Top < rows[i - 1].Bottom) wrong.Add($"page {page}: {rows[i].GetType().Name} overlaps");
            }
            if (page == 3 && Get<TableLayoutPanel>(m, "_daily") is { Parent: Panel box } list && (list.Height > box.ClientSize.Height != box.VerticalScroll.Visible || list.Right > box.ClientSize.Width)) wrong.Add("page 3: limits cut off");
            if (page == 2 && Get<Panel>(m, "_slotPlace").Height < 200) wrong.Add("page 2: no room for the hours");
        }
        Console.WriteLine($"layout OK {state}: {wrong.Count == 0} {string.Join("; ", wrong)}");
    }

    [STAThread] static int Main(string[] a)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Console.OutputEncoding = System.Text.Encoding.UTF8;
        var games = Detector.SteamGames(SteamLocator.Roots(SteamLocator.InstallPath())); foreach (var g in games) Console.WriteLine($"GAME {g.Name} [{g.Folder}]");
        if (a.Length == 0) { using var f = new WizardForm(games, DateTime.Today, false, Pretend); f.ShowDialog(); return 0; }
        foreach (var (code, _) in L.All)
        {
            L.Use(code); string N(string n) => Path.Combine(a[0], $"ui-{code}-{n}.png");
            using var w = new WizardForm(games, DateTime.Today, false, Pretend);
            During(w, () =>
            {
                var next = Get<Button>(w, "_next"); Shot(w, N("0")); next.PerformClick();
                var ed = Get<SlotEditor>(w, "_slots"); var add = All<Button>(ed).First(b => b.Text.StartsWith('+'));
                add.PerformClick(); add.PerformClick(); Application.DoEvents(); // three boxes; change the first, remove the third
                var days = All<ComboBox>(ed).ToList(); days[1].SelectedIndex = 4; var times = All<DateTimePicker>(ed).ToList(); times[2].Value = new(2000, 1, 1, 14, 0, 0); times[3].Value = new(2000, 1, 1);
                All<Button>(ed).Last(b => b.Text == L.T("删除")).PerformClick(); Application.DoEvents(); Shot(w, N("2"));
                var end = Get<DateTimePicker>(w, "_end"); end.Checked = true; end.Value = DateTime.Today.AddDays(30); Shot(w, N("2b")); end.Checked = false; Application.DoEvents(); next.PerformClick();
                var list = Get<CheckedListBox>(w, "_gameList"); for (int i = 0; i < games.Count; i++) if (games[i].Folder == "VRChat") list.SetItemChecked(i, true);
                Get<CheckBox>(w, "_forbid").Checked = true; Get<SiteInput>(w, "_sites").Box.Text = "https://book.qidian.com/info/1010868264/?a=1  https://www.example.com/"; Shot(w, N("3")); next.PerformClick(); Shot(w, N("4"));
                Get<CheckBox>(w, "_agree").Checked = true; next.PerformClick(); Wait(() => w.Installed); Shot(w, N("4b"));
            });
            using (var u = new WizardForm(games, DateTime.Today, true, Pretend)) During(u, () => { Get<Button>(u, "_next").PerformClick(); Shot(u, N("1u")); });
            Console.WriteLine($"{code} {w.Installed} {System.Text.Json.JsonSerializer.Serialize(w.Rules)}"); if (w.Rules is not { } rules) return 1;
            using var q = new QuestionDialog();
            During(q, () =>
            {
                var ok = Get<FlowLayoutPanel>(q, "Bar").Controls.OfType<Button>().First(b => b.Text == L.T("下一题"));
                for (int i = 0; i < 10; i++) { Get<FlowLayoutPanel>(q, "_options").Controls.OfType<RadioButton>().First().Checked = true; if (i == 3) Shot(q, N("5")); ok.PerformClick(); }
                Shot(q, N("6")); ok.PerformClick();
            });
            Console.WriteLine($"questions {q.DialogResult} {string.Join(",", q.Answers)}");
            using var show = new EventWaitHandle(false, EventResetMode.AutoReset); using var ask = new EventWaitHandle(false, EventResetMode.AutoReset); using var m = new MainForm(false, false, show, ask);
            During(m, () =>
            {
                Get<System.Windows.Forms.Timer>(m, "_timer").Stop(); var t = DateTime.UtcNow; for (var end = DateTime.UtcNow.AddSeconds(3); DateTime.UtcNow < end; Thread.Sleep(50)) Application.DoEvents(); // let the failed connection finish
                List<LimitView> limits = [new(new(LimitKind.Game, "VRChat", "", 90), 47 * 60, true, 43 * 60), new(new(LimitKind.Site, "bilibili.com", "", 30), 12 * 60, false, 18 * 60, new("", 60, t), DateTime.Now.AddHours(5)), new(new(LimitKind.Program, "a.exe", "Some Program With a Rather Long Name", 20), 1200, false, 0), new(new(LimitKind.Game, "Stardew Valley", "", 0, rules.Hours.Slots), 0, false, 3000)];
                m.GetType().GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(m, [new Status(true, true, t, t, "", t.AddHours(3), t.AddHours(3), false, false, 9, [], [], ["qidian.com"], rules, [], new(t.AddHours(5), TimeSpan.FromHours(6)), t.AddHours(5), false, new(rules.Hours with { Slots = [rules.Hours.Slots[0]] }, t.AddHours(6)), t.AddHours(6), 2, limits)]);
                for (int i = 0; i < 5; i++) { All<NavItem>(m).ElementAt(i).Checked = true; Shot(m, N("7" + "abcde"[i])); }
                Check(m, "waiting");
                // The everyday state: nothing waiting and no removal. Rendered while another page is open, like the timer does.
                All<NavItem>(m).ElementAt(1).Checked = true;
                m.GetType().GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(m, [new Status(true, true, t, t, "", t.AddHours(3), t.AddHours(3), false, false, 9, [], [], ["qidian.com"], rules, [], GraceLeft: 3, Limits: limits)]);
                for (int i = 0; i < 5; i++) { All<NavItem>(m).ElementAt(i).Checked = true; Shot(m, N("8" + "abcde"[i])); }
                Check(m, "everyday");
                m.GetType().GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(m, [new Status(false, true, t, t, "", t.AddHours(3), t.AddHours(3), false, false, 0, [], [], ["qidian.com"], rules, [], GraceLeft: 3)]);
                All<NavItem>(m).ElementAt(3).Checked = true; Shot(m, N("8g")); Check(m, "no limits"); m.Size = m.MinimumSize; Check(m, "smallest window"); All<NavItem>(m).ElementAt(3).Checked = true; Shot(m, N("8h")); m.ClientSize = new(880, 640);
                List<LimitItem> apps = [.. games.Select(g => new LimitItem(LimitKind.Game, g.Folder, "", g.Name)), .. InstalledPrograms.Find()]; Console.WriteLine($"programs found {apps.Count}");
                LimitView folder = new(new(LimitKind.Folder, "Games", "", 60, null, [new(LimitKind.Site, "bilibili.com", "", "bilibili.com"), .. apps.Take(3)]), 1200, true, 2400);
                limits.Insert(0, folder with { New = new("", 90, t, null, [.. apps.Take(2)]), NewLocal = DateTime.Now.AddHours(5) });
                m.GetType().GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(m, [new Status(false, true, t, t, "", t.AddHours(3), t.AddHours(3), false, false, 0, [], [], ["qidian.com"], rules, [], GraceLeft: 3, Limits: limits)]); Shot(m, N("8i")); Check(m, "folder");
                foreach (var (d, n) in new[] { (new FolderDialog(apps), "9e"), (new FolderDialog(apps, folder), "9f"), (new FolderDialog(apps, folder with { Limit = folder.Limit with { Minutes = 0, Slots = rules.Hours.Slots } }), "9g") }) using (d) During(d, () => Shot(d, N(n)));
                foreach (var (d, n) in new[] { (new LimitDialog(games), "9a"), (new LimitDialog([], limits[1]), "9b"), (new LimitDialog([]), "9c"), (new LimitDialog([], limits[3]), "9d") }) using (d) During(d, () => Shot(d, N(n)));
                All<NavItem>(m).ElementAt(2).Checked = true; var plus = All<Button>(m).First(b => b.Text.StartsWith('+')); var save = Get<Button>(m, "_save");
                Console.WriteLine($"save OK before: {!save.Enabled}"); plus.PerformClick(); plus.PerformClick(); Application.DoEvents();
                Console.WriteLine($"added OK {Get<SlotEditor>(m, "_slots").Slots.Count == rules.Hours.Slots.Count + 2 && save.Enabled}"); Shot(m, N("8f")); Check(m, "after opening again");
                Get<SiteInput>(m, "_site").Box.Text = "https://docs.google.com/x https://book.qidian.com/info/1"; All<NavItem>(m).ElementAt(3).Checked = true; Shot(m, N("7g"));
                All<NavItem>(m).ElementAt(1).Checked = true; All<Card>(m).ElementAt(3).Checked = true; Get<DateTimePicker>(m, "_b").Value = DateTime.Today.AddDays(12); Shot(m, N("7f"));
            });
        }
        return 0;
    }
}
