using System.Drawing.Drawing2D;

namespace GameLock.Wizard;

/// <summary>Colours, fonts and the few hand-drawn controls shared by the installer and the main window.</summary>
public static class Look
{
    public static readonly Color Back = Color.White, Ink = Color.FromArgb(30, 36, 51), Muted = Color.FromArgb(100, 109, 130), Edge = Color.FromArgb(222, 227, 237), Soft = Color.FromArgb(246, 248, 252),
        Accent = Color.FromArgb(59, 108, 246), AccentSoft = Color.FromArgb(236, 242, 255), Side = Color.FromArgb(27, 35, 58), Red = Color.FromArgb(201, 55, 44), Green = Color.FromArgb(24, 138, 78), Amber = Color.FromArgb(176, 98, 0), AmberSoft = Color.FromArgb(255, 246, 228);

    public static Font Text(float size = 10, bool bold = false) => new("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular);

    public static void Apply(Form f) { f.BackColor = Back; f.ForeColor = Ink; f.Font = Text(); f.AutoScaleMode = AutoScaleMode.Dpi; f.Icon = Shield; }

    public static readonly Icon Shield = MakeIcon();
    static Icon MakeIcon()
    {
        using var b = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(b)) { g.SmoothingMode = SmoothingMode.AntiAlias; DrawLock(g, new(0, 0, 64, 64)); }
        return Icon.FromHandle(b.GetHicon());
    }

    /// <summary>The logo: a white padlock on a blue tile.</summary>
    public static void DrawLock(Graphics g, RectangleF r)
    {
        float u = r.Width / 64;
        using var tile = Round(new(r.X + u, r.Y + u, 62 * u, 62 * u), 15 * u); using var blue = new SolidBrush(Accent); g.FillPath(blue, tile);
        using var pen = new Pen(Color.White, 5.5f * u); g.DrawArc(pen, r.X + 21.5f * u, r.Y + 13 * u, 21 * u, 24 * u, 180, 180);
        g.DrawLine(pen, r.X + 21.5f * u, r.Y + 24.5f * u, r.X + 21.5f * u, r.Y + 31 * u); g.DrawLine(pen, r.X + 42.5f * u, r.Y + 24.5f * u, r.X + 42.5f * u, r.Y + 31 * u);
        using var body = Round(new(r.X + 15 * u, r.Y + 29 * u, 34 * u, 22 * u), 5 * u); g.FillPath(Brushes.White, body); g.FillEllipse(blue, r.X + 28.5f * u, r.Y + 36.5f * u, 7 * u, 7 * u);
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath(); float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
        return p;
    }

    internal static void Box(Control c, Graphics g, Color fill, Color edge, float width = 1, int radius = 7)
    {
        g.Clear(c.Parent?.BackColor ?? Back); g.SmoothingMode = SmoothingMode.AntiAlias;
        float w = c.LogicalToDeviceUnits(1) * width, h = w / 2;
        using var path = Round(new(h, h, c.Width - w - 1, c.Height - w - 1), c.LogicalToDeviceUnits(radius)); using var b = new SolidBrush(fill); using var p = new Pen(edge, w);
        g.FillPath(b, path); g.DrawPath(p, path);
    }

    internal static Size Fit(Control c, int padX, int height, int minWidth = 0)
    {
        var t = TextRenderer.MeasureText(c.Text, c.Font);
        return new(Math.Max(c.LogicalToDeviceUnits(minWidth), t.Width + c.LogicalToDeviceUnits(padX) * 2), Math.Max(c.LogicalToDeviceUnits(height), t.Height));
    }
}

