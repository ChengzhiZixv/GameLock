using GameLock.Core;
using static GameLock.Core.L;

namespace GameLock.Wizard;

/// <summary>One small white box per open period, filled in on the spot, and below the last one a button for one more. Used by the installer and by the main window.</summary>
public sealed class SlotEditor : TableLayoutPanel
{
    static readonly int[] Order = [1, 2, 3, 4, 5, 6, 0]; // Monday first
    readonly RoundButton _add = new() { Text = "+  " + T("添加时段"), Margin = new(0, 2, 0, 8) };
    readonly List<Entry> _entries = [];

    public event Action? Changed;
    public List<Slot> Slots => [.. _entries.Select(e => e.Slot)];

    public SlotEditor(IEnumerable<Slot> start)
    {
        Dock = DockStyle.Fill; ColumnCount = 1; Margin = new(0); AutoScroll = true; // scrolls only when the window has no room left
        ColumnStyles.Add(new(SizeType.Percent, 100));
        _add.Click += (_, _) => { if (_entries.Count >= 50) return; Add(5, 6, TimeSpan.FromHours(20), TimeSpan.FromHours(22)); ScrollControlIntoView(_add); Changed?.Invoke(); };
        Controls.Add(_add);
        foreach (var s in start)
            for (int i = 0; i < 7; i++)
            {
                if (!s.Days.Contains(Order[i])) continue;
                int j = i; while (j < 6 && s.Days.Contains(Order[j + 1])) j++;
                Add(i, j, s.From, s.Until); i = j; // days that do not follow each other become separate boxes
            }
    }

    Entry Add(int first, int last, TimeSpan from, TimeSpan until)
    {
        var e = new Entry(first, last, from, until);
        // Later, because the button being clicked is one of those thrown away.
        e.Remove.Click += (_, _) => BeginInvoke(() => { _entries.Remove(e); Controls.Remove(e); e.Dispose(); Changed?.Invoke(); });
        e.Changed += () => Changed?.Invoke();
        _entries.Add(e); Controls.Add(e); Controls.SetChildIndex(_add, Controls.Count - 1);
        return e;
    }

    sealed class Entry : Panel
    {
        readonly ComboBox _first, _last;
        readonly DateTimePicker _from, _until;
        public event Action? Changed;
        public readonly RoundButton Remove = new() { Text = T("删除"), Small = true, Margin = new(6, 0, 0, 0) };

        public Entry(int first, int last, TimeSpan from, TimeSpan until)
        {
            Height = 52; Dock = DockStyle.Top; Margin = new(0, 0, 0, 8); Padding = new(12, 11, 8, 6); DoubleBuffered = true; BackColor = Look.Back; ResizeRedraw = true;
            (_first, _last, _from, _until) = (Day(first), Day(last), Time(from), Time(until));
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Look.Back };
            row.Controls.AddRange([_first, Word(T("到")), _last, new Panel { Width = 18, Height = 1 }, _from, Word(T("到")), _until, Remove]);
            Controls.Add(row);
            foreach (var c in new[] { _first, _last }) c.SelectedIndexChanged += (_, _) => Changed?.Invoke();
            foreach (var c in new[] { _from, _until }) c.ValueChanged += (_, _) => Changed?.Invoke();
        }

        static Label Word(string t) => new() { Text = t, AutoSize = true, Margin = new(0, 5, 6, 0) };
        static ComboBox Day(int at)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 84, Margin = new(0, 1, 6, 0) };
            c.Items.AddRange([T("周一"), T("周二"), T("周三"), T("周四"), T("周五"), T("周六"), T("周日")]); c.SelectedIndex = at;
            return c;
        }
        static DateTimePicker Time(TimeSpan t) => new() { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = 84, Margin = new(0, 2, 6, 0), Value = new DateTime(2000, 1, 1) + TimeSpan.FromMinutes(t.TotalMinutes % 1440) };

        public Slot Slot
        {
            get
            {
                static TimeSpan Of(DateTimePicker p) => new(p.Value.Hour, p.Value.Minute, 0);
                var days = new List<int>(); // Saturday to Monday goes around the end of the week
                for (int i = _first.SelectedIndex; ; i = (i + 1) % 7) { days.Add(Order[i]); if (i == _last.SelectedIndex) break; }
                return new(days, Of(_from), Of(_until) is { Ticks: > 0 } u ? u : TimeSpan.FromHours(24)); // 00:00 as an end means midnight
            }
        }
        protected override void OnPaint(PaintEventArgs e) => Look.Box(this, e.Graphics, Look.Back, Look.Edge, 1, 8);
    }
}
