using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Quiddre.App;

/// <summary>一套色板。浅色与深色只差这里的数值，绘制代码一律读 Ui.P。</summary>
internal sealed class Palette
{
    public Color Bg, Card, Foot, Line, Line2, Ink, Ink2, Ink3;
    public Color Accent, Accent2, AccentSoft, AccentLine, Hover, Soft;
    public Color Ok, Warn, ChipBg, ChipInk, Shadow, Track;
}

/// <summary>界面统一配色与绘制小工具。只依赖 GDI+，不引第三方库。</summary>
internal static class Ui
{
    public static readonly Palette Light = new()
    {
        Bg = Color.FromArgb(0xF4, 0xF5, 0xFA),
        Card = Color.White,
        Foot = Color.FromArgb(0xF7, 0xF8, 0xFC),
        Line = Color.FromArgb(0xE9, 0xEB, 0xF1),
        Line2 = Color.FromArgb(0xF0, 0xF2, 0xF7),
        Ink = Color.FromArgb(0x12, 0x14, 0x1A),
        Ink2 = Color.FromArgb(0x56, 0x5E, 0x6B),
        Ink3 = Color.FromArgb(0x8E, 0x96, 0xA3),
        Accent = Color.FromArgb(0x63, 0x60, 0xE0),
        Accent2 = Color.FromArgb(0x8B, 0x7B, 0xF5),
        AccentSoft = Color.FromArgb(0xEF, 0xEE, 0xFE),
        AccentLine = Color.FromArgb(0xE2, 0xDE, 0xFB),
        Hover = Color.FromArgb(0xF5, 0xF6, 0xFA),
        Soft = Color.FromArgb(0xF7, 0xF8, 0xFC),
        Ok = Color.FromArgb(0x12, 0xA1, 0x6C),
        Warn = Color.FromArgb(0xE0, 0x8A, 0x2B),
        ChipBg = Color.FromArgb(0xF3, 0xF5, 0xF9),
        ChipInk = Color.FromArgb(0x78, 0x80, 0x8E),
        Shadow = Color.FromArgb(0x12, 0x14, 0x1A),
        Track = Color.FromArgb(0xE7, 0xE9, 0xF0)
    };

    public static readonly Palette Dark = new()
    {
        Bg = Color.FromArgb(0x12, 0x15, 0x1B),
        Card = Color.FromArgb(0x1B, 0x1F, 0x27),
        Foot = Color.FromArgb(0x15, 0x18, 0x1F),
        Line = Color.FromArgb(0x2A, 0x2E, 0x3A),
        Line2 = Color.FromArgb(0x23, 0x27, 0x31),
        Ink = Color.FromArgb(0xED, 0xEF, 0xF5),
        Ink2 = Color.FromArgb(0xB8, 0xBF, 0xCD),
        Ink3 = Color.FromArgb(0x8B, 0x93, 0xA3),
        Accent = Color.FromArgb(0x8B, 0x7B, 0xF5),
        Accent2 = Color.FromArgb(0xA9, 0xA4, 0xFF),
        AccentSoft = Color.FromArgb(0x2A, 0x27, 0x48),
        AccentLine = Color.FromArgb(0x3A, 0x37, 0x68),
        Hover = Color.FromArgb(0x22, 0x27, 0x32),
        Soft = Color.FromArgb(0x17, 0x1A, 0x21),
        Ok = Color.FromArgb(0x4F, 0xD1, 0xA0),
        Warn = Color.FromArgb(0xE0, 0xA4, 0x63),
        ChipBg = Color.FromArgb(0x23, 0x28, 0x33),
        ChipInk = Color.FromArgb(0x8B, 0x93, 0xA3),
        Shadow = Color.FromArgb(0x00, 0x00, 0x00),
        Track = Color.FromArgb(0x26, 0x2B, 0x36)
    };

    public static Palette P = Light;
    public static bool IsDark => ReferenceEquals(P, Dark);
    public static void SetDark(bool dark) => P = dark ? Dark : Light;

    public static Color Accent => P.Accent;
    public static Color Accent2 => P.Accent2;
    public static Color AccentSoft => P.AccentSoft;
    public static Color AccentLine => P.AccentLine;
    public static Color Ink => P.Ink;
    public static Color Ink2 => P.Ink2;
    public static Color Ink3 => P.Ink3;
    public static Color Line => P.Line;
    public static Color Line2 => P.Line2;
    public static Color Soft => P.Soft;
    public static Color Hover => P.Hover;
    public static Color Ok => P.Ok;
    public static Color Warn => P.Warn;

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

