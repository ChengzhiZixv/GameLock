using GameLock.Core;
using GameLock.Wizard;
using static GameLock.Core.L;
using static GameLock.Wizard.Parts;

namespace GameLock.App;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool uninstall = args.Contains("--uninstall"), tray = args.Contains("--tray");
        using var single = new Mutex(true, @"Local\GameLock.App", out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\GameLock.App.Show");
        using var ask = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\GameLock.App.Uninstall");
        if (!first) { (uninstall ? ask : show).Set(); return; }
        Application.Run(new MainForm(tray && !uninstall, uninstall, show, ask));
    }
}

/// <summary>Displays what the service reports and forwards requests. Closing it changes nothing about enforcement.</summary>
sealed class MainForm : Form
{
    readonly Label _title = new() { Dock = DockStyle.Top, Height = 72, Padding = new(33, 26, 0, 0), Font = Look.Text(16, true) };
    readonly Panel _body = new() { Dock = DockStyle.Fill, Padding = new(36, 4, 36, 24) };
    readonly NotifyIcon _tray = new() { Icon = Look.Shield, Text = "Game Lock", Visible = true };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    readonly EventWaitHandle _show, _ask;
    readonly (NavItem Nav, string Title, Control Page)[] _pages;
    bool _hidden, _askUninstall, _busy, _quitting, _tidied;
    int _page = -1;
    Status? _last;
    string _state = "", _listed = "";
    Color _stateColor = Look.Ink;
    long? _lastBlock;
    DateTime? _warned10, _warned1;

    // Now
    readonly Label _next = Words(), _removal = Words(Look.Amber);
    readonly TableLayoutPanel _rules = Table();
    RoundButton _grace = null!;
    // Add a lock
    Card[] _spans = [];
    readonly DateTimePicker _a = Date(), _b = Date();
    readonly Label _will = Words(Look.Muted);
    RoundButton _lock = null!;
    // Hours
    readonly Panel _slotPlace = new() { Dock = DockStyle.Fill, Margin = new(0) };
    readonly Label _hoursNote = Words(Look.Muted);
    SlotEditor? _slots;
    readonly Label _unsaved = new() { AutoSize = true, ForeColor = Look.Amber, Margin = new(6, 14, 0, 0) };
    RoundButton _save = null!, _keep = null!;
    // Games and websites
    readonly TableLayoutPanel _limits = Table();
    SiteInput _site = null!;
    readonly TableLayoutPanel _daily = new() { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Top };
    readonly Dictionary<string, (Label Used, RoundButton? Switch)> _dailyRows = [];
    readonly Dictionary<string, int> _dailyWarned = [];
    string _dailyListed = "-";
    // Uninstall
    readonly Label _leaving = Words();
    RoundButton _start = null!, _pause = null!, _resume = null!, _stay = null!;

    public MainForm(bool startHidden, bool askUninstall, EventWaitHandle show, EventWaitHandle ask)
    {
        (_hidden, _askUninstall, _show, _ask) = (startHidden, askUninstall, show, ask);
        Text = "Game Lock"; Look.Apply(this); ClientSize = new(880, 640); MinimumSize = new(896, 640); StartPosition = FormStartPosition.CenterScreen;
        _pages =
        [
            (new() { Text = T("现在") }, "", NowPage()),
            (new() { Text = T("加锁") }, T("要锁多久？"), LockPage()),
            (new() { Text = T("可以玩的时段") }, T("什么时候可以玩？"), HoursPage()),
            (new() { Text = T("游戏和网站") }, T("游戏和网站"), LimitsPage()),
            (new() { Text = T("卸载") }, T("卸载 Game Lock"), UninstallPage()),
        ];
        var side = new BrandPanel(); var nav = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Location = new(12, 92), Size = new(212, 260), BackColor = Look.Side };
        for (int i = 0; i < _pages.Length; i++) { int at = i; _pages[i].Nav.CheckedChanged += (_, _) => { if (_pages[at].Nav.Checked) Open(at); }; nav.Controls.Add(_pages[i].Nav); }
        side.Controls.Add(nav);
        var right = new Panel { Dock = DockStyle.Fill }; right.Controls.Add(_body); right.Controls.Add(_title);
        Controls.Add(right); Controls.Add(side);

