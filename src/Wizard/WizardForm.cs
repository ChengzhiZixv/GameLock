using GameLock.Core;
using static GameLock.Core.L;
using static GameLock.Wizard.Parts;

namespace GameLock.Wizard;

/// <summary>What the installer tells the window while it works. Called from another thread.</summary>
public interface IProgress { void Step(string text); void Check(string name, bool? pass, string detail); }

/// <summary>The whole installer: language, rules, then progress and the check. Nothing changes before Install is pressed.</summary>
public sealed class WizardForm : Form
{
    readonly IReadOnlyList<FoundGame> _games;
    readonly DateTime _today;
    readonly bool _update;
    readonly Func<UserRules?, IProgress, bool> _install;
    readonly Panel _body = new() { Dock = DockStyle.Fill, Padding = new(36, 4, 36, 4) };
    readonly Label _title = new() { Dock = DockStyle.Top, Height = 72, Padding = new(33, 26, 0, 0), Font = Look.Text(16, true) };
    readonly RoundButton _back = new(), _next = new() { Primary = true }, _cancel = new();
    readonly SidePanel _side = new();
    (string Step, string Title, Control Page)[] _pages = [];
    int _page;
    bool _working, _done;

    DateTimePicker _start = null!, _end = null!;
    Label _span = null!;
    CheckedListBox _gameList = null!;
    CheckBox _forbid = null!, _agree = null!;
    SiteInput _sites = null!;
    TableLayoutPanel _summary = null!, _log = null!;
    SlotEditor _slots = null!;
    ProgressBar _bar = null!;
    Label _status = null!;

    public UserRules? Rules { get; private set; }
    public bool Installed { get; private set; }