    public static void GradientRound(Graphics g, Rectangle r, int radius, Color a, Color b, bool vertical = false)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var p = Round(r, radius);
        using var br = new LinearGradientBrush(r, a, b, vertical ? 90f : 0f);
        g.FillPath(br, p);
    }

    /// <summary>卡片柔影：几圈递减透明度的圆角描边，比真正的高斯便宜得多。</summary>
    public static void SoftShadow(Graphics g, Rectangle r, int radius, int depth = 8)
    {
        for (int i = depth; i >= 1; i--)
        {
            int alpha = IsDark ? 6 : Math.Max(2, 14 - i);
            var rr = new Rectangle(r.X - i, r.Y - i + 2, r.Width + i * 2, r.Height + i * 2);
            StrokeRound(g, rr, radius + i, Color.FromArgb(alpha, P.Shadow), 2f);
        }
    }

    /// <summary>一枚胶囊标签，画在指定位置，返回它占的宽度。</summary>
    public static int Chip(Graphics g, int x, int y, string text, Font font, Color bg, Color ink, int h = 20, Color? dot = null)
    {
        int tw = TextRenderer.MeasureText(text, font).Width;
        int w = tw + 18 + (dot != null ? 12 : 0);
        var r = new Rectangle(x, y, w, h);
        FillRound(g, r, h / 2, bg);
        int tx = x + 9;
        if (dot != null)
        {
            using var b = new SolidBrush(dot.Value);
            g.FillEllipse(b, x + 9, y + h / 2 - 3, 6, 6);
            tx += 12;
        }
        TextRenderer.DrawText(g, text, font, new Rectangle(tx, y, tw + 4, h), ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        return w;
    }

    public static string Size(long n)
    {
        if (n < 1024) return n + " B";
        if (n < 1024L * 1024) return (n / 1024.0).ToString("0.0") + " KB";
        if (n < 1024L * 1024 * 1024) return (n / 1024.0 / 1024).ToString("0.0") + " MB";
        return (n / 1024.0 / 1024 / 1024).ToString("0.00") + " GB";
    }
}

/// <summary>卡片：圆角白底 + 柔影，子控件留出内边距。</summary>
internal sealed class Card : Panel
{
    public int Radius = 14;
    public bool DrawShadow = true;

    public Card()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.P.Card;
        Padding = new Padding(1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Ui.P.Bg);
        var r = new Rectangle(3, 3, Width - 7, Height - 8);
        if (DrawShadow) Ui.SoftShadow(g, r, Radius);
        Ui.FillRound(g, r, Radius, Ui.P.Card);
        using var pen = new Pen(Color.FromArgb(Ui.IsDark ? 38 : 255, Ui.P.Line));
        using var path = Ui.Round(r, Radius);
        g.DrawPath(pen, path);
    }
}

/// <summary>胶囊按钮：主操作走主色渐变，次操作是玻璃胶囊。</summary>
internal sealed class FlatButton : Control
{
    public enum Kind { Primary, Soft, Ghost, Glass }

    private bool _hover, _down;

    public string Icon;
    public Kind Style = Kind.Ghost;
    public int IconSize = 16;

    public FlatButton(string text, string icon = null, Kind kind = Kind.Ghost, int width = 0)
    {
        Text = text;
        Icon = icon;
        Style = kind;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        Font = Ui.F(9.5f);
        BackColor = Color.Transparent;
        Height = 36;
        Cursor = Cursors.Hand;
        if (width > 0) Width = width;
        else Width = MeasureWidth();
    }

