using GameLock.Core;
using GameLock.Wizard;
using static GameLock.Core.L;

namespace GameLock.App;

class SmallDialog : Form
{
    protected readonly RoundButton Ok = new() { Primary = true, DialogResult = DialogResult.OK }, No = new() { DialogResult = DialogResult.Cancel };
    protected readonly Panel Body = new() { Dock = DockStyle.Fill, Padding = new(20, 14, 20, 4) };
    protected readonly FlowLayoutPanel Bar = new() { Dock = DockStyle.Bottom, Height = 62, FlowDirection = FlowDirection.RightToLeft, Padding = new(14, 8, 14, 0) };

    protected SmallDialog(string title, int width, int height)
    {
        Text = title; Look.Apply(this); ClientSize = new(width, height);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
        Ok.Text = T("确定"); No.Text = T("取消");
        Bar.Controls.AddRange([No, Ok]); Controls.Add(Body); Controls.Add(Bar); AcceptButton = Ok; CancelButton = No;
    }
}

/// <summary>Ten multiple-choice questions, one at a time, then a look back at the answers. No answer refuses the request.</summary>
sealed class QuestionDialog : SmallDialog
{
    readonly int[] _answers = [.. Enumerable.Repeat(-1, Questions.All.Length)];
    readonly Label _text = new() { Dock = DockStyle.Top, Height = 70, Font = Look.Text(13, true) };
    readonly FlowLayoutPanel _options = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
    readonly RoundButton _back = new();
    int _at;

    public int[] Answers => _answers;

    public QuestionDialog() : base(T("卸载前，请先想一想"), 600, 380)
    {
        Body.Controls.Add(_options); Body.Controls.Add(_text);
        _back.Text = T("上一步"); Bar.Controls.Add(_back); _back.Click += (_, _) => Show(_at - 1);
        Ok.DialogResult = DialogResult.None;
        Ok.Click += (_, _) => { if (_at < _answers.Length) Show(_at + 1); else DialogResult = DialogResult.OK; };
        Show(0);
    }

    void Show(int at)
    {
        _at = at; _options.Controls.Clear(); _back.Enabled = at > 0;
        if (at == _answers.Length)
        {
            int n = Questions.Impulsive(_answers);
            _text.Text = T("你答完了");
            _options.Controls.Add(new Label { AutoSize = true, MaximumSize = new(510, 0), Text = (n > 0 ? T("你的回答里，有 {0} 项更像是一时想玩，而不是真的不需要它了。", n) : T("你看起来已经想清楚了。")) + "\n\n" + T("继续的话，下一步输入动态密码，6 小时后自动卸载，期间可以暂停或撤回。") });
            Ok.Primary = false; No.Primary = true; Ok.Text = T("继续申请"); No.Text = T("先不卸载了"); Ok.Enabled = true; AcceptButton = No; ActiveControl = No;
            return;
        }
        var q = Questions.All[at];
        _text.Text = $"{at + 1}/{_answers.Length}  {T(q.Text)}";
        Ok.Primary = true; No.Primary = false; Ok.Text = T("下一题"); No.Text = T("取消"); AcceptButton = Ok; Ok.Enabled = _answers[at] >= 0;
        for (int i = 0; i < q.Options.Length; i++)
        {
            int pick = i;
            var r = new Card { Text = T(q.Options[i]), Width = LogicalToDeviceUnits(550), Height = LogicalToDeviceUnits(46), Checked = _answers[at] == i };
            r.CheckedChanged += (_, _) => { if (r.Checked) { _answers[at] = pick; Ok.Enabled = true; } };
            _options.Controls.Add(r);
        }
        ActiveControl = Ok.Enabled ? Ok : null; // so Enter never lands on Cancel
    }
}

/// <summary>The two kinds of limit: minutes a day at any time, or only set hours. Both dialogs use it.</summary>
sealed class LimitTime
{
    readonly NumericUpDown _minutes = new() { Minimum = 1, Maximum = DailyLimit.Most, Increment = 5, Value = 60, Width = 90, Margin = new(0, 0, 8, 0) };
    readonly RadioButton _any = new() { AutoSize = true, Margin = new(3, 4, 6, 0), Text = T("每天最多") }, _fixed = new() { AutoSize = true, Margin = new(3, 6, 0, 6), Text = T("只在固定时段能用") };
    public readonly SlotEditor Editor;
    public Control[] Rows { get; }
    public int Minutes => _any.Checked ? (int)_minutes.Value : 0;
    public List<Slot>? Slots => _any.Checked ? null : Editor.Slots;
    public event Action? Changed;