public sealed class RoundButton : Button
{
    bool _over, _down;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public bool Primary { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public bool Small { get; set; }
    public RoundButton() { AutoSize = true; Margin = new(4); Cursor = Cursors.Hand; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
    public override Size GetPreferredSize(Size s) => Small ? Look.Fit(this, 10, 30) : Look.Fit(this, 16, 38, 96);
    protected override void OnMouseEnter(EventArgs e) { _over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _over = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var fill = !Enabled ? Look.Soft : Primary ? (_down ? ControlPaint.Dark(Look.Accent, .05f) : _over ? ControlPaint.Light(Look.Accent, .2f) : Look.Accent) : _down ? Look.Edge : _over ? Look.Soft : Look.Back;
        bool ring = Focused && ShowFocusCues;
        Look.Box(this, e.Graphics, fill, ring ? Look.Ink : !Enabled ? Look.Edge : Primary ? fill : Look.Edge, ring ? 2 : 1);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, !Enabled ? Color.FromArgb(150, 158, 176) : Primary ? Color.White : Look.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

/// <summary>One answer or choice drawn as a wide box.</summary>
public sealed class Card : RadioButton
{
    public Card() { AutoSize = false; Height = 46; Margin = new(0, 0, 0, 8); Cursor = Cursors.Hand; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; int S(int n) => LogicalToDeviceUnits(n);
        Look.Box(this, g, Checked ? Look.AccentSoft : Look.Back, Checked ? Look.Accent : Focused && ShowFocusCues ? Look.Ink : Look.Edge, Checked ? 2 : 1, 9);
        int d = S(18), y = (Height - d) / 2; using var p = new Pen(Checked ? Look.Accent : Color.FromArgb(170, 178, 196), S(2)); g.DrawEllipse(p, S(18), y, d, d);
        if (Checked) { using var b = new SolidBrush(Look.Accent); g.FillEllipse(b, S(18) + d / 4f, y + d / 4f, d / 2f, d / 2f); }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(S(48), 0, Width - S(56), Height), Look.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.WordBreak);
    }
}

/// <summary>A box with round corners around a list or a text.</summary>
public sealed class RoundBox : Panel
{
    readonly Color _fill, _edge;
    public RoundBox(Control inside, Color? fill = null, Color? edge = null, int pad = 10)
    {
        (_fill, _edge) = (fill ?? Look.Back, edge ?? Look.Edge); Dock = DockStyle.Fill; Padding = new(pad); Margin = new(0, 4, 0, 4); BackColor = _fill; DoubleBuffered = true; ResizeRedraw = true;
        inside.Dock = DockStyle.Fill; inside.BackColor = _fill; Controls.Add(inside);
    }
    protected override void OnPaint(PaintEventArgs e) => Look.Box(this, e.Graphics, _fill, _edge, 1, 9);
}

/// <summary>Page building blocks shared by the installer and the main window.</summary>
public static class Parts
{
    public static Label Note(string t) => new() { Text = t, AutoSize = true, MaximumSize = new(570, 0), ForeColor = Look.Muted, Margin = new(0, 0, 0, 12) };
    /// <summary>Rows from top to bottom. The one named as filling takes the space that is left.</summary>
    public static TableLayoutPanel Stack(params Control[] rows) => Filled(null, rows);
    public static TableLayoutPanel Filled(Control? fills, params Control[] rows)
    {
        var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 }; g.ColumnStyles.Add(new(SizeType.Percent, 100)); // never wider than the window
        // Each row names its place: otherwise a hidden row would move all rows below it up into the wrong heights.
        for (int i = 0; i < rows.Length; i++) { g.RowStyles.Add(rows[i] == fills ? new(SizeType.Percent, 100) : new(SizeType.AutoSize)); g.Controls.Add(rows[i], 0, i); }
        if (fills is null) { g.RowStyles.Add(new(SizeType.Percent, 100)); g.Controls.Add(new Panel(), 0, rows.Length); }
        return g;
    }

    public static TableLayoutPanel Table() { var t = new TableLayoutPanel { ColumnCount = 2, AutoScroll = true }; t.ColumnStyles.Add(new(SizeType.AutoSize)); t.ColumnStyles.Add(new(SizeType.Percent, 100)); return t; }
    public static void Row(TableLayoutPanel t, string head, string text, Color head1, int headWidth)
    {
        t.RowStyles.Add(new(SizeType.AutoSize));
        t.Controls.Add(new Label { Text = head, AutoSize = true, MaximumSize = new(headWidth, 0), ForeColor = head1, Margin = new(6, 5, 10, 5) });
        t.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new(530 - headWidth, 0), Margin = new(0, 5, 0, 5) });
    }
}

