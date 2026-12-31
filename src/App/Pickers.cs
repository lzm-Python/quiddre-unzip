using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Quiddre.App;

/// <summary>胶囊分段选择器：一条圆角底槽里切若干段，选中那段填主色渐变。
/// 用来替掉系统 ComboBox —— 方角下拉框在这套界面里很跳。</summary>
internal sealed class SegPicker : Control
{
    private readonly List<string> _items = new();
    private int _sel;

    public event EventHandler? Changed;

    public SegPicker(float pt = 8.8f)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = Ui.F(pt);
        Height = 34;
        Cursor = Cursors.Hand;
    }

    public int SelectedIndex
    {
        get => _sel;
        set
        {
            int v = _items.Count == 0 ? 0 : Math.Clamp(value, 0, _items.Count - 1);
            if (v == _sel) return;
            _sel = v;
            Invalidate();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public string SelectedText => _sel >= 0 && _sel < _items.Count ? _items[_sel] : "";

    public void SetItems(params string[] items)
    {
        _items.Clear();
        _items.AddRange(items);
        _sel = Math.Clamp(_sel, 0, Math.Max(0, _items.Count - 1));
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_items.Count == 0) return;
        double step = (Width - 5) / (double)_items.Count;
        int i = (int)Math.Floor((e.X - 2) / step);
        SelectedIndex = Math.Clamp(i, 0, _items.Count - 1);
        Focus();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_items.Count == 0) return;
        SelectedIndex = Math.Clamp(_sel + (e.Delta > 0 ? -1 : 1), 0, _items.Count - 1);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_items.Count == 0) return;
        if (e.KeyCode == Keys.Left) { SelectedIndex = Math.Max(0, _sel - 1); e.Handled = true; }
        else if (e.KeyCode == Keys.Right) { SelectedIndex = Math.Min(_items.Count - 1, _sel + 1); e.Handled = true; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Ui.P.Card);

        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        int rad = Height / 2;
        Ui.FillRound(g, r, rad, Ui.P.ChipBg);
        if (_items.Count == 0) return;

        int n = _items.Count;
        double step = (Width - 5) / (double)n;
        if (step < 8) return;

        for (int i = 0; i < n; i++)
        {
            var cell = new Rectangle(
                r.X + 2 + (int)Math.Round(i * step), r.Y + 2,
                Math.Max(4, (int)Math.Round(step) - 2), r.Height - 4);
            bool on = i == _sel;
            if (on) Ui.GradientRound(g, cell, cell.Height / 2, Ui.Accent, Ui.Accent2);

            var font = on ? Ui.F(Font.SizeInPoints * 0.98f, FontStyle.Bold) : Font;
            TextRenderer.DrawText(g, _items[i], font, cell,
                on ? Color.White : Ui.Ink2,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }
}

/// <summary>胶囊下拉：显示当前值，点开是一张跟着主题走的菜单。</summary>
internal sealed class ChipDrop : Control
{
    private readonly List<string> _items = new();
    private int _sel;

    public event EventHandler? Changed;

    public ChipDrop(float pt = 8.8f)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = Ui.F(pt);
        Height = 34;
        Cursor = Cursors.Hand;
    }

    public int SelectedIndex
    {
        get => _sel;
        set
        {
            int v = _items.Count == 0 ? 0 : Math.Clamp(value, 0, _items.Count - 1);
            if (v == _sel) return;
            _sel = v;
            Invalidate();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public string SelectedText => _sel >= 0 && _sel < _items.Count ? _items[_sel] : "";

    public void SetItems(params string[] items)
    {
        _items.Clear();
        _items.AddRange(items);
        _sel = Math.Clamp(_sel, 0, Math.Max(0, _items.Count - 1));
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || _items.Count == 0) return;
        ContextMenuStrip menu = BuildMenu();
        menu.Show(this, new Point(0, Height + 4));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space or Keys.Down)
        {
            e.Handled = true;
            ContextMenuStrip menu = BuildMenu();
            menu.Show(this, new Point(0, Height + 4));
        }
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new FlatMenuRenderer(),
            ShowImageMargin = false,
            Font = Ui.F(9.2f),
            BackColor = Ui.P.Card,
            ForeColor = Ui.P.Ink,
            Padding = new Padding(4)
        };
        for (int i = 0; i < _items.Count; i++)
        {
            int idx = i;
            var mi = new ToolStripMenuItem(_items[i])
            {
                Checked = i == _sel,
                ForeColor = i == _sel ? Ui.Accent : Ui.P.Ink,
                BackColor = Ui.P.Card
            };
            mi.Click += (_, _) => SelectedIndex = idx;
            menu.Items.Add(mi);
        }
        return menu;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Ui.P.Card);

        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        int rad = Height / 2;
        Ui.FillRound(g, r, rad, Enabled ? Ui.P.Card : Ui.P.ChipBg);
        Ui.StrokeRound(g, r, rad, Ui.P.Line);

        int arrow = 12;
        var img = VectorIcons.Get("chevronDown", arrow, Enabled ? Ui.Ink3 : Ui.P.Line);
        g.DrawImage(img, Width - arrow - 14, (Height - arrow) / 2, arrow, arrow);

        var textRect = new Rectangle(14, 0, Math.Max(10, Width - arrow - 34), Height);
        TextRenderer.DrawText(g, SelectedText, Font, textRect,
            Enabled ? Ui.Ink : Ui.Ink3,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>菜单绘制：白底方角下拉菜单在深色界面里最难看，统一换成卡片色。</summary>
internal sealed class FlatMenuRenderer : ToolStripProfessionalRenderer
{
    public FlatMenuRenderer() : base(new Tbl()) { RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (!e.Item.Selected) e.TextColor = e.Item.ForeColor;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(2, 1, e.Item.Width - 5, e.Item.Height - 3);
        Ui.FillRound(g, r, 6, Ui.AccentSoft);
    }

    private sealed class Tbl : ProfessionalColorTable
    {
        public override Color MenuBorder => Ui.P.Line;
        public override Color MenuItemBorder => Ui.AccentLine;
        public override Color MenuItemSelected => Ui.P.AccentSoft;
        public override Color MenuItemSelectedGradientBegin => Ui.P.AccentSoft;
        public override Color MenuItemSelectedGradientEnd => Ui.P.AccentSoft;
        public override Color ToolStripDropDownBackground => Ui.P.Card;
        public override Color ImageMarginGradientBegin => Ui.P.Card;
        public override Color ImageMarginGradientMiddle => Ui.P.Card;
        public override Color ImageMarginGradientEnd => Ui.P.Card;
        public override Color CheckBackground => Ui.AccentSoft;
        public override Color CheckSelectedBackground => Ui.AccentSoft;
        public override Color CheckPressedBackground => Ui.AccentSoft;
        public override Color MenuStripGradientBegin => Ui.P.Card;
        public override Color MenuStripGradientEnd => Ui.P.Card;
        public override Color SeparatorDark => Ui.P.Line;
        public override Color SeparatorLight => Ui.P.Line2;
    }
}