    public LimitTime(DailyLimit? now)
    {
        Editor = new(now?.Slots ?? [new([0, 1, 2, 3, 4, 5, 6], TimeSpan.FromHours(20), TimeSpan.FromHours(21))]);
        if (now is { Slots: null }) _minutes.Value = now.Minutes;
        var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(0) }; line.Controls.AddRange([_any, _minutes, new Label { Text = T("分钟，什么时候用都行"), AutoSize = true, Margin = new(0, 3, 8, 4) }]);
        Rows = [line, _fixed];
        // They sit in different panels, so they are switched by hand.
        _any.CheckedChanged += (_, _) => { _fixed.Checked = !_any.Checked; Mode(); }; _fixed.CheckedChanged += (_, _) => { _any.Checked = !_fixed.Checked; };
        _fixed.Checked = now?.Slots is not null; _any.Checked = !_fixed.Checked; Mode();
    }

    void Mode() { Editor.Visible = !_any.Checked; _minutes.Enabled = _any.Checked; Changed?.Invoke(); }
    public bool Fine(IWin32Window owner)
    {
        if (Slots is not { } s || Slot.Problem(s) is not { } wrong) return true;
        MessageBox.Show(owner, wrong, "Game Lock"); return false;
    }
}

/// <summary>A folder: a name, the games and programs in it, and the time they share.</summary>
sealed class FolderDialog : SmallDialog
{
    readonly TextBox _name = new() { Width = 300, MaxLength = 40, Margin = new(0) }, _find = new() { Width = 220, PlaceholderText = T("搜索"), Margin = new(0) }, _site = new() { Width = 340, PlaceholderText = T("粘贴网址"), Margin = new(0, 5, 0, 0) };
    readonly Label _siteNote = new() { AutoSize = true, MaximumSize = new(550, 0), ForeColor = Look.Muted, Margin = new(0, 0, 0, 6), Text = T("里面的网站平时封着，在主窗口点“开始用”才打开并计时。") };
    readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
    readonly Label _count = new() { AutoSize = true, ForeColor = Look.Muted, Margin = new(12, 6, 0, 0) };
    readonly List<LimitItem> _all; readonly HashSet<string> _in; readonly LimitTime _time; readonly LimitView? _now;
    bool _filling;

    public Request? Result { get; private set; }
    public string Subject { get; private set; } = "";

    sealed record Row(LimitItem Item) { public override string ToString() => Item.Title is { Length: > 0 } t ? t : Item.Product is { Length: > 0 } p ? p : Item.Target; }