    public WizardForm(IReadOnlyList<FoundGame> games, DateTime today, bool update, Func<UserRules?, IProgress, bool> install)
    {
        (_games, _today, _update, _install) = (games, today, update, install);
        Look.Apply(this); ClientSize = new(880, 640); MinimumSize = new(800, 560); StartPosition = FormStartPosition.CenterScreen;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 66, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 10, 32, 0) };
        bar.Controls.AddRange([_next, _back, _cancel]);
        var right = new Panel { Dock = DockStyle.Fill }; right.Controls.Add(_body); right.Controls.Add(_title); right.Controls.Add(bar);
        Controls.Add(right); Controls.Add(_side);
        _back.Click += (_, _) => Show(_page - 1);
        _next.Click += (_, _) => Next();
        _cancel.Click += (_, _) => Close();
        FormClosing += (_, e) => e.Cancel = _working; // never half an installation
        Build();
    }

    // Built again whenever the language changes. That is only possible on the first page, before any choice was made.
    void Build()
    {
        Text = T("Game Lock 安装"); _back.Text = T("上一步"); _cancel.Text = T("取消");
        foreach (var p in _pages) p.Page.Dispose();
        var progress = (T("安装"), T("正在安装"), Progress());
        _pages = _update
            ? [(T("语言"), T("选择语言"), LanguagePage()), (T("更新"), T("更新 Game Lock"), Text1(T("这台电脑上已经有 Game Lock。\n\n接下来会原样更新程序，你的规则、锁和倒计时都不变。\n\n如果有游戏开着，请先存档并退出。"))), progress]
            :
            [
                (T("语言"), T("选择语言"), LanguagePage()),
                (T("可以玩的时段"), T("下载了这个程序以后，你将限制自己的游戏时长"), Hours()),
                (T("游戏和网站"), T("哪些 Steam 游戏随时能玩？"), Games()),
                (T("核对"), T("请核对"), Check()),
                progress,
            ];
        Show(0);
    }

    static Control Text1(string t) => Stack(new Label { Text = t, AutoSize = true, MaximumSize = new(570, 0), Margin = new(0) });

    Control LanguagePage()
    {
        // In both languages, because the reader has not chosen yet.
        var rows = new List<Control> { Note("请选择界面语言。\nChoose a language.") };
        foreach (var (code, name) in L.All)
        {
            var c = new Card { Text = name, Checked = code == L.Code, Width = 570, Height = 64, Font = Look.Text(12) };
            // Later, because this card is thrown away when the pages are built again.
            c.Click += (_, _) => { if (code != L.Code) { L.Save(code); BeginInvoke(Build); } };
            rows.Add(c);
        }
        return Stack([.. rows]);
    }

    Control Hours()
    {
        _slots = new([new([0, 1, 2, 3, 4, 5, 6], TimeSpan.FromHours(20), TimeSpan.FromHours(22))]);
        DateTimePicker Date(bool optional) => new() { Width = optional ? 160 : 140, Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", MinDate = _today.Date, MaxDate = _today.Date.AddYears(50), Value = _today.Date, ShowCheckBox = optional, Checked = !optional };
        Label Word(string t) => new() { Text = t, AutoSize = true, Margin = new(0, 4, 8, 0) };
        (_start, _end) = (Date(false), Date(true)); _start.Margin = _end.Margin = new(0, 0, 24, 0);
        _span = new() { AutoSize = true, ForeColor = Look.Muted, Margin = new(0, 4, 0, 4) };
        void Tell(object? s, EventArgs e) => _span.Text = Period([]).Span();
        _start.ValueChanged += Tell; _end.ValueChanged += Tell; Tell(null, EventArgs.Empty);
        var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(0, 8, 0, 0) };
        line.Controls.AddRange([Word(T("开始日期")), _start, Word(T("结束日期（可不填）")), _end]);
        var warn = new RoundBox(new Label { Text = T("注意：装上以后不能马上卸载。要先答 10 道选择题，再等 6 小时。放宽时段也要等 6 小时。安装前请先存档，退出游戏。"), ForeColor = Look.Amber }, Look.AmberSoft, Look.AmberSoft, 12) { Height = 66, Dock = DockStyle.Top, Margin = new(0, 0, 0, 14) };
        var head = new Label { Text = T("什么时候可以玩？"), AutoSize = true, Font = Look.Text(11, true), Margin = new(0, 0, 0, 4) };
        return Filled(_slots, warn, head, Note(T("每一条是一个可以玩的时段，直接在框里改。没写进来的时间都锁定。")), _slots, line, _span);
    }

    Hours Period(List<Slot> slots) => new(DateTime.MinValue, slots, Plain(_start.Value), _end.Checked ? Plain(_end.Value).AddDays(1) : null);
    static DateTime Plain(DateTime t) => DateTime.SpecifyKind(t.Date, DateTimeKind.Unspecified);

    Control Games()
    {
        _gameList = new TallList { CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.None };
        foreach (var g in _games) _gameList.Items.Add(g.Name);
        _forbid = new() { Text = T("禁止下载和安装新的 Steam 游戏") }; _sites = new();
        var box = new RoundBox(_gameList);
        return Filled(box, Note(_games.Count > 0 ? T("勾选的游戏不受限制，没勾选的只能在开放时段玩。以后新装的游戏也会被锁。") : T("没有检测到 Steam 游戏。以后安装的 Steam 游戏都会被锁。")), box,
            new RoundBox(_forbid, Look.Soft, Look.Edge, 12) { Height = 48, Dock = DockStyle.Top },
            new Label { Text = T("全天封掉的网站（可不填）"), AutoSize = true, Margin = new(0, 8, 0, 0) }, _sites);
    }

    Control Check()
    {
        _summary = Table(); _agree = new() { Text = T("我已看清楚：放宽时段或卸载，都要申请后等 6 小时"), AutoSize = true, Margin = new(3, 8, 0, 4) };
        _agree.CheckedChanged += (_, _) => _next.Enabled = _agree.Checked;
        var box = new RoundBox(_summary);
        return Filled(box, box, _agree);
    }

    Control Progress()
    {
        _bar = new() { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25, Dock = DockStyle.Top, Height = 6, Margin = new(0, 4, 0, 10) };
        _status = new() { AutoSize = true, MaximumSize = new(570, 0), Margin = new(0, 0, 0, 8) }; _log = Table();
        var box = new RoundBox(_log);
        return Filled(box, _status, _bar, box);
    }

    void Show(int page)
    {
        _page = page; _title.Text = _pages[page].Title; _side.Set([.. _pages.Select(p => p.Step)], page);
        _body.Controls.Clear(); var c = _pages[page].Page; c.Dock = DockStyle.Fill; _body.Controls.Add(c);
        bool install = page == _pages.Length - 2, rules = install && !_update;
        _back.Visible = page > 0 && page < _pages.Length - 1; _cancel.Visible = page < _pages.Length - 1;
        _next.Text = !install ? T("下一步") : _update ? T("更新") : T("安装");
        if (rules) _agree.Checked = false;
        _next.Enabled = !rules;
        ActiveControl = rules ? _agree : _next; // so Enter never lands on Cancel
    }

    void Next()
    {
        if (_done) { Close(); return; }
        if (!_update && _page is (1 or 2))
        {
            if (_page == 2 && _sites.Wrong is { } bad) { Warn(T("网址不正确：{0}", bad.Trim())); return; }
            var rules = Collect();
            if (rules.Problem() is { } p) { Warn(p); return; }
            Rules = rules;
            if (_page == 2) Summary();
        }
        bool start = _page == _pages.Length - 2;
        Show(_page + 1);
        if (start) Install();
    }

    void Install()
    {
        _working = true; _next.Enabled = false; _next.Text = T("完成"); var sink = new Sink(this);
        var t = new Thread(() =>
        {
            string? error = null; bool ok = false;
            try { ok = _install(Rules, sink); } catch (Exception e) { error = e.Message; }
            BeginInvoke(() => Finish(ok, error));
        }) { IsBackground = false };
        t.SetApartmentState(ApartmentState.STA); t.Start(); // shortcuts are made with a component that needs this
    }

    void Finish(bool ok, string? error)
    {
        _working = false; _done = true; Installed = ok; _bar.Visible = false;
        _title.Text = ok ? T("安装成功") : error is null ? T("装好了，但有项目没通过") : T("安装失败"); _title.ForeColor = ok ? Look.Green : Look.Red;
        _status.Text = error ?? (ok ? T("Game Lock 已经开始工作。检查报告在桌面上。") : T("请看下面标红的项目。检查报告在桌面上。"));
        _next.Enabled = true; ActiveControl = _next; Activate();
    }

    sealed class Sink(WizardForm f) : IProgress
    {
        public void Step(string text) => f.Invoke(() => f._status.Text = text);
        public void Check(string name, bool? pass, string detail) => f.Invoke(() => Row(f._log, (pass is null ? "–  " : pass.Value ? "✓  " : "✕  ") + name, detail, pass is null ? Look.Muted : pass.Value ? Look.Green : Look.Red, 250));
    }

    void Warn(string t) => MessageBox.Show(this, t, "Game Lock", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    UserRules Collect() =>
        new(Period(_slots.Slots),
            [.. _gameList.CheckedIndices.Cast<int>().Select(i => _games[i].Folder)], _forbid.Checked,
            _sites.Sites);

    void Summary()
    {
        var r = Rules!; _summary.Controls.Clear(); _summary.RowStyles.Clear();
        void Add(string head, string text) => Row(_summary, head, text, Look.Muted, 150);
        Add(T("可以玩的时段"), r.Hours.Describe()); Add(T("有效期"), r.Hours.Span());
        Add(T("随时能玩"), Names(_games.Where(g => r.AllowedGames.Contains(g.Folder)).Select(g => g.Name)));
        Add(T("只在时段内能玩"), T("{0}，以及以后新装的 Steam 游戏", Names(_games.Where(g => !r.AllowedGames.Contains(g.Folder)).Select(g => g.Name))));
        Add(T("下载新游戏"), r.ForbidInstalls ? T("禁止") : T("允许")); Add(T("全天封掉的网站"), Names(r.Sites));
        Add(T("以后想放宽时段"), T("申请后等 6 小时生效。收紧立即生效。"));
        Add(T("实在想玩"), T("每个月有 3 天可以破例，用完就要等下个月。"));
        Add(T("想卸载"), T("先答 10 道选择题，输入动态密码，再等 6 小时自动卸载。期间可以暂停或撤回，照常锁定。"));
        Add(T("不能单独放宽"), T("随时能玩的游戏、封掉的网站和禁止下载，除非卸载。"));
    }
}

/// <summary>The dark strip on the left: the name and where we are.</summary>
sealed class SidePanel : BrandPanel
{
    string[] _steps = []; int _at;
    public void Set(string[] steps, int at) { (_steps, _at) = (steps, at); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics; int S(int n) => LogicalToDeviceUnits(n);
        using var text = Look.Text(10); using var bold = Look.Text(10, true); using var small = Look.Text(8, true);
        for (int i = 0; i < _steps.Length; i++)
        {
            int y = S(100 + i * 42), d = S(24); bool now = i == _at, past = i < _at; var c = now ? Color.White : past ? Color.FromArgb(190, 200, 224) : Color.FromArgb(128, 140, 170);
            using var fill = new SolidBrush(now ? Look.Accent : Color.FromArgb(46, 57, 88)); g.FillEllipse(fill, S(24), y, d, d);
            TextRenderer.DrawText(g, past ? "✓" : $"{i + 1}", small, new Rectangle(S(24), y, d, d), c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, _steps[i], now ? bold : text, new Rectangle(S(58), y, Width - S(62), d), c, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }
}

/// <summary>The standard list cuts off the tails of letters such as y and g.</summary>
sealed class TallList : CheckedListBox { public override int ItemHeight { get => Font.Height + 6; set { } } }
