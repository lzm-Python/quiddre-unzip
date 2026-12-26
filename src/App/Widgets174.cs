using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Quiddre.Core;

namespace Quiddre.App;

// ===== 列表行数据 =====
internal sealed class Row
{
    public ArchiveItem? Item;
    public string? Dir;
    public bool IsDir => Item == null;
}

// ===== 身份区 =====
internal sealed class HeroPanel : Panel
{
    public readonly FlatButton Copy = new("复制清单", "copy", FlatButton.Kind.Soft, 108);
    public event EventHandler? CopyClick;

    private string _name = "", _badge = "", _fmt = "";
    private long _total, _inside;
    private int _files, _dirs;
    private bool _encrypted, _has;

    public HeroPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.P.Bg;
        Copy.Height = 32;
        Copy.Click += (_, _) => CopyClick?.Invoke(this, EventArgs.Empty);
    }

    public void Set(string name, string badge, string fmt, long total, int files, long inside, bool encrypted, int dirs)
    {
        _name = name; _badge = badge; _fmt = fmt; _total = total; _files = files;
        _inside = inside; _encrypted = encrypted; _dirs = dirs; _has = true;
        Copy.Visible = true;
        Visible = true;
        Invalidate();
    }

    public void Clear()
    {
        _has = false;
        Copy.Visible = false;
        Visible = false;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Copy.SetBounds(Width - 16 - Copy.Width, (Height - 32) / 2, Copy.Width, 32);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Ui.P.Bg);
        if (!_has) return;

        int x = 16, cy = Height / 2;
        var tile = new Rectangle(x, cy - 23, 46, 46);
        Ui.GradientRound(g, tile, 13, Ui.IsDark ? Color.FromArgb(0x2A, 0x27, 0x48) : Color.FromArgb(0xED, 0xEC, 0xFE),
            Ui.IsDark ? Color.FromArgb(0x23, 0x28, 0x38) : Color.FromArgb(0xF9, 0xF7, 0xFF));
        Ui.StrokeRound(g, tile, 13, Ui.AccentLine);
        using (var b = new SolidBrush(Ui.Accent))
        using (var f = Ui.F(8.5f, FontStyle.Bold))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(_badge, f, b, new RectangleF(tile.X, tile.Y + 1, tile.Width, tile.Height), fmt);

        int tx = tile.Right + 14;
        using (var b = new SolidBrush(Ui.Ink))
        using (var f = Ui.F(13.5f, FontStyle.Bold))
            g.DrawString(_name, f, b, new RectangleF(tx, cy - 26, Math.Max(80, Copy.Left - tx - 210), 24));

        int chipY = cy + 4, chipX = tx;
        var lockBg = _encrypted
            ? (Ui.IsDark ? Color.FromArgb(0x33, 0x29, 0x1F) : Color.FromArgb(0xFF, 0xF4, 0xE9))
            : Ui.P.ChipBg;
        var lockInk = _encrypted ? Ui.Warn : Ui.Ok;
        using (var f = Ui.F(8f))
        {
            chipX += Ui.Chip(g, chipX, chipY, _fmt, f, Ui.AccentSoft, Ui.Accent, 20, Ui.Accent) + 6;
            chipX += Ui.Chip(g, chipX, chipY, _encrypted ? "有密码" : "无密码", f,
                lockBg, lockInk, 20, lockInk) + 6;
            chipX += Ui.Chip(g, chipX, chipY, $"{Ui.Size(_inside)}", f, Ui.P.ChipBg, Ui.P.ChipInk, 20) + 6;
            chipX += Ui.Chip(g, chipX, chipY, $"{_files} 个文件", f, Ui.P.ChipBg, Ui.P.ChipInk, 20) + 6;
            if (_dirs > 0) Ui.Chip(g, chipX, chipY, $"{_dirs} 个文件夹", f, Ui.P.ChipBg, Ui.P.ChipInk, 20);
        }

        int rx = Copy.Left - 22;
        using (var f = Ui.F(13.5f, FontStyle.Bold))
        using (var b = new SolidBrush(Ui.Ink))
        {
            var txt = Ui.Size(_total);
            int w = TextRenderer.MeasureText(txt, f).Width;
            TextRenderer.DrawText(g, txt, f, new Rectangle(rx - w, cy - 21, w, 22), Ui.Ink, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        }
        using (var f = Ui.F(7.5f))
            TextRenderer.DrawText(g, "解压后", f, new Rectangle(rx - 80, cy + 2, 80, 16), Ui.Ink3, TextFormatFlags.Right | TextFormatFlags.NoPrefix);

        int rx2 = rx - 96;
        using (var f = Ui.F(13.5f, FontStyle.Bold))
        {
            var txt = _files.ToString();
            int w = TextRenderer.MeasureText(txt, f).Width;
            TextRenderer.DrawText(g, txt, f, new Rectangle(rx2 - w, cy - 21, w, 22), Ui.Ink, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        }
        using (var f = Ui.F(7.5f))
            TextRenderer.DrawText(g, "条目", f, new Rectangle(rx2 - 60, cy + 2, 60, 16), Ui.Ink3, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
    }
}

// ===== 目录树 =====
internal sealed class DirTree : Control
{
    public event EventHandler? ScopeChanged;
    public event EventHandler? NeedRepaint;

    public string Scope { get; private set; } = "";

    private readonly List<string> _dirs = new();
    private readonly Dictionary<string, int> _counts = new();
    private readonly HashSet<string> _collapsed = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Row> _rows = new();
    private int _scroll, _hot = -1;

    private const int HeaderH = 42, RowH = 30;

    private sealed class Row
    {
        public string Path = "";
        public int Depth;
        public bool Kids;
        public int Count;
    }

    public DirTree()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.P.Card;
        Font = Ui.F(9f);
    }

    public void Load(List<string> dirs, Dictionary<string, int> counts, string scope)
    {
        _dirs.Clear(); _dirs.AddRange(dirs);
        _counts.Clear();
        foreach (var kv in counts) _counts[kv.Key] = kv.Value;
        _collapsed.Clear();
        Scope = scope ?? "";
        _scroll = 0;
        BuildRows();
    }

    public void Clear()
    {
        _dirs.Clear(); _counts.Clear(); _collapsed.Clear(); _rows.Clear();
        Scope = ""; Invalidate();
    }

    public void SetScope(string path)
    {
        Scope = path ?? "";
        // 展开目标所在分支
        string p = Scope;
        while (p.Length > 0) { _collapsed.Remove(p); p = Parent(p); }
        BuildRows();
        BringIntoView();
        Invalidate();
        ScopeChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string Parent(string p)
    {
        string t = p.TrimEnd('/');
        int i = t.LastIndexOf('/');
        return i < 0 ? "" : t[..i];
    }

    private bool VisibleRow(string dir)
    {
        string p = Parent(dir);
        while (p.Length > 0)
        {
            if (_collapsed.Contains(p)) return false;
            p = Parent(p);
        }
        return true;
    }

    private void BuildRows(bool keepScroll = false)
    {
        if (!keepScroll) { }
        _rows.Clear();
        int rootCount = _counts.Where(kv => kv.Key.Length > 0 && Parent(kv.Key).Length == 0).Sum(kv => kv.Value) + (_counts.TryGetValue("", out var rf) ? rf : 0);
        _rows.Add(new Row { Path = "", Depth = 0, Kids = _dirs.Count > 0, Count = rootCount });
        foreach (var d in _dirs)
        {
            if (!VisibleRow(d)) continue;
            int depth = 1;
            string p = Parent(d);
            while (p.Length > 0) { depth++; p = Parent(p); }
            bool kids = _dirs.Any(x => x.Length > d.Length && x.StartsWith(d + "/", StringComparison.OrdinalIgnoreCase));
            _rows.Add(new Row { Path = d, Depth = depth, Kids = kids, Count = _counts.TryGetValue(d, out var n) ? n : 0 });
        }
        ClampScroll();
    }

    private int ContentH => HeaderH + _rows.Count * RowH + 8;

    private void ClampScroll()
    {
        int max = Math.Max(0, ContentH - Height);
        _scroll = Math.Clamp(_scroll, 0, max);
    }

    private void BringIntoView()
    {
        int idx = _rows.FindIndex(r => string.Equals(r.Path, Scope, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return;
        int top = idx * RowH, bottom = top + RowH;
        if (top - HeaderH < _scroll) _scroll = Math.Max(0, top - HeaderH);
        else if (bottom + HeaderH > _scroll + Height) _scroll = bottom + HeaderH - Height;
        ClampScroll();
    }

    private int RowAt(Point pt)
    {
        int y = pt.Y - HeaderH + _scroll;
        if (y < 0) return -1;
        int i = y / RowH;
        return i >= 0 && i < _rows.Count ? i : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int i = RowAt(e.Location);
        if (i != _hot) { _hot = i; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { _hot = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        _scroll -= e.Delta / 3;
        ClampScroll();
        Invalidate();
        base.OnMouseWheel(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        int i = RowAt(e.Location);
        if (i >= 0)
        {
            var r = _rows[i];
            int indent = 12 + r.Depth * 16;
            bool onChevron = r.Kids && e.X >= indent - 4 && e.X <= indent + 16;
            if (onChevron)
            {
                if (!_collapsed.Remove(r.Path)) _collapsed.Add(r.Path);
                BuildRows();
                Invalidate();
                NeedRepaint?.Invoke(this, EventArgs.Empty);
            }
            else SetScope(r.Path);
        }
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Ui.P.Card);

        using (var f = Ui.F(8.5f))
        {
            TextRenderer.DrawText(g, "目录", f, new Rectangle(14, 14, 60, 16), Ui.Ink3, TextFormatFlags.NoPrefix);
            string cnt = $"{_dirs.Count} 组";
            int w = TextRenderer.MeasureText(cnt, f).Width;
            TextRenderer.DrawText(g, cnt, f, new Rectangle(Width - 16 - w, 14, w, 16), Ui.Ink3, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        }

        var clip = new Rectangle(0, HeaderH, Width, Height - HeaderH);
        var old = g.Clip;
        g.SetClip(clip);

        for (int i = 0; i < _rows.Count; i++)
        {
            var r = _rows[i];
            int y = HeaderH - _scroll + i * RowH;
            if (y + RowH < HeaderH || y > Height) continue;

            var band = new Rectangle(8, y + 1, Width - 16, RowH - 2);
            bool on = string.Equals(r.Path, Scope, StringComparison.OrdinalIgnoreCase);
            if (on) Ui.GradientRound(g, band, 9, Ui.AccentSoft,
                Ui.IsDark ? Color.FromArgb(0x23, 0x2A, 0x3A) : Color.FromArgb(0xF6, 0xF3, 0xFF));
            else if (i == _hot) Ui.FillRound(g, band, 9, Ui.Hover);

            int indent = 12 + r.Depth * 16;
            if (r.Kids)
            {
                var chev = VectorIcons.Get(_collapsed.Contains(r.Path) ? "chevronRight" : "chevronDown", 11,
                    on ? Ui.Accent : Ui.Ink3);
                g.DrawImage(chev, indent - 2, y + (RowH - 11) / 2, 11, 11);
            }

            var icon = r.Path.Length == 0
                ? VectorIcons.Get("archive", 15, on ? Ui.Accent : Ui.Ink3)
                : VectorIcons.Get("folder", 15, on ? Ui.Accent : (Ui.IsDark ? Color.FromArgb(0xC9, 0xA4, 0x63) : VectorIcons.FolderColor));
            g.DrawImage(icon, indent + 16, y + (RowH - 15) / 2, 15, 15);

            string label = r.Path.Length == 0 ? "根目录" : Path.GetFileName(r.Path);
            using var f = Ui.F(9f, on ? FontStyle.Bold : FontStyle.Regular);
            var nr = new Rectangle(indent + 38, y, Width - indent - 38 - 46, RowH);
            TextRenderer.DrawText(g, label, f, nr, on ? Ui.Accent : Ui.Ink2,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string c = r.Count.ToString();
            using var fc = Ui.F(8f);
            int cw = TextRenderer.MeasureText(c, fc).Width;
            TextRenderer.DrawText(g, c, fc, new Rectangle(Width - 14 - cw, y, cw, RowH),
                on ? Ui.Accent : Ui.Ink3, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        g.Clip = old;
    }
}

// ===== 面包屑 =====
internal sealed class CrumbBar : Panel
{
    public event EventHandler? UpClick;

    public string Text = "";
    public string Root = "";
    public string CountText = "";
    public bool CanUp;

    private Rectangle _up = Rectangle.Empty;

    public CrumbBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Top;
        Height = 44;
        BackColor = Ui.P.Card;
        Font = Ui.F(8.5f);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Cursor = CanUp && _up.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        base.OnMouseMove(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (CanUp && _up.Contains(e.Location)) UpClick?.Invoke(this, EventArgs.Empty);
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Ui.P.Card);

        int x = 14;
        using (var f = Ui.F(8.5f))
        {
            if (Root.Length > 0)
            {
                int w = TextRenderer.MeasureText(Root, f).Width;
                TextRenderer.DrawText(g, Root, f, new Rectangle(x, 0, w + 2, Height), Ui.Ink3,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                x += w + 6;
                TextRenderer.DrawText(g, "/", f, new Rectangle(x, 0, 8, Height), Color.FromArgb(0xC5, 0xCA, 0xD4), TextFormatFlags.VerticalCenter);
                x += 10;
            }
            string scope = Text == "根目录" ? "根目录" : Text;
            int sw = TextRenderer.MeasureText(scope, f).Width;
            TextRenderer.DrawText(g, scope, f, new Rectangle(x, 0, Math.Min(sw + 4, Width - x - 150), Height), Ui.Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        int right = Width - 14;
        using (var f = Ui.F(8f))
        {
            int cw = TextRenderer.MeasureText(CountText, f).Width;
            TextRenderer.DrawText(g, CountText, f, new Rectangle(right - cw, 0, cw, Height), Ui.Ink3,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            right -= cw + 12;
        }

        if (CanUp)
        {
            int w = 58;
            _up = new Rectangle(right - w, (Height - 22) / 2, w, 22);
            Ui.FillRound(g, _up, 11, Ui.P.ChipBg);
            var img = VectorIcons.Get("chevronRight", 10, Ui.Ink2);
            g.DrawImage(img, _up.X + 8, _up.Y + 6, 10, 10);
            using var f = Ui.F(7.5f);
            TextRenderer.DrawText(g, "上级", f, new Rectangle(_up.X + 20, _up.Y, w - 24, 22), Ui.Ink2,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        else _up = Rectangle.Empty;

        using (var pen = new Pen(Ui.P.Line2))
            g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}

// ===== 预览 =====
internal sealed class PreviewPanel : Panel
{
    public event EventHandler<ArchiveItem>? ExtractClick;
    public event EventHandler<ArchiveItem>? OpenClick;

    private readonly PictureBox _pic = new();
    private readonly TextBox _txt = new();
    private readonly FlatButton _btnExtract = new("提取这个", null, FlatButton.Kind.Primary, 0);
    private readonly FlatButton _btnOpen = new("交给系统打开", null, FlatButton.Kind.Glass, 0);

    private ArchiveItem? _item;
    private byte[]? _bytes;
    private string? _error;
    private string _head = "", _note = "";
    private bool _image, _text, _hex, _folder;
    private int _multi;

    public PreviewPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.P.Card;
        Dock = DockStyle.Fill;

        _pic.SizeMode = PictureBoxSizeMode.Zoom;
        _pic.BackColor = Ui.P.Card;
        _pic.Visible = false;

        _txt.Multiline = true;
        _txt.ReadOnly = true;
        _txt.BorderStyle = BorderStyle.None;
        _txt.ScrollBars = ScrollBars.Vertical;
        _txt.BackColor = Ui.P.Card;
        _txt.ForeColor = Ui.Ink2;
        _txt.Font = new Font("Consolas", 8.5f);
        _txt.Visible = false;

        _btnExtract.Height = 34;
        _btnOpen.Height = 32;
        _btnExtract.Click += (_, _) => { if (_item != null) ExtractClick?.Invoke(this, _item); };
        _btnOpen.Click += (_, _) => { if (_item != null) OpenClick?.Invoke(this, _item); };

        Controls.Add(_pic);
        Controls.Add(_txt);
        Controls.Add(_btnExtract);
        Controls.Add(_btnOpen);
        ShowNothing();
    }

    private int ContentTop => 50;
    private int ContentH => Math.Max(120, Math.Min(268, Height - 340));

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutChildren();
    }

    private void LayoutChildren()
    {
        int innerW = Math.Max(80, Width - 28);
        var content = new Rectangle(14, ContentTop, innerW, ContentH);
        _pic.SetBounds(content.X + 8, content.Y + 8, content.Width - 16, content.Height - 16);
        _txt.SetBounds(content.X + 12, content.Y + 10, content.Width - 24, content.Height - 20);

        int bh = 34;
        int half = (innerW - 8) / 2;
        int by = content.Bottom + 12 + 26 + 28 + 4 * 22 + 8;
        _btnExtract.SetBounds(14, by, half, bh);
        _btnOpen.SetBounds(14 + half + 8, by, innerW - half - 8, bh);
    }

    public void ShowNothing()
    {
        _item = null; _bytes = null; _error = null; _multi = 0; _folder = false;
        _image = _text = _hex = false;
        _head = ""; _note = "";
        Apply();
    }

    public void ShowMulti(int n)
    {
        _item = null; _bytes = null; _multi = n; _folder = false;
        _image = _text = _hex = false;
        _head = ""; _note = $"已选中 {n} 项";
        Apply();
    }

    public void ShowFolder(string path, int count)
    {
        _item = null; _folder = true; _multi = 0; _bytes = null;
        _image = _text = _hex = false;
        _head = Path.GetFileName(path);
        _note = $"文件夹 · {count} 个文件";
        Apply();
    }

    public void ShowLoading(ArchiveItem item)
    {
        _item = item; _bytes = null; _error = null;
        _image = _text = _hex = false;
        _head = Path.GetFileName(item.Path);
        _note = "正在读取…";
        Apply();
    }

    public void ShowError(ArchiveItem item, string message)
    {
        _item = item; _error = message; _bytes = null;
        _image = _text = _hex = false;
        _head = Path.GetFileName(item.Path);
        _note = "读不出来：" + message;
        Apply();
    }

    public void Show(ArchiveItem item, byte[] bytes)
    {
        _item = item;
        _bytes = bytes;
        _error = null;
        _head = Path.GetFileName(item.Path);
        _image = _text = _hex = false;

        string ext = Path.GetExtension(item.Path).ToLowerInvariant();
        if (IsImage(ext))
        {
            try
            {
                using var ms = new MemoryStream(bytes);
                using var img = Image.FromStream(ms);
                _pic.Image?.Dispose();
                _pic.Image = new Bitmap(img);
                _image = true;
            }
            catch { _image = false; }
        }

        if (!_image && IsText(ext))
        {
            string s = Decode(bytes);
            if (s.Length > 60000) s = s[..60000] + "\n…（后面截断了）";
            _txt.Text = s;
            _text = true;
        }

        if (!_image && !_text)
        {
            _txt.Text = HexDump(bytes, 4096);
            _hex = true;
        }

        _note = _image ? $"{ext.TrimStart('.').ToUpperInvariant()} · {Ui.Size(bytes.Length)}" : "";
        Apply();
    }

    private void Apply()
    {
        _pic.Visible = _image;
        _txt.Visible = _text || _hex;
        _btnExtract.Visible = _btnOpen.Visible = _item != null && !_folder;
        _btnExtract.Enabled = _item != null && _bytes != null;
        _btnOpen.Enabled = _item != null && _bytes != null;
        _pic.BackColor = Ui.P.Card;
        _txt.BackColor = Ui.P.Card;
        _txt.ForeColor = Ui.IsDark ? Ui.P.Ink2 : Ui.P.Ink2;
        LayoutChildren();
        Invalidate();
    }

    private static bool IsImage(string ext) => ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".ico" or ".tif" or ".tiff";

    private static bool IsText(string ext) => ext is ".txt" or ".md" or ".json" or ".xml" or ".csv" or ".log" or ".ini"
        or ".yml" or ".yaml" or ".cs" or ".js" or ".py" or ".html" or ".css" or ".bat" or ".cmd" or ".sh"
        or ".properties" or ".conf" or ".cfg" or ".gradle" or ".java" or ".kt" or ".smali" or ".glsl" or ".hlsl";

    private static string Decode(byte[] bytes)
    {
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch
        {
            try { return Encoding.GetEncoding("GB18030").GetString(bytes); }
            catch { return Encoding.Default.GetString(bytes); }
        }
    }

    private static string HexDump(byte[] bytes, int limit)
    {
        var sb = new StringBuilder();
        int n = Math.Min(bytes.Length, limit);
        sb.AppendLine($"共 {bytes.Length:N0} 字节，下面显示前 {n:N0} 字节");
        sb.AppendLine();
        for (int i = 0; i < n; i += 16)
        {
            sb.Append(i.ToString("X6")).Append("  ");
            int max = Math.Min(16, n - i);
            for (int j = 0; j < 16; j++)
            {
                sb.Append(j < max ? bytes[i + j].ToString("X2") : "  ");
                sb.Append(j == 7 ? "  " : " ");
            }
            sb.Append(' ');
            for (int j = 0; j < max; j++)
            {
                byte b = bytes[i + j];
                sb.Append(b >= 32 && b < 127 ? (char)b : '.');
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Ui.P.Card);

        using (var f = Ui.F(8.5f))
        {
            TextRenderer.DrawText(g, "预览", f, new Rectangle(14, 14, 60, 16), Ui.Ink3, TextFormatFlags.NoPrefix);
            if (_note.Length > 0)
            {
                int w = TextRenderer.MeasureText(_note, f).Width;
                TextRenderer.DrawText(g, _note, f, new Rectangle(Width - 14 - w, 14, w, 16), Ui.Ink3,
                    TextFormatFlags.Right | TextFormatFlags.NoPrefix);
            }
        }
        using (var pen = new Pen(Ui.P.Line2))
            g.DrawLine(pen, 0, 41, Width, 41);

        var content = new Rectangle(14, ContentTop, Width - 28, ContentH);
        Ui.GradientRound(g, content, 12,
            Ui.IsDark ? Color.FromArgb(0x20, 0x24, 0x30) : Color.FromArgb(0xF8, 0xF7, 0xFF),
            Ui.IsDark ? Color.FromArgb(0x1B, 0x1F, 0x27) : Color.FromArgb(0xFF, 0xFB, 0xF7));
        Ui.StrokeRound(g, content, 12, Ui.P.Line2);

        if (_image)
        {
            // _pic 已由 LayoutChildren 排好
        }
        else if (_text || _hex)
        {
            // 文本框自己铺满内容区
        }
        else
        {
            var icon = VectorIcons.Get(_folder ? "folder" : "image", 44, Ui.IsDark ? Ui.Accent2 : Ui.Accent);
            int cx = content.X + (content.Width - 44) / 2, cy = content.Y + (content.Height - 44) / 2 - 6;
            g.DrawImage(icon, cx, cy, 44, 44);
            string msg = _multi > 0 ? $"已选 {_multi} 项" : (_error != null ? "读不出来" : (_head.Length > 0 ? "没有可预览的内容" : "选中一个文件看预览"));
            using var f = Ui.F(9f);
            TextRenderer.DrawText(g, msg, f, new Rectangle(content.X, cy + 54, content.Width, 20),
                _error != null ? Ui.Warn : Ui.Ink3, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        }

        if (_item == null) return;

        int y = content.Bottom + 12;
        using (var f = Ui.F(10f, FontStyle.Bold))
            TextRenderer.DrawText(g, _head, f, new Rectangle(14, y, Width - 28, 20), Ui.Ink,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        y += 26;

        using (var f = Ui.F(7.5f))
        {
            int x = 14;
            string extName = Path.GetExtension(_item.Path).TrimStart('.').ToUpperInvariant();
            if (extName.Length == 0) extName = "FILE";
            x += Ui.Chip(g, x, y, extName, f, Ui.P.ChipBg, Ui.P.ChipInk, 20) + 6;
            if (_error != null) Ui.Chip(g, x, y, "读取失败", f, Color.FromArgb(0x33, 0xFF, 0xF4, 0xE9), Ui.Warn, 20);
            else if (_bytes != null) Ui.Chip(g, x, y, _bytes.Length == _item.Size ? "完整" : "部分", f,
                Color.FromArgb(Ui.IsDark ? 0x17 : 0xED, Ui.IsDark ? 0x34 : 0xFB, Ui.IsDark ? 0x2A : 0xF5),
                Ui.Ok, 20);
        }
        y += 28;

        using (var f = Ui.F(7.5f))
        {
            var rows = new (string, string)[]
            {
                ("路径", Path.GetDirectoryName(_item.Path.Replace('/', '\\'))?.Replace('\\', '/') ?? "根目录"),
                ("大小", Ui.Size(_item.Size)),
                ("修改", _item.Modified?.ToString("yyyy-MM-dd HH:mm:ss") ?? "—"),
                ("加密", _item.Encrypted ? "是" : "否")
            };
            foreach (var (k, v) in rows)
            {
                TextRenderer.DrawText(g, k, f, new Rectangle(14, y, 46, 20), Ui.Ink3, TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, v, f, new Rectangle(62, y, Width - 76, 20), Ui.Ink2,
                    TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += 22;
            }
        }
    }
}

// ===== 空状态 =====
internal sealed class EmptyPanel : Panel
{
    private readonly FlatButton _open = new("选择文件", null, FlatButton.Kind.Primary, 116);
    private readonly FlatButton _create = new("新建压缩包", null, FlatButton.Kind.Glass, 126);

    public event EventHandler? OpenClick;
    public event EventHandler? CreateClick;

    private bool _hot;
    public bool Hot
    {
        get => _hot;
        set { if (_hot != value) { _hot = value; Invalidate(); } }
    }

    public EmptyPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.P.Bg;

        _open.Height = 38;
        _create.Height = 38;
        _open.Click += (_, _) => OpenClick?.Invoke(this, EventArgs.Empty);
        _create.Click += (_, _) => CreateClick?.Invoke(this, EventArgs.Empty);
        Controls.Add(_open);
        Controls.Add(_create);
        AllowDrop = true;
    }

    public void ThemeChanged()
    {
        _open.Invalidate();
        _create.Invalidate();
        Invalidate();
    }

        private Rectangle CardRect()
    {
        int cw = Math.Min(Math.Max(320, Width - 64), 760);
        int ch = Math.Min(Math.Max(300, Height - 64), 340);
        return new Rectangle((Width - cw) / 2, (Height - ch) / 2, cw, ch);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        var card = CardRect();
        int mid = card.X + card.Width / 2;
        int by = card.Y + 246;
        _open.SetBounds(mid - 125, by, 118, 38);
        _create.SetBounds(mid + 7, by, 126, 38);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Ui.P.Bg);

        var card = CardRect();
        Ui.SoftShadow(g, card, 18, 12);
        Ui.FillRound(g, card, 18, _hot
            ? (Ui.IsDark ? Color.FromArgb(0x24, 0x22, 0x34) : Color.FromArgb(0xFB, 0xFA, 0xFF))
            : Ui.P.Card);
        Ui.StrokeRound(g, card, 18, _hot ? Ui.Accent : Ui.P.Line);

        int cx = card.X + card.Width / 2;
        int ty = card.Y + 62;

        var tile = new Rectangle(cx - 33, ty, 66, 66);
        Ui.GradientRound(g, tile, 20,
            Ui.IsDark ? Color.FromArgb(0x2A, 0x27, 0x48) : Color.FromArgb(0xEF, 0xED, 0xFE),
            Ui.IsDark ? Color.FromArgb(0x26, 0x2B, 0x3C) : Color.FromArgb(0xFA, 0xF8, 0xFF));
        Ui.StrokeRound(g, tile, 20, Ui.AccentLine);
        var drop = VectorIcons.Get("drop", 28, Ui.Accent);
        g.DrawImage(drop, cx - 14, ty + 19, 28, 28);

        using (var f = Ui.F(15f, FontStyle.Bold))
            TextRenderer.DrawText(g, "把压缩包拖到这里", f, new Rectangle(card.X, ty + 80, card.Width, 26), Ui.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        using (var f = Ui.F(9f))
            TextRenderer.DrawText(g, "ZIP、7Z、RAR、QUP、TAR、ISO 等 50 多种格式；文件夹拖进来直接新建压缩包", f,
                new Rectangle(card.X + 20, ty + 112, card.Width - 40, 22), Ui.Ink3,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        string[] fmts = { "ZIP", "QUP", "7Z", "RAR", "TAR.GZ", "ISO", "APK", "+40" };
        using (var f = Ui.F(7.5f))
        {
            int total = 0;
            foreach (var s in fmts) total += TextRenderer.MeasureText(s, f).Width + 18 + 6;
            int x = cx - total / 2;
            int y = ty + 146;
            foreach (var s in fmts)
                x += Ui.Chip(g, x, y, s, f, Ui.P.ChipBg, Ui.P.ChipInk, 20) + 6;
        }
    }
}

// ===== 可预览图标的列表 =====
internal sealed class ArchiveList : ListView
{
    private int _hot = -1;

    public ArchiveList()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        DoubleBuffered = true;
        OwnerDraw = true;
        DrawColumnHeader += OnDrawHeader;
        DrawItem += OnDrawRow;
        MouseMove += (_, e) =>
        {
            var item = GetItemAt(e.X, e.Y);
            int idx = item?.Index ?? -1;
            if (idx != _hot) { _hot = idx; Invalidate(); }
        };
        MouseLeave += (_, _) => { _hot = -1; Invalidate(); };
    }

    private void OnDrawHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        var g = e.Graphics;
        using (var b = new SolidBrush(Ui.P.Card)) g.FillRectangle(b, new Rectangle(e.Bounds.X, e.Bounds.Y, Math.Max(e.Bounds.Width, ClientSize.Width - e.Bounds.X), e.Bounds.Height));
        using (var pen = new Pen(Ui.P.Line))
            g.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

        var textRect = new Rectangle(e.Bounds.X + 12, e.Bounds.Y, e.Bounds.Width - 16, e.Bounds.Height);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        if (e.ColumnIndex == 1) flags |= TextFormatFlags.Right;
        TextRenderer.DrawText(g, e.Header!.Text, Ui.F(7.5f), textRect, Ui.Ink3, flags);
    }

    private void OnDrawRow(object? sender, DrawListViewItemEventArgs e)
    {
        e.DrawDefault = false;
        var g = e.Graphics;
        var row = e.Item.Tag as Row;
        bool sel = e.Item.Selected;
        var bd = e.Bounds;
        var band = new Rectangle(bd.X + 6, bd.Y + 1, bd.Width - 12, bd.Height - 2);

        using (var b = new SolidBrush(Ui.P.Card)) g.FillRectangle(b, bd);
        if (sel)
            Ui.GradientRound(g, band, 9, Ui.AccentSoft, Ui.IsDark ? Color.FromArgb(0x23, 0x2A, 0x3A) : Color.FromArgb(0xF6, 0xF3, 0xFF));
        else if (e.ItemIndex == _hot)
            Ui.FillRound(g, band, 9, Ui.Hover);

        int c0 = Columns[0].Width;
        int indent = 12;
        int size = 20;

        var img = row?.IsDir == true
            ? VectorIcons.Get("folder", size, sel ? Ui.Accent : (Ui.IsDark ? Color.FromArgb(0xC9, 0xA4, 0x63) : VectorIcons.FolderColor))
            : (row?.Item != null ? Load(row.Item.Path, size) : VectorIcons.Get("file", size, VectorIcons.GrayColor));
        g.DrawImage(img, bd.X + indent, bd.Y + (bd.Height - size) / 2, size, size);

        string name = row?.IsDir == true
            ? Path.GetFileName((row.Dir ?? "").TrimEnd('/'))
            : (row?.Item != null ? Path.GetFileName(row.Item.Path.TrimEnd('/')) : e.Item.Text);

        var nr = new Rectangle(bd.X + indent + size + 9, bd.Y, Math.Max(10, c0 - indent - size - 26), bd.Height);
        TextRenderer.DrawText(g, name, Ui.F(9f, row?.IsDir == true ? FontStyle.Bold : FontStyle.Regular), nr,
            sel ? Ui.Accent : (row?.IsDir == true ? Ui.Ink : Ui.Ink2),
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (row == null || row.IsDir) return;

        Color dim = sel ? Ui.Accent : Ui.Ink3;
        int x1 = bd.X + c0;
        int x2 = x1 + Columns[1].Width;
        int x3 = x2 + Columns[2].Width;

        TextRenderer.DrawText(g, e.Item.SubItems[1].Text, Ui.F(8.2f),
            new Rectangle(x1, bd.Y, Columns[1].Width - 14, bd.Height), sel ? Ui.Accent : Ui.Ink2,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        TextRenderer.DrawText(g, e.Item.SubItems[2].Text, Ui.F(8.2f),
            new Rectangle(x2 + 6, bd.Y, Columns[2].Width - 12, bd.Height), dim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        if (e.Item.SubItems.Count > 3 && e.Item.SubItems[3].Text.Length > 0)
        {
            using (var f = Ui.F(7.5f))
            {
                var t = e.Item.SubItems[3].Text;
                int w = TextRenderer.MeasureText(t, f).Width + 14;
                var chip = new Rectangle(x3 + 6, bd.Y + (bd.Height - 19) / 2, w, 19);
                Ui.FillRound(g, chip, 9, Color.FromArgb(Ui.IsDark ? 0x33 : 0xFF, Ui.IsDark ? 0x29 : 0xF4, Ui.IsDark ? 0x1F : 0xE9));
                TextRenderer.DrawText(g, t, f, chip, Ui.Warn, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }

    private static readonly Dictionary<string, Image> TypeIcons = new();

    private static Image Load(string path, int size)
    {
        var (icon, color) = VectorIcons.ForFile(path);
        string key = icon + size + (Ui.IsDark ? "d" : "l");
        if (TypeIcons.TryGetValue(key, out var img)) return img;
        img = VectorIcons.Get(icon, size, color);
        TypeIcons[key] = img;
        return img;
    }
}

// ===== 状态栏 =====
internal sealed class StatusPanel : Panel
{
    public event EventHandler? CancelRequested;

    private string _current = "就绪 · 拖入压缩包，或点击「打开压缩包」";
    private int _percent;
    private bool _busy, _showCancel;
    private Rectangle _cancelRect;

    public StatusPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 40;
        BackColor = Ui.P.Foot;
        Cursor = Cursors.Default;
        Font = Ui.F(8.5f);
    }

    public string Current { get => _current; set { _current = value ?? ""; Invalidate(); } }
    public int Percent { get => _percent; set { _percent = Math.Clamp(value, 0, 100); Invalidate(); } }
    public string SpeedText = "";
    public string Remaining = "";

    public bool Busy { get => _busy; set { _busy = value; SpeedText = ""; Remaining = ""; Invalidate(); } }
    public bool ShowCancel { get => _showCancel; set { _showCancel = value; Invalidate(); } }

    public void Reset()
    {
        _busy = false; _percent = 0; SpeedText = ""; Remaining = ""; _showCancel = false;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Cursor = _showCancel && _cancelRect.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        base.OnMouseMove(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (_showCancel && _cancelRect.Contains(e.Location)) CancelRequested?.Invoke(this, EventArgs.Empty);
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Ui.P.Foot);
        using (var pen = new Pen(Ui.P.Line)) g.DrawLine(pen, 0, 0, Width, 0);

        int pad = 18;
        int right = Width - pad;
        int cy = Height / 2;

        if (_showCancel)
        {
            _cancelRect = new Rectangle(right - 46, cy - 11, 46, 22);
            Ui.FillRound(g, _cancelRect, 11, Ui.AccentSoft);
            TextRenderer.DrawText(g, "取消", Font, _cancelRect, Ui.Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            right -= 56;
        }
        else _cancelRect = Rectangle.Empty;

        if (!string.IsNullOrEmpty(Remaining))
        {
            var r = new Rectangle(right - 56, 0, 56, Height);
            TextRenderer.DrawText(g, Remaining, Font, r, Ui.Ink3, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            right -= 62;
        }

        if (_busy)
        {
            var pct = new Rectangle(right - 34, 0, 34, Height);
            TextRenderer.DrawText(g, _percent + "%", Font, pct, Ui.Ink2, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            right -= 42;

            int barW = 120;
            var track = new Rectangle(right - barW, cy - 3, barW, 6);
            Ui.FillRound(g, track, 3, Ui.P.Track);
            int w = (int)(barW * _percent / 100.0);
            if (w > 2) Ui.GradientRound(g, new Rectangle(track.X, track.Y, w, 6), 3, Ui.Accent, Ui.Accent2);
            right -= barW + 14;

            if (!string.IsNullOrEmpty(SpeedText))
            {
                var sp = new Rectangle(right - 84, 0, 84, Height);
                TextRenderer.DrawText(g, SpeedText, Font, sp, Ui.Ink3, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                right -= 90;
            }
        }

        TextRenderer.DrawText(g, _current, Font, new Rectangle(pad, 0, Math.Max(40, right - pad - 8), Height), Ui.Ink3,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (!_busy)
        {
            string ver = "v" + (typeof(StatusPanel).Assembly.GetName().Version?.ToString(3) ?? "");
            using var f = Ui.F(7.5f);
            int w = TextRenderer.MeasureText(ver, f).Width + 18;
            var chip = new Rectangle(Width - pad - w, cy - 10, w, 20);
            Ui.FillRound(g, chip, 10, Ui.IsDark ? Ui.P.ChipBg : Color.White);
            Ui.StrokeRound(g, chip, 10, Ui.P.Line);
            TextRenderer.DrawText(g, ver, f, chip, Ui.Ink3, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