    public FolderDialog(IReadOnlyList<LimitItem> found, LimitView? now = null) : base(now is null ? T("新建夹子") : T("修改夹子"), 630, 640)
    {
        _now = now; var had = now?.Limit.Items ?? []; _in = [.. had.Select(i => i.Key)];
        _all = [.. had.Concat(found).DistinctBy(i => i.Key)]; _time = new(now?.Limit);
        static FlowLayoutPanel Line(params Control[] c) { var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(0, 0, 0, 8) }; f.Controls.AddRange(c); return f; }
        static Label Word(string t) => new() { Text = t, AutoSize = true, Margin = new(0, 3, 8, 4) };
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        if (now is null) top.Controls.Add(Line(Word(T("夹子名字")), _name)); else top.Controls.Add(new Label { Text = now.Limit.Name, AutoSize = true, Font = Look.Text(12, true), Margin = new(0, 0, 0, 8) });
        var other = new RoundButton { Text = T("其他程序…"), Small = true, Margin = new(8, 0, 0, 0) }; other.Click += (_, _) => Pick();
        top.Controls.Add(Line(_find, other, _count));
        var add = new RoundButton { Text = T("加网站"), Small = true, Margin = new(8, 0, 0, 0) }; add.Click += (_, _) => AddSites(); top.Controls.Add(Line(_site, add));
        // Enter in the address box adds the website instead of closing the window.
        _site.Enter += (_, _) => AcceptButton = add; _site.Leave += (_, _) => AcceptButton = Ok;
        var time = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new(0, 8, 0, 0) };
        time.Controls.Add(Word(T("里面的东西加起来：")));
        time.Controls.AddRange(_time.Rows); time.Controls.Add(_siteNote);
        if (now is not null)
        {
            time.Controls.Add(new Label { Text = T("放进东西、改得更严立即生效；拿出东西、放宽或不再限时要等 6 小时。"), AutoSize = true, MaximumSize = new(550, 0), ForeColor = Look.Muted, Margin = new(0, 0, 0, 8) });
            var free = new RoundButton { Text = T("不再限时") }; free.Click += (_, _) => { Subject = now.Limit.Name; Result = new("setLimit", Key: now.Limit.Key); DialogResult = DialogResult.OK; }; Bar.Controls.Add(free);
        }
        var hours = new Panel { Dock = DockStyle.Bottom, Height = 160 }; hours.Controls.Add(_time.Editor);
        _time.Changed += () => { hours.Visible = _time.Slots is not null; Count(); }; hours.Visible = _time.Slots is not null;
        Body.Controls.Add(_list); Body.Controls.Add(top); Body.Controls.Add(time); Body.Controls.Add(hours);
        _find.TextChanged += (_, _) => Fill();
        _list.ItemCheck += (_, e) => { if (_filling) return; var k = ((Row)_list.Items[e.Index]).Item.Key; if (e.NewValue == CheckState.Checked) _in.Add(k); else _in.Remove(k); Count(); };
        Fill(); Count(); Ok.DialogResult = DialogResult.None; Ok.Click += (_, _) => Accept();
    }

    void Count() { _count.Text = T("已选 {0} 个", _in.Count); _siteNote.Visible = _time.Slots is null && _all.Any(i => i.Kind == LimitKind.Site && _in.Contains(i.Key)); }

    /// <returns>False when something typed is no address.</returns>
    bool AddSites()
    {
        var typed = SiteInput.Split(_site.Text); var sites = typed.Select(Sites.Normalize).OfType<string>().Select(Sites.Whole).Distinct().ToList();
        if (typed.Any(t => Sites.Normalize(t) is null)) { MessageBox.Show(this, T("网址不正确，请输入类似 example.com 的网址。"), "Game Lock"); return false; }
        foreach (var item in sites.Select(d => new LimitItem(LimitKind.Site, d, "", d))) { if (_all.All(a => a.Key != item.Key)) _all.Insert(0, item); _in.Add(item.Key); }
        if (sites.Count > 0) { _site.Text = _find.Text = ""; Fill(); Count(); }
        return true;
    }

    void Fill()
    {
        _filling = true; _list.BeginUpdate(); _list.Items.Clear();
        foreach (var s in _all.Select(i => new Row(i)).Where(s => s.ToString().Contains(_find.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))) _list.Items.Add(s, _in.Contains(s.Item.Key));
        _list.EndUpdate(); _filling = false;
    }

    void Pick()
    {
        using var f = new OpenFileDialog { Title = T("选择要限时的程序"), Filter = T("程序 (*.exe)|*.exe"), DereferenceLinks = true };
        if (f.ShowDialog(this) != DialogResult.OK) return;
        var i = ExeInfoReader.Read(f.FileName); var item = new LimitItem(LimitKind.Program, Path.GetFileName(f.FileName), i.ProductName, i.ProductName);
        if (_all.All(a => a.Key != item.Key)) _all.Insert(0, item);
        _in.Add(item.Key); _find.Text = ""; Fill(); Count();
    }

    void Accept()
    {
        if (!AddSites()) return; // an address typed but not added yet
        var chosen = _all.Where(i => _in.Contains(i.Key)).ToList();
        if (_now is null && _name.Text.Trim() == "") { MessageBox.Show(this, T("请给夹子起个名字，最多 40 个字"), "Game Lock"); _name.Focus(); return; }
        if (chosen.Count == 0) { MessageBox.Show(this, T("请至少选一个软件或网站"), "Game Lock"); return; }
        if (!_time.Fine(this)) return;
        Subject = _now?.Limit.Name ?? _name.Text.Trim();
        Result = _now is null ? new("setLimit", Folder: Subject, Minutes: _time.Minutes, Slots: _time.Slots, Items: chosen) : new("setLimit", Key: _now.Limit.Key, Minutes: _time.Minutes, Slots: _time.Slots, Items: chosen);
        DialogResult = DialogResult.OK;
    }
}