/// <summary>The dark strip with the logo.</summary>
public class BrandPanel : Panel
{
    public BrandPanel() { Dock = DockStyle.Left; Width = 230; BackColor = Look.Side; DoubleBuffered = true; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; int S(int n) => LogicalToDeviceUnits(n);
        Look.DrawLock(g, new(S(24), S(26), S(36), S(36)));
        using var name = Look.Text(13, true); TextRenderer.DrawText(g, "Game Lock", name, new Point(S(68), S(32)), Color.White);
    }
}

/// <summary>One page name in the dark strip.</summary>
public sealed class NavItem : RadioButton
{
    bool _over;
    public NavItem() { AutoSize = false; Size = new(206, 42); Margin = new(0, 0, 0, 4); Cursor = Cursors.Hand; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnMouseEnter(EventArgs e) { _over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _over = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var fill = Checked ? Look.Accent : _over ? Color.FromArgb(46, 57, 88) : Look.Side;
        Look.Box(this, e.Graphics, fill, Focused && ShowFocusCues ? Color.White : fill, 1, 8);
        using var f = Look.Text(10, Checked);
        TextRenderer.DrawText(e.Graphics, Text, f, new Rectangle(LogicalToDeviceUnits(14), 0, Width - LogicalToDeviceUnits(18), Height), Checked ? Color.White : Color.FromArgb(190, 200, 224), TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Takes pasted links and shows which sites they mean. For a part of a site it offers to block the whole one.</summary>
public sealed class SiteInput : TableLayoutPanel
{
    public readonly TextBox Box = new() { BorderStyle = BorderStyle.None };
    readonly Label _means = new() { AutoSize = true, MaximumSize = new(570, 0), ForeColor = Look.Muted, Margin = new(0, 2, 0, 2) };
    public readonly CheckBox Whole = new() { AutoSize = true, Checked = true, Visible = false, Margin = new(3, 0, 0, 2) };

    public SiteInput(Control? button = null)
    {
        AutoSize = true; ColumnCount = 1; Dock = DockStyle.Top; Margin = new(0); ColumnStyles.Add(new(SizeType.Percent, 100));
        var line = new Panel { Height = 40, Dock = DockStyle.Top, Margin = new(0, 4, 0, 2) }; line.Controls.Add(new RoundBox(Box) { Margin = new(0) });
        if (button is not null) { button.Dock = DockStyle.Right; line.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 10 }); line.Controls.Add(button); }
        Controls.Add(line); Controls.Add(_means); Controls.Add(Whole);
        Box.TextChanged += (_, _) => Tell(); Whole.CheckedChanged += (_, _) => Tell(); Tell();
    }

    public static string[] Split(string text) => text.Split([' ', ',', ';', '，', '；', '、', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
    string[] Typed => Split(Box.Text);
    /// <summary>The first entry that is no address, or null.</summary>
    public string? Wrong => Typed.FirstOrDefault(t => GameLock.Core.Sites.Normalize(t) is null);
    IEnumerable<string> Plain => Typed.Select(GameLock.Core.Sites.Normalize).OfType<string>().Distinct();
    public List<string> Sites => [.. (Whole.Checked ? Plain.Select(GameLock.Core.Sites.Whole) : Plain).Distinct()];

    void Tell()
    {
        var parts = Plain.Where(d => GameLock.Core.Sites.Whole(d) != d).ToList();
        Whole.Visible = parts.Count > 0; Whole.Text = GameLock.Core.L.T("连整个 {0} 一起封", GameLock.Core.L.Names(parts.Select(GameLock.Core.Sites.Whole).Distinct()));
        _means.Text = Typed.Length == 0 ? GameLock.Core.L.T("可以直接粘贴网址，几个网站用空格分开。") : Sites.Count == 0 ? GameLock.Core.L.T("还没有认出网站") : GameLock.Core.L.T("将封掉：{0}", GameLock.Core.L.Names(Sites));
    }
}
