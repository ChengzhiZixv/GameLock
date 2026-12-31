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

/// <summary>Chooses one game, program or website and its minutes a day, or changes the minutes of one that is limited already.</summary>
sealed class LimitDialog : SmallDialog
{
    readonly ComboBox _what = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420, Margin = new(0, 0, 0, 10) };
    readonly TextBox _site = new() { Width = 420, Margin = new(0, 0, 0, 10), Visible = false, PlaceholderText = T("粘贴网址") };
    readonly Label _program = new() { AutoSize = true, MaximumSize = new(420, 0), ForeColor = Look.Muted, Margin = new(0, 0, 0, 10), Visible = false };
    readonly NumericUpDown _minutes = new() { Minimum = 1, Maximum = DailyLimit.Most, Increment = 5, Value = 60, Width = 90, Margin = new(0, 0, 8, 0) };
    readonly IReadOnlyList<FoundGame> _games;
    readonly LimitView? _now;
    string? _path;

    public Request? Result { get; private set; }
    /// <summary>What is limited, in words for the last question.</summary>
    public string Subject { get; private set; } = "";
    public int Minutes => (int)_minutes.Value;

    public LimitDialog(IReadOnlyList<FoundGame> games, LimitView? now = null) : base(now is null ? T("给一个游戏或网站限时") : T("修改每天的时长"), 480, 250)
    {
        (_games, _now) = (games, now);
        var rows = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        static Label Word(string t) => new() { Text = t, AutoSize = true, Margin = new(0, 3, 8, 4) };
        var time = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(0) }; time.Controls.AddRange([Word(T("每天最多")), _minutes, Word(T("分钟"))]);
        if (now is null)
        {
            _what.Items.AddRange([.. games.Select(g => g.Name), T("网站…"), T("其他程序…")]); _what.SelectedIndex = 0;
            _what.SelectedIndexChanged += (_, _) => Chosen(); rows.Controls.AddRange([Word(T("限制哪一个？")), _what, _site, _program]); Chosen();
        }
        else
        {
            _minutes.Value = now.Limit.Minutes; rows.Controls.Add(new Label { Text = now.Limit.Name, AutoSize = true, Font = Look.Text(12, true), Margin = new(0, 0, 0, 12) });
            var free = new RoundButton { Text = T("不再限时") }; free.Click += (_, _) => { Subject = now.Limit.Name; Result = new("setLimit", Key: now.Limit.Key); DialogResult = DialogResult.OK; }; Bar.Controls.Add(free);
        }
        rows.Controls.Add(time);
        if (now is not null) rows.Controls.Add(new Label { Text = T("改少立即生效，改多或不再限时要等 6 小时。"), AutoSize = true, ForeColor = Look.Muted, Margin = new(0, 14, 0, 0) });
        Body.Controls.Add(rows); Ok.DialogResult = DialogResult.None; Ok.Click += (_, _) => Accept();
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
        if (_now is not null) (Subject, Result) = (_now.Limit.Name, new("setLimit", Key: _now.Limit.Key, Minutes: Minutes));
        else if (IsSite)
        {
            if (Sites.Normalize(_site.Text) is not { } d) { MessageBox.Show(this, T("网址不正确，请输入类似 example.com 的网址。"), "Game Lock"); return; }
            d = Sites.Whole(d); (Subject, Result) = (d, new("setLimit", Site: d, Minutes: Minutes));
        }
        else if (IsProgram)
        {
            if (_path is null) { Pick(); return; }
            (Subject, Result) = (Path.GetFileName(_path), new("setLimit", Path: _path, Minutes: Minutes));
        }
        else { var g = _games[_what.SelectedIndex]; (Subject, Result) = (g.Name, new("setLimit", Game: g.Folder, Minutes: Minutes)); }
        DialogResult = DialogResult.OK;
    }
}