        var menu = new ContextMenuStrip();
        menu.Items.Add(T("打开"), null, (_, _) => Reveal());
        menu.Items.Add(T("退出窗口（锁定仍然有效）"), null, (_, _) => { _quitting = true; Close(); });
        _tray.ContextMenuStrip = menu; _tray.DoubleClick += (_, _) => Reveal();
        _state = T("正在连接…"); _pages[0].Nav.Checked = true;
        _timer.Tick += async (_, _) => await RefreshState(); _timer.Start();
        FormClosing += (_, e) => { if (!_quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } else _tray.Visible = false; };
        _ = RefreshState();
    }

    static Label Words(Color? c = null) => new() { AutoSize = true, MaximumSize = new(570, 0), ForeColor = c ?? Look.Ink, Margin = new(0, 0, 0, 12) };
    static DateTimePicker Date() => new() { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = 140, Margin = new(0, 0, 12, 0) };
    static FlowLayoutPanel Line(params Control[] c) { var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(0, 6, 0, 6) }; f.Controls.AddRange(c); return f; }
    static Label Word(string t) => new() { Text = t, AutoSize = true, Margin = new(0, 4, 8, 0) };

    Control NowPage()
    {
        _grace = Button(T("今天破例"), Grace); var box = new RoundBox(_rules);
        return Filled(box, _next, _removal, _grace, new Label { Text = T("现在的规则"), AutoSize = true, ForeColor = Look.Muted, Margin = new(0, 14, 0, 0) }, box);
    }

    Control LockPage()
    {
        _spans = [.. Enumerable.Range(0, 5).Select(_ => new Card { Width = 570, Height = 46 })];
        foreach (var c in _spans) c.CheckedChanged += (_, _) => Preview();
        _a.ValueChanged += (_, _) => Preview(); _b.ValueChanged += (_, _) => Preview();
        _lock = Button(T("加锁"), AddLock); _lock.Primary = true; _lock.Margin = new(0, 6, 0, 0);
        var warn = new RoundBox(new Label { Text = T("锁上以后不能提前解开，这段时间里也不能破例。"), ForeColor = Look.Amber }, Look.AmberSoft, Look.AmberSoft, 12) { Height = 46, Dock = DockStyle.Top, Margin = new(0, 0, 0, 12) };
        return Stack(warn, _spans[0], _spans[1], _spans[2], _spans[3], Line(Word(T("从")), _a, Word(T("到")), _b), _spans[4], _will, _lock);
    }

    Control HoursPage()
    {
        _save = Button(T("保存"), SaveHours); _save.Primary = true; _save.Margin = new(0, 6, 0, 0); _keep = Button(T("撤回，保持现在的时段"), () => Send(new("cancelHours")));
        return Filled(_slotPlace, _hoursNote, _keep, _slotPlace, Line(_save, _unsaved));
    }

    Control LimitsPage()
    {
        var box = new RoundBox(_limits) { Dock = DockStyle.Top, Height = 152 }; _site = new(Button(T("封网站"), AddSite));
        _daily.ColumnStyles.Add(new(SizeType.Percent, 100)); _daily.ColumnStyles.Add(new(SizeType.AutoSize)); _daily.ColumnStyles.Add(new(SizeType.AutoSize));
        var scroll = new Panel { AutoScroll = true }; scroll.Controls.Add(_daily); var daily = new RoundBox(scroll); // scrolls only when there are many
        return Filled(daily, box, new Label { Text = T("再封一个网站"), AutoSize = true, Margin = new(0, 4, 0, 0) }, _site,
            Ends(T("不是 Steam 的游戏，也可以选它的程序一起锁"), Button(T("选择程序"), AddMark)),
            Ends(T("限时：只限一个，或把软件和网站放进夹子，合计时间"), Button("+  " + T("限一个"), () => EditLimit(null)), Button("+  " + T("新建夹子"), () => EditFolder(null))), daily);
    }

    /// <summary>Words on the left, buttons on the right.</summary>
    static TableLayoutPanel Ends(string text, params RoundButton[] buttons)
    {
        var t = new TableLayoutPanel { ColumnCount = 1 + buttons.Length, AutoSize = true, Dock = DockStyle.Top, Margin = new(0, 4, 0, 0) }; t.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (int i = 0; i < buttons.Length; i++) { t.ColumnStyles.Add(new(SizeType.AutoSize)); buttons[i].Margin = new(i == 0 ? 0 : 8, 0, 0, 0); t.Controls.Add(buttons[i], i + 1, 0); }
        t.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new(0) }, 0, 0);
        return t;
    }

    void ShowDaily(IReadOnlyList<LimitView> all)
    {
        // Rows are made anew only when the list changes; the minutes are updated in place.
        var key = string.Join('\n', all.Select(v => v.Limit.Key + (v.Limit.Slots is null) + v.Limit.Items?.Count + (v.Limit.Domains.Count > 0)));
        if (key != _dailyListed)
        {
            _dailyListed = key; _dailyRows.Clear(); _daily.SuspendLayout();
            foreach (var c in _daily.Controls.Cast<Control>().ToList()) c.Dispose();
            _daily.Controls.Clear(); _daily.RowStyles.Clear();
            if (all.Count == 0) _daily.Controls.Add(new Label { Text = T("还没有。它只会更严：原来锁着的时候，照样打不开。"), AutoSize = true, ForeColor = Look.Muted, Margin = new(6, 5, 0, 5) }, 0, 0);
            for (int i = 0; i < all.Count; i++)
            {
                var id = all[i].Limit.Key; bool folder = all[i].Limit.Kind == LimitKind.Folder; _daily.RowStyles.Add(new(SizeType.AutoSize));
                RoundButton Small(string text, Func<Task> click) { var b = Button(text, click); b.Small = true; b.Margin = new(6, 1, 0, 1); return b; }
                var used = new Label { AutoSize = true, ForeColor = Look.Muted, MaximumSize = new(LogicalToDeviceUnits(270), 0), Anchor = AnchorStyles.Right, TextAlign = ContentAlignment.MiddleRight, Margin = new(6, 5, 6, 5) };
                var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(0), Anchor = AnchorStyles.Right };
                var flip = all[i].Limit is { Slots: null, Domains.Count: > 0 } ? Small(T("开始用"), () => Flip(id)) : null;
                if (flip is not null) buttons.Controls.Add(flip);
                buttons.Controls.Add(Small(T("修改"), () => folder ? EditFolder(id) : EditLimit(id)));
                _daily.Controls.Add(new Label { Text = all[i].Limit is { Items: { } items } f ? T("{0}（{1} 个）", f.Name, items.Count) : all[i].Limit.Name, AutoSize = false, AutoEllipsis = true, Height = 24, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new(6, 4, 0, 4) }, 0, i);
                _daily.Controls.Add(used, 1, i); _daily.Controls.Add(buttons, 2, i); _dailyRows[id] = (used, flip);
            }
            _daily.ResumeLayout();
        }
        foreach (var v in all)
        {
            var (used, flip) = _dailyRows[v.Limit.Key];
            var text = v.Limit.Hours is { } h ? (v.LeftSeconds == 0 ? T("现在不能用") : T("现在能用")) + "\n" + h.Describe() : v.LeftSeconds == 0 ? T("今天的 {0} 分钟用完了", v.Limit.Minutes) : T("今天用了 {0} / {1} 分钟", v.UsedSeconds / 60, v.Limit.Minutes);
            if (v.New is { } n) text += "\n" + (n.Removes ? T("{0} 起不限时", Short(v.NewLocal)) : T("{0} 起：{1}", Short(v.NewLocal), LimitDialog.Words(n.Minutes, n.Slots)));
            if (v.New?.Items is { } later && v.Limit.Items is { } present && later.Count != present.Count) text += T("，里面 {0} 个", later.Count);
            used.Text = text; used.ForeColor = v.LeftSeconds == 0 ? Look.Red : v.Running || v.Limit.Slots is not null ? Look.Green : Look.Muted;
            if (flip is not null) { flip.Text = v.SitesOpen ? T("停") : T("开始用"); }
        }
    }
    static string Short(DateTime? t) => t is { } x ? x.ToString("MM-dd HH:mm") : "";

    /// <summary>Starts or stops the time of a limited website.</summary>
    async Task Flip(string key)
    {
        bool on = _last?.Limits?.FirstOrDefault(v => v.Limit.Key == key)?.SitesOpen == true;
        await Send(new(on ? "closeSite" : "openSite", Key: key), quiet: on);
    }

    async Task EditLimit(string? key)
    {
        if (await Current() is not { } s) return;
        var now = key is null ? null : s.Limits?.FirstOrDefault(v => v.Limit.Key == key);
        if (key is not null && now is null) return;
        using var d = new LimitDialog(now is null ? Detector.SteamGames(SteamLocator.Roots(SteamLocator.InstallPath())) : [], now);
        if (d.ShowDialog(this) != DialogResult.OK || d.Result is not { } r) return;
        if (now is null && !Ask(T("{0}：{1}，立即生效。\n时间一到会直接关掉，请提前存档。以后想放宽或取消，要等 6 小时。", d.Subject, LimitDialog.Words(r.Minutes, r.Slots)) + "\n\n" + T("要继续吗？"))) return;
        await Send(r);
    }

    async Task EditFolder(string? key)
    {
        if (await Current() is not { } s) return;
        var now = key is null ? null : s.Limits?.FirstOrDefault(v => v.Limit.Key == key);
        if (key is not null && now is null) return;
        UseWaitCursor = true; List<LimitItem> found;
        try { found = await Task.Run(() => (List<LimitItem>)[.. Detector.SteamGames(SteamLocator.Roots(SteamLocator.InstallPath())).Select(g => new LimitItem(LimitKind.Game, g.Folder, "", g.Name)), .. InstalledPrograms.Find()]); }
        finally { UseWaitCursor = false; }
        using var d = new FolderDialog(found, now);
        if (d.ShowDialog(this) != DialogResult.OK || d.Result is not { } r) return;
        if (now is null && !Ask(T("{0}：{1}，立即生效。\n时间一到会直接关掉，请提前存档。以后想放宽或取消，要等 6 小时。", d.Subject, LimitDialog.Words(r.Minutes, r.Slots)) + "\n\n" + T("要继续吗？"))) return;
        await Send(r);
    }

    Control UninstallPage()
    {
        _start = Button(T("开始答题"), Uninstall); _pause = Button(T("暂停"), () => Send(new("pauseUninstall"))); _resume = Button(T("继续倒计时"), () => Send(new("resumeUninstall"))); _stay = Button(T("撤回申请"), () => Send(new("cancelUninstall")));
        _stay.Primary = true;
        return Stack(_leaving, Line(_stay, _pause, _resume, _start));
    }

    void Open(int page)
    {
        _page = page; _body.Controls.Clear(); var c = _pages[page].Page; c.Dock = DockStyle.Fill; _body.Controls.Add(c);
        foreach (var t in new[] { _rules, _limits }) { t.AutoScroll = false; t.AutoScroll = true; } // forgets the scroll bar from before the page had its size
        if (page == 1) FillSpans();
        if (page == 2) FillSlots();
        Head();
    }
    void Head() { _title.Text = _page == 0 ? _state : _pages[_page].Title; _title.ForeColor = _page == 0 ? _stateColor : Look.Ink; }

    DateTime Today => (_last?.Local ?? DateTime.Now).Date;
    void FillSpans()
    {
        _spans[0].Text = T("锁今天"); _spans[1].Text = T("锁 3 天，到 {0} 为止", Day(Today.AddDays(2))); _spans[2].Text = T("锁 7 天，到 {0} 为止", Day(Today.AddDays(6))); _spans[3].Text = T("自己选日期"); _spans[4].Text = T("永久锁定");
        foreach (var p in new[] { _a, _b }) { p.MinDate = DateTimePicker.MinimumDateTime; p.Value = Today; p.MinDate = Today; }
        _spans[0].Checked = true; Preview();
    }
    (DateTime From, DateTime To) Chosen() => _spans[3].Checked ? (_a.Value.Date, _b.Value.Date.AddDays(1)) : (Today, Today.AddDays(_spans[1].Checked ? 3 : _spans[2].Checked ? 7 : 1));
    void Preview()
    {
        if (_lock is null) return;
        var (from, to) = Chosen(); _a.Enabled = _b.Enabled = _spans[3].Checked; _lock.Enabled = _spans[4].Checked || to > from;
        _will.Text = _spans[4].Checked ? T("将锁定：永久") : to > from ? T("将锁定：{0} 至 {1}", When(from), When(to)) : T("结束日期不能早于开始日期");
    }

    void FillSlots()
    {
        foreach (var c in _slotPlace.Controls.Cast<Control>().ToList()) c.Dispose();
        _slotPlace.Controls.Clear(); _slots = null;
        if (_last is null) return;
        _slots = new(_last.Rules.Hours.Slots); _slotPlace.Controls.Add(_slots);
        _slots.Changed += ShowUnsaved; ShowUnsaved();
    }
    /// <summary>Adding or changing a box does nothing until it is saved, so the page says so.</summary>
    void ShowUnsaved()
    {
        if (_last is null || _slots is null) return;
        bool changed = (_last.Rules.Hours with { Slots = _slots.Slots }).Describe() != _last.Rules.Hours.Describe(), waiting = _last.NewHours is not null;
        _save.Enabled = changed && !waiting; _unsaved.Text = changed && !waiting ? T("有改动，还没有保存") : "";
    }

    protected override void SetVisibleCore(bool value)
    {
        if (_hidden) { _hidden = false; if (!IsHandleCreated) CreateHandle(); value = false; }
        base.SetVisibleCore(value);
    }

    static RoundButton Button(string text, Func<Task> click)
    {
        var b = new RoundButton { Text = text, Margin = new(0, 0, 8, 8) };
        b.Click += async (_, _) => { b.Enabled = false; try { await click(); } finally { b.Enabled = true; } };
        return b;
    }

    void Go(int page) => _pages[page].Nav.Checked = true;
    void Reveal() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    async Task RefreshState()
    {
        if (_show.WaitOne(0)) Reveal();
        if (_ask.WaitOne(0)) _askUninstall = true;
        if (_busy) return;
        _busy = true;
        try
        {
            var s = (await PipeClient.SendAsync(new("status"), 1500))?.Status;
            if (s is null) { _state = T("无法连接 Game Lock 服务"); _stateColor = Look.Amber; _next.Text = T("服务会自动重启，请稍等。锁定不受影响。"); Head(); return; }
            Render(s); Notify(s);
            if (s.Removing) TidyUp();
        }
        finally { _busy = false; }
        if (_askUninstall) { _askUninstall = false; Reveal(); Go(4); }
    }

    void Render(Status s)
    {
        bool first = _last is null; _last = s;
        _state = s.Locked ? T("已锁定") : T("开放中"); _stateColor = s.Locked ? Look.Red : Look.Green; _tray.Text = "Game Lock - " + _state;
        _next.Text = s.Damaged ? T("锁定记录损坏，为安全起见保持锁定。")
            : s.Permanent ? T("已永久锁定，不会再开放。")
            : !s.Synced ? T("还没有取得可信的网络时间，所以保持锁定。请检查网络。")
            : s.NextChangeLocal is null ? s.Locked ? T("之后不会再开放。") : T("目前没有下次锁定时间。")
            : s.Locked ? T("下次开放：{0}", When(s.NextChangeLocal)) : T("将锁定于：{0}", When(s.NextChangeLocal));
        _grace.Text = T("今天破例（本月剩 {0} 天）", s.GraceLeft);

        bool leaving = s.Removal is not null, paused = s.Removal is { DueUtc: null };
        _removal.Text = s.Removing ? T("正在卸载…") : !leaving ? "" : paused ? T("卸载已暂停，还剩 {0}。", Span(s.Removal!.Left)) : T("将在 {0} 自动卸载。\n在那之前照常锁定。", When(s.RemovalLocal));
        _removal.Visible = leaving || s.Removing;
        _leaving.Text = leaving || s.Removing ? _removal.Text : T("先答 10 道选择题，输入动态密码，再等 6 小时自动卸载。期间可以暂停或撤回，照常锁定。");
        // Never read Visible back: it is false for everything on a page that is not open.
        bool canStay = leaving && !s.Removing;
        _start.Visible = !leaving && !s.Removing; _stay.Visible = canStay; _pause.Visible = canStay && !paused; _resume.Visible = canStay && paused;

        bool waiting = s.NewHours is not null;
        _hoursNote.Text = waiting ? T("新时段（{0} 生效）：{1}", When(s.NewHoursLocal), s.NewHours!.New.Describe()) : T("直接在框里改，改完点“保存”。时间变少立即生效，时间变多要等 6 小时。");
        _keep.Visible = waiting; _slotPlace.Enabled = !waiting; ShowUnsaved();
        if (first && _page is 1 or 2) Open(_page);

        var programs = s.Marks.Select(m => m.ProductName == "" ? m.FileName : T("{0}（{1}）", m.FileName, m.ProductName));
        (string, string)[] limits = [(T("随时能玩"), Names(s.Rules.AllowedGames)), (T("下载新游戏"), s.Rules.ForbidInstalls ? T("禁止") : T("允许")), (T("全天封掉的网站"), Names(s.Sites)), (T("非 Steam 的游戏"), Names(programs))];
        (string, string)[] rules =
        [
            (T("可以玩的时段"), s.Rules.Hours.Describe()), (T("有效期"), s.Rules.Hours.Span()),
            .. waiting ? [(T("等待生效"), _hoursNote.Text)] : Array.Empty<(string, string)>(),
            .. s.Locks.Select(l => (T("自己加的锁"), l.Permanent ? T("永久") : T("{0} 至 {1}", When(l.Start), When(l.End)))),
            .. limits,
        ];
        if (string.Join('\n', rules) is var key && key != _listed) { _listed = key; Fill(_rules, rules); Fill(_limits, limits); }
        ShowDaily(s.Limits ?? []);
        Head();
    }

    static void Fill(TableLayoutPanel t, (string Head, string Text)[] rows)
    {
        t.SuspendLayout(); foreach (var c in t.Controls.Cast<Control>().ToList()) c.Dispose();
        t.Controls.Clear(); t.RowStyles.Clear(); foreach (var (head, text) in rows) Row(t, head, text, Look.Muted, 150);
        t.ResumeLayout();
    }

    void Notify(Status s)
    {
        long newest = s.Blocks.Count > 0 ? s.Blocks[^1].Seq : 0;
        if (_lastBlock is { } last && newest > last)
        {
            var fresh = s.Blocks.Where(b => b.Seq > last).ToList();
            Balloon(T("已关闭 {0}", Names(fresh.Select(b => b.Program).Distinct())), fresh.All(b => b.Daily) ? T("超出了你给它单独设的时间") : s.NextChangeLocal is { } n ? T("下次开放：{0}", When(n)) : T("目前没有下次开放时间。"));
        }
        _lastBlock = newest;
        foreach (var v in s.Limits ?? [])
        {
            // Once at five minutes and once at one minute; more than that means a new day or more time.
            int stage = v.LeftSeconds > 300 ? 0 : v.LeftSeconds > 60 ? 1 : 2;
            if (v.Running && v.LeftSeconds > 0 && stage > _dailyWarned.GetValueOrDefault(v.Limit.Key)) Balloon(T("{0}：还剩 {1} 分钟", v.Limit.Name, (v.LeftSeconds + 59) / 60), T("请及时存档。"));
            _dailyWarned[v.Limit.Key] = stage;
        }
        if (s.Locked || s.NextChangeUtc is not { } close || s.Utc is not { } now) return;
        var left = close - now;
        if (left <= TimeSpan.FromMinutes(1) && _warned1 != close) { _warned1 = _warned10 = close; Balloon(T("1 分钟后锁定"), T("请立刻存档并退出游戏。")); }
        else if (left <= TimeSpan.FromMinutes(10) && _warned10 != close) { _warned10 = close; Balloon(T("{0} 分钟后锁定", Math.Ceiling(left.TotalMinutes)), T("请及时存档。")); }
    }

    void Balloon(string title, string text) => _tray.ShowBalloonTip(10000, title, text, ToolTipIcon.Info);

    static string Span(TimeSpan t) => T("{0} 小时 {1} 分钟", (int)t.TotalHours, t.Minutes);
    void Tell(string text, bool warn = false) => MessageBox.Show(this, text, "Game Lock", MessageBoxButtons.OK, warn ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    bool Ask(string text) => MessageBox.Show(this, text, T("请确认"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    bool Confirm(string what) => MessageBox.Show(this, what + "\n\n" + T("加上之后不能撤销，也不能缩短。\n要继续吗？"), T("请确认"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    async Task<bool> Send(Request r, bool quiet = false)
    {
        var a = await PipeClient.SendAsync(r);
        if (!quiet || a?.Ok != true) Tell(a?.Text() ?? T("无法连接 Game Lock 服务，请稍后再试。"), a?.Ok != true);
        await RefreshState();
        return a?.Ok == true;
    }

    async Task<Status?> Current()
    {
        var s = (await PipeClient.SendAsync(new("status")))?.Status;
        if (s is null) Tell(T("无法连接 Game Lock 服务，请稍后再试。"), true);
        return s;
    }

    async Task AddLock()
    {
        if (await Current() is not { } s) return;
        if (s.Local is null) { Tell(T("还没有取得可信的网络时间，现在本来就是锁定状态。请联网后再加锁。")); return; }
        if (_spans[4].Checked)
        {
            var what = s.Rules.AllowedGames.Count > 0 ? T("将永久锁定：从现在起，除 {0} 以外的所有 Steam 游戏和已标记的程序再也不能打开。", Names(s.Rules.AllowedGames)) : T("将永久锁定：从现在起，所有 Steam 游戏和已标记的程序再也不能打开。");
            if (!Confirm(what)) return;
            if (Prompt(T("请输入“{0}”：", T("永久锁定")), T("永久锁定")) is not { } typed) return;
            if (!typed.Trim().Equals(T("永久锁定"), StringComparison.OrdinalIgnoreCase)) { Tell(T("输入不一致，没有加锁。")); return; }
            if (!await Send(new("addLock", Permanent: true))) return;
        }
        else
        {
            var (from, to) = Chosen();
            if (!Confirm(T("将锁定：{0} 至 {1}（包括其中的开放时段，也不能破例）。", When(from), When(to))) || !await Send(new("addLock", Start: from, End: to))) return;
        }
        Go(0);
    }

    async Task AddMark()
    {
        using var f = new OpenFileDialog { Title = T("选择要标记的程序"), Filter = T("程序 (*.exe)|*.exe"), DereferenceLinks = true };
        if (f.ShowDialog(this) != DialogResult.OK) return;
        var i = ExeInfoReader.Read(f.FileName);
        if (Confirm(T("将标记：{0}（产品名：{1}）\n锁定时它不能打开；移动或重装后仍然有效。", Path.GetFileName(f.FileName), i.ProductName == "" ? T("无") : i.ProductName))) await Send(new("addMark", Path: f.FileName));
    }

    async Task AddSite()
    {
        if (_site.Box.Text.Trim().Length == 0) return;
        if (_site.Wrong is not null || _site.Sites is not { Count: > 0 } sites) { Tell(T("网址不正确，请输入类似 example.com 的网址。"), true); return; }
        if (!Confirm(T("将全天封掉：{0}（包括它的所有子网站，开放时段也不能看）。", Names(sites)))) return;
        foreach (var d in sites) if (!await Send(new("addSite", Site: d))) return;
        _site.Box.Clear();
    }

    async Task SaveHours()
    {
        if (_slots is not { } editor || await Current() is not { } s) return;
        var wanted = s.Rules.Hours with { Slots = editor.Slots };
        if ((s.Rules with { Hours = wanted }).Problem() is { } p) { Tell(p, true); return; }
        var note = Loosening.Within(wanted, s.Rules.Hours) ? T("比现在更严，立即生效。以后想改回来，要等 6 小时。") : T("比现在宽，要等 6 小时才生效，期间可以撤回。");
        if (Ask(T("新的开放时段：\n{0}", wanted.Describe()) + "\n\n" + note + "\n" + T("要继续吗？")) && await Send(new("setHours", Slots: wanted.Slots))) Go(0);
    }

    async Task Grace()
    {
        if (await Current() is not { } s) return;
        if (s.GraceLeft == 0) { Tell(s.Synced ? T("这个月的 3 天破例已经用完") : T("尚未取得可信的网络时间，请联网后再试")); return; }
        if (Ask(T("今天破例后，从现在起可以玩到 24:00，然后自动锁定。\n这会用掉 1 天，本月还剩 {0} 天。用完后，这个月不能再申请。\n\n今天真的要用吗？", s.GraceLeft))) await Send(new("grace"));
    }

    async Task Uninstall()
    {
        if (await Current() is not { } s) return;
        if (s.Removal is not null) return;
        using var q = new QuestionDialog();
        if (q.ShowDialog(this) != DialogResult.OK) return;
        if (Prompt(T("请输入 8 位动态密码。可以请 AI 助手帮你取，\n也可以自己运行：") + "\n" + Path.Combine(Install.SkillDir, "GameLock.KeyHelper.exe"), T("请输入动态密码")) is not { } code) return;
        await Send(new("uninstall", Code: code.Trim(), Answers: q.Answers));
    }

    // The code helper lives in the user's own folder, so it is removed with the user's own rights. The service does the rest.
    void TidyUp()
    {
        if (_tidied) return;
        _tidied = true;
        foreach (var n in Install.SkillFiles) try { File.Delete(Path.Combine(Install.SkillDir, n)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try { Directory.Delete(Install.SkillDir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    string? Prompt(string label, string title)
    {
        using var d = new Form { Text = title, Font = Font, BackColor = Look.Back, ForeColor = Look.Ink, AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new(520, 190), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent };
        var box = new TextBox { Left = 20, Top = 105, Width = 480 };
        var ok = new RoundButton { Text = T("确定"), Primary = true, Left = 296, Top = 142, DialogResult = DialogResult.OK };
        var no = new RoundButton { Text = T("取消"), Left = 402, Top = 142, DialogResult = DialogResult.Cancel };
        d.Controls.AddRange([new Label { Text = label, Left = 20, Top = 12, AutoSize = true, MaximumSize = new(480, 90) }, box, ok, no]);
        d.AcceptButton = ok; d.CancelButton = no;
        return d.ShowDialog(this) == DialogResult.OK ? box.Text : null;
    }
}