/// <summary>Chooses one game, program or website and its minutes a day, at any time or its periods, or changes one that is limited already.</summary>
sealed class LimitDialog : SmallDialog
{
    readonly ComboBox _what = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420, Margin = new(0, 0, 0, 10) };
    readonly TextBox _site = new() { Width = 420, Margin = new(0, 0, 0, 10), Visible = false, PlaceholderText = T("粘贴网址") };
    readonly Label _program = new() { AutoSize = true, MaximumSize = new(420, 0), ForeColor = Look.Muted, Margin = new(0, 0, 0, 10), Visible = false };
    readonly LimitTime _time;
    readonly IReadOnlyList<FoundGame> _games;
    readonly LimitView? _now;
    string? _path;

    public Request? Result { get; private set; }
    /// <summary>What is limited, in words for the last question.</summary>
    public string Subject { get; private set; } = "";
    int Minutes => _time.Minutes;
    List<Slot>? Slots => _time.Slots;
    public static string Words(int minutes, List<Slot>? slots) => slots is null ? T("每天最多 {0} 分钟，什么时候用都行", minutes) : T("只在 {0} 能用", new Hours(DateTime.MinValue, slots).Describe());

    public LimitDialog(IReadOnlyList<FoundGame> games, LimitView? now = null) : base(now is null ? T("给一个游戏或网站限时") : T("修改限时"), 600, 440)
    {
        (_games, _now) = (games, now);
        _time = new(now?.Limit);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false }; var rows = top;
        static Label Word(string t) => new() { Text = t, AutoSize = true, Margin = new(0, 3, 8, 4) };
        if (now is null)
        {
            _what.Items.AddRange([.. games.Select(g => g.Name), T("网站…"), T("其他程序…")]); _what.SelectedIndex = 0;
            _what.SelectedIndexChanged += (_, _) => Chosen(); rows.Controls.AddRange([Word(T("限制哪一个？")), _what, _site, _program]); Chosen();
        }
        else
        {
            rows.Controls.Add(new Label { Text = now.Limit.Name, AutoSize = true, Font = Look.Text(12, true), Margin = new(0, 0, 0, 12) });
            var free = new RoundButton { Text = T("不再限时") }; free.Click += (_, _) => { Subject = now.Limit.Name; Result = new("setLimit", Key: now.Limit.Key); DialogResult = DialogResult.OK; }; Bar.Controls.Add(free);
        }
        rows.Controls.AddRange(_time.Rows);
        if (now is not null) rows.Controls.Add(new Label { Text = T("更严的改动立即生效；放宽、换方式或不再限时要等 6 小时。"), AutoSize = true, ForeColor = Look.Muted, Margin = new(0, 0, 0, 8) });
        Body.Controls.Add(_time.Editor); Body.Controls.Add(top); Ok.DialogResult = DialogResult.None; Ok.Click += (_, _) => Accept();
    }

    bool IsSite => _what.SelectedIndex == _games.Count;
    bool IsProgram => _what.SelectedIndex == _games.Count + 1;

    void Chosen()
    {
        _site.Visible = IsSite; _program.Visible = IsProgram; _path = null;
        if (IsSite && IsHandleCreated) _site.Focus();
        if (IsProgram) Pick();
    }

    void Pick()
    {
        using var f = new OpenFileDialog { Title = T("选择要限时的程序"), Filter = T("程序 (*.exe)|*.exe"), DereferenceLinks = true };
        if (IsHandleCreated && f.ShowDialog(this) == DialogResult.OK) _path = f.FileName;
        _program.Text = _path ?? T("还没有选择程序");
    }

    void Accept()
    {
        if (!_time.Fine(this)) return;
        if (_now is not null) (Subject, Result) = (_now.Limit.Name, new("setLimit", Key: _now.Limit.Key, Minutes: Minutes, Slots: Slots));
        else if (IsSite)
        {
            if (Sites.Normalize(_site.Text) is not { } d) { MessageBox.Show(this, T("网址不正确，请输入类似 example.com 的网址。"), "Game Lock"); return; }
            d = Sites.Whole(d); (Subject, Result) = (d, new("setLimit", Site: d, Minutes: Minutes, Slots: Slots));
        }
        else if (IsProgram)
        {
            if (_path is null) { Pick(); return; }
            (Subject, Result) = (Path.GetFileName(_path), new("setLimit", Path: _path, Minutes: Minutes, Slots: Slots));
        }
        else { var g = _games[_what.SelectedIndex]; (Subject, Result) = (g.Name, new("setLimit", Game: g.Folder, Minutes: Minutes, Slots: Slots)); }
        DialogResult = DialogResult.OK;
    }
}
