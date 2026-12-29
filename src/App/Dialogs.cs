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