    private int MeasureWidth()
    {
        int w = 28;
        if (!string.IsNullOrEmpty(Icon)) w += IconSize + 7;
        w += TextRenderer.MeasureText(Text, Font).Width;
        return Math.Max(58, w);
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
        g.Clear(Parent?.BackColor ?? Ui.P.Bg);

        bool on = Enabled;
        var r = new Rectangle(1, 1, Width - 3, Height - 3);
        int rad = r.Height / 2;
        Color text = Ui.Ink2;

        switch (Style)
        {
            case Kind.Primary:
                if (on)
                {
                    using (var sh = new SolidBrush(Color.FromArgb(Ui.IsDark ? 50 : 70, Ui.Accent)))
                        g.FillPath(sh, Round(new Rectangle(2, 3, Width - 5, Height - 4), rad));
                    Ui.GradientRound(g, r, rad,
                        _down ? Ui.P.Accent : Color.FromArgb(
                            (Ui.Accent.R + Ui.Accent2.R) / 2, (Ui.Accent.G + Ui.Accent2.G) / 2, (Ui.Accent.B + Ui.Accent2.B) / 2),
                        _hover ? Ui.Accent2 : Ui.Accent2);
                }
                else Ui.FillRound(g, r, rad, Ui.IsDark ? Ui.P.ChipBg : Color.FromArgb(0xC9, 0xCB, 0xE6));
                text = Color.White;
                break;

            case Kind.Soft:
                Ui.FillRound(g, r, rad, on ? (_down ? Ui.P.AccentLine : Ui.AccentSoft) : (Ui.IsDark ? Ui.P.ChipBg : Ui.P.Soft));
                Ui.StrokeRound(g, r, rad, on ? Ui.AccentLine : Ui.P.Line);
                text = on ? Ui.Accent : Ui.Ink3;
                break;

            case Kind.Glass:
                Ui.FillRound(g, r, rad, on ? (_down ? Ui.AccentSoft : (_hover ? Ui.Hover : Ui.P.Card)) : (Ui.IsDark ? Ui.P.ChipBg : Ui.P.Soft));
                Ui.StrokeRound(g, r, rad, Ui.P.Line);
                text = on ? Ui.Ink2 : Ui.Ink3;
                break;

            default:
                if (_down || _hover) Ui.FillRound(g, r, rad, _down ? Ui.P.AccentSoft : Ui.Hover);
                text = on ? Ui.Ink2 : Ui.Ink3;
                break;
        }

        var iconImg = string.IsNullOrEmpty(Icon) ? null : VectorIcons.Get(Icon, IconSize, text);
        int textW = TextRenderer.MeasureText(Text, Font).Width;
        int contentW = textW + (iconImg != null ? IconSize + 7 : 0);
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

        static GraphicsPath Round(Rectangle rr, int radius) => Ui.Round(rr, radius);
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

    public ThinBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 5;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Ui.P.Foot);
        var track = new Rectangle(0, 0, Width, Height);
        Ui.FillRound(g, track, Height, Ui.P.Track);
        int w = (int)(Width * _value / 100.0);
        if (w > 0) Ui.GradientRound(g, new Rectangle(0, 0, w, Height), Height / 2 + 1, Ui.Accent, Ui.Accent2);
    }
}

/// <summary>胶囊输入框，看着像设计稿里的圆角输入框。</summary>
internal sealed class Field : Panel
{
    public readonly TextBox Box;
    private readonly bool _hasIcon;

    public Field(bool readOnly = false, bool withIcon = false)
    {
        _hasIcon = withIcon;
        BackColor = Color.Transparent;
        Padding = new Padding(0);
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);

        Box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Font = Ui.F(9.5f),
            ForeColor = Ui.Ink,
            BackColor = Ui.P.Card,
            ReadOnly = readOnly
        };
        Controls.Add(Box);

        Height = 36;
        Box.SetBounds(_hasIcon ? 34 : 14, 9, Math.Max(10, Width - (_hasIcon ? 48 : 28)), 20);
        Box.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
    }

    public void Repaint()
    {
        Box.ForeColor = Ui.Ink;
        Box.BackColor = Ui.P.Card;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Ui.P.Card);
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        Ui.FillRound(g, r, Height / 2, Ui.P.Card);
        Ui.StrokeRound(g, r, Height / 2, Ui.P.Line);
        if (_hasIcon)
        {
            var img = VectorIcons.Get("search", 14, Ui.Ink3);
            g.DrawImage(img, 13, (Height - 14) / 2, 14, 14);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Box is null) return;
        int left = _hasIcon ? 34 : 14;
        Box.SetBounds(left, (Height - Box.PreferredHeight) / 2 + 1, Math.Max(10, Width - left - 14), Box.PreferredHeight);
    }
}
