using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Quiddre.App;

/// <summary>界面统一配色与绘制小工具。只依赖 GDI+，不引第三方库。</summary>
internal static class Ui
{
    public static readonly Color Accent = Color.FromArgb(0x5B, 0x5B, 0xD6);
    public static readonly Color AccentDark = Color.FromArgb(0x46, 0x46, 0xC4);
    public static readonly Color AccentSoft = Color.FromArgb(0xEE, 0xEE, 0xFB);
    public static readonly Color AccentLine = Color.FromArgb(0xDE, 0xDE, 0xF8);
    public static readonly Color Ink = Color.FromArgb(0x14, 0x16, 0x1A);
    public static readonly Color Ink2 = Color.FromArgb(0x5A, 0x61, 0x6B);
    public static readonly Color Ink3 = Color.FromArgb(0x8A, 0x92, 0x9D);
    public static readonly Color Line = Color.FromArgb(0xE6, 0xE8, 0xEC);
    public static readonly Color Line2 = Color.FromArgb(0xEE, 0xF0, 0xF3);
    public static readonly Color Soft = Color.FromArgb(0xFA, 0xFA, 0xFB);
    public static readonly Color Hover = Color.FromArgb(0xF4, 0xF5, 0xF8);
    public static readonly Color Ok = Color.FromArgb(0x1F, 0x9D, 0x6B);
    public static readonly Color Warn = Color.FromArgb(0xD9, 0x77, 0x06);

    public static Font F(float pt, FontStyle style = FontStyle.Regular) =>
        new("Microsoft YaHei UI", pt, style, GraphicsUnit.Point);

    public static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0) return p;
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, Rectangle r, int radius, Color color)
    {
        using var p = Round(r, radius);
        using var b = new SolidBrush(color);
        g.FillPath(b, p);
    }

    public static void StrokeRound(Graphics g, Rectangle r, int radius, Color color, float width = 1f, DashStyle dash = DashStyle.Solid)
    {
        using var p = Round(r, radius);
        using var pen = new Pen(color, width) { DashStyle = dash };
        g.DrawPath(pen, p);
    }

    public static string Size(long n)
    {
        if (n < 1024) return n + " B";
        if (n < 1024L * 1024) return (n / 1024.0).ToString("0.0") + " KB";
        if (n < 1024L * 1024 * 1024) return (n / 1024.0 / 1024).ToString("0.0") + " MB";
        return (n / 1024.0 / 1024 / 1024).ToString("0.00") + " GB";
    }
}

/// <summary>扁平按钮：可带矢量图标，三种样式。</summary>
internal sealed class FlatButton : Control
{
    public enum Kind { Primary, Soft, Ghost }

    private bool _hover, _down;

    public string Icon;
    public Kind Style = Kind.Ghost;
    public int IconSize = 18;

    public FlatButton(string text, string icon = null, Kind kind = Kind.Ghost, int width = 0)
    {
        Text = text;
        Icon = icon;
        Style = kind;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        Font = Ui.F(9.5f);
        BackColor = Color.White;
        Height = 34;
        Cursor = Cursors.Hand;
        if (width > 0) Width = width;
        else Width = MeasureWidth();
    }

    private int MeasureWidth()
    {
        int w = 24;
        if (!string.IsNullOrEmpty(Icon)) w += IconSize + 7;
        w += TextRenderer.MeasureText(Text, Font).Width;
        return Math.Max(56, w);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        if (Width <= 0) Width = MeasureWidth();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Color.White);

        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        bool on = Enabled;
        Color text = Ui.Ink2, bg = Color.Transparent, border = Color.Transparent;

        switch (Style)
        {
            case Kind.Primary:
                bg = _down ? Ui.AccentDark : (_hover ? Ui.AccentDark : Ui.Accent);
                text = Color.White;
                if (!on) { bg = Color.FromArgb(0xC9, 0xC9, 0xE8); }
                break;
            case Kind.Soft:
                bg = _down ? Color.FromArgb(0xE0, 0xE0, 0xF8) : (_hover ? Color.FromArgb(0xE6, 0xE6, 0xFA) : Ui.AccentSoft);
                text = Ui.Accent;
                border = Ui.AccentLine;
                if (!on) { bg = Ui.Soft; text = Ui.Ink3; border = Ui.Line; }
                break;
            default:
                bg = _down ? Color.FromArgb(0xEC, 0xEE, 0xF2) : (_hover ? Ui.Hover : Color.Transparent);
                text = on ? Ui.Ink2 : Ui.Ink3;
                break;
        }

        if (bg != Color.Transparent) Ui.FillRound(g, r, 8, bg);
        if (border != Color.Transparent) Ui.StrokeRound(g, r, 8, border);

        int contentW = 0;
        var iconImg = string.IsNullOrEmpty(Icon) ? null : VectorIcons.Get(Icon, IconSize, text);
        int textW = TextRenderer.MeasureText(Text, Font).Width;
        contentW = textW + (iconImg != null ? IconSize + 7 : 0);
        int x = (Width - contentW) / 2;
        int cy = Height / 2;

        if (iconImg != null)
        {
            g.DrawImage(iconImg, x, cy - IconSize / 2, IconSize, IconSize);
            x += IconSize + 7;
        }
        TextRenderer.DrawText(g, Text, Font,
            new Rectangle(x, 0, textW + 4, Height), text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// <summary>4px 细进度条，自己画，比系统 ProgressBar 干净。</summary>
internal sealed class ThinBar : Control
{
    private int _value;

    public int Value
    {
        get => _value;
        set { _value = Math.Clamp(value, 0, 100); Invalidate(); }
    }

    public Color Fill = Ui.Accent;

    public ThinBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 4;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Color.White);
        var track = new Rectangle(0, 0, Width, Height);
        Ui.FillRound(g, track, Height, Color.FromArgb(0xE4, 0xE6, 0xEA));
        int w = (int)(Width * _value / 100.0);
        if (w > 0) Ui.FillRound(g, new Rectangle(0, 0, w, Height), Height, Fill);
    }
}

/// <summary>带底的输入框容器，看着像设计稿里的圆角输入框。</summary>
internal sealed class Field : Panel
{
    public readonly TextBox Box;

    public Field(bool readOnly = false)
    {
        BackColor = Color.White;
        Padding = new Padding(0);
        SetStyle(ControlStyles.ResizeRedraw, true);

        Box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Font = Ui.F(9.5f),
            ForeColor = Ui.Ink,
            BackColor = Color.White,
            ReadOnly = readOnly
        };
        Box.SetBounds(11, 8, Width - 22, 20);
        Box.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        Controls.Add(Box);

        // 高度要放在最后设：设高度会立刻触发 OnResize，那时候 Box 必须已经存在，
        // 否则一 new 出来就是空引用（新建压缩包窗口就是这么打不开的）。
        Height = 34;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.White);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Ui.StrokeRound(e.Graphics, new Rectangle(0, 0, Width - 1, Height - 1), 8, Ui.Line);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Box is null) return;   // 构造期保护：先来的重排不要碰还没建好的子控件
        Box.SetBounds(11, (Height - Box.PreferredHeight) / 2 + 1, Width - 22, Box.PreferredHeight);
    }
}
