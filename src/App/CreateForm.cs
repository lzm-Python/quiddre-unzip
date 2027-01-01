using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using Quiddre.Core;

namespace Quiddre.App;

/// <summary>
/// 新建压缩包。1.7.5 起跟主窗口同一套语言：Bg 底、两张卡片、胶囊按钮与胶囊分段选择器，
/// 深浅色都跟主窗口走（Ui.P 在打开前已经由主窗口设好）。
/// </summary>
public sealed class CreateForm : Form
{
    private sealed class Item
    {
        public string Path = "";
        public bool IsDir;
        public long Size;
        public int Count;
        public bool Scanning;
        public string Note = "";
    }

    private readonly ListBox _list = new();
    private readonly Label _listEmpty = new();
    private readonly SegPicker _format = new();
    private readonly SegPicker _level = new();
    private readonly ChipDrop _volume = new();
    private readonly Field _pwd;
    private readonly Field _out = new();
    private readonly Label _hint = new();
    private readonly ThinBar _bar = new();
    private readonly FlatButton _start;
    private readonly FlatButton _cancel;

    private readonly Card _cardList = new();
    private readonly Card _cardOpt = new();
    private readonly Label _listTitle = new();
    private readonly Label _lblFmt = new();
    private readonly Label _lblLvl = new();
    private readonly Label _lblVol = new();
    private readonly Label _lblPwd = new();
    private readonly Label _lblOut = new();
    private readonly FlatButton _browse;
    private readonly FlatButton _btnFile;
    private readonly FlatButton _btnDir;
    private readonly FlatButton _btnDel;
    private readonly FlatButton _btnClear;

    private CancellationTokenSource? _cts;
    private bool _running;

    public string? ResultPath { get; private set; }

    /// <summary>给自动化验证用：Show 之后立刻按当前设置开压。</summary>
    internal bool AutoStart { get; set; }

    /// <summary>给自动化验证用：直接指定格式段（0 ZIP / 1 QUP / 2 TAR.GZ / 3 TAR / 4 GZ / 5 7Z）。</summary>
    internal int FmtIndex
    {
        get => _format.SelectedIndex;
        set => _format.SelectedIndex = value;
    }

    /// <summary>给自动化验证用：填密码。必须在 FmtIndex 之后设，否则会被 SyncCapability 清掉。</summary>
    internal string Pwd
    {
        set => _pwd.Box.Text = value ?? "";
    }

    /// <summary>给自动化验证用：分卷段（0 不分卷 / 1 100 MB / 2 700 MB / 3 1 GB / 4 2 GB / 5 4 GB）。</summary>
    internal int VolIndex
    {
        set => _volume.SelectedIndex = value;
    }

    public CreateForm() : this(null) { }

    public CreateForm(IEnumerable<string>? initial)
    {
        Text = "新建压缩包";
        Width = 720;
        Height = 764;
        MinimumSize = new Size(680, 700);
        StartPosition = FormStartPosition.CenterParent;
        Font = Ui.F(9.5f);
        BackColor = Ui.P.Bg;
        AllowDrop = true;
        KeyPreview = true;
        DoubleBuffered = true;
        Padding = new Padding(20, 0, 20, 0);

        // ===== 身份区 =====
        var head = new Panel { Dock = DockStyle.Top, Height = 100, BackColor = Ui.P.Bg };
        var title = new Label
        {
            Text = "新建压缩包",
            Font = Ui.F(15f, FontStyle.Bold),
            ForeColor = Ui.Ink,
            AutoSize = true,
            Location = new Point(2, 16)
        };
        var sub = new Label
        {
            Text = "文件夹会连目录结构一起打包，空文件夹也保留；也可以直接把文件拖进来",
            Font = Ui.F(8.8f),
            ForeColor = Ui.Ink3,
            AutoSize = true,
            Location = new Point(3, 50)
        };
        head.Controls.Add(title);
        head.Controls.Add(sub);

        // ===== 卡一：待压缩清单 =====
        _cardList.Dock = DockStyle.Fill;

        var listHead = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Ui.P.Card };
        _listTitle.Text = "待压缩清单";
        _listTitle.Font = Ui.F(11f, FontStyle.Bold);
        _listTitle.ForeColor = Ui.Ink;
        _listTitle.AutoSize = true;
        _listTitle.Location = new Point(14, 16);

        _btnFile = new FlatButton("添加文件", "addFile", FlatButton.Kind.Soft);
        _btnDir = new FlatButton("添加文件夹", "addFolder", FlatButton.Kind.Glass);
        _btnDel = new FlatButton("移除", null, FlatButton.Kind.Ghost, 66);
        _btnClear = new FlatButton("清空", null, FlatButton.Kind.Ghost, 66);
        foreach (var b in new Control[] { _btnFile, _btnDir, _btnDel, _btnClear })
        {
            b.Height = 32;
            listHead.Controls.Add(b);
        }
        listHead.Controls.Add(_listTitle);
        listHead.Resize += (_, _) => LayoutListHead();

        var listHost = new Panel { Dock = DockStyle.Fill, BackColor = Ui.P.Card, Padding = new Padding(12, 0, 12, 12) };
        _list.Dock = DockStyle.Fill;
        _list.BorderStyle = BorderStyle.None;
        _list.DrawMode = DrawMode.OwnerDrawFixed;
        _list.ItemHeight = 34;
        _list.SelectionMode = SelectionMode.MultiExtended;
        _list.IntegralHeight = false;
        _list.BackColor = Ui.P.Card;
        _list.ForeColor = Ui.P.Ink;
        _list.DrawItem += DrawListItem;
        _list.DoubleClick += (_, _) => PreviewSelected();
        _list.Visible = false;   // 空的时候让位给提示层，两者都 Dock=Fill 会互相压成 0 高
        listHost.Controls.Add(_list);

        _listEmpty.Dock = DockStyle.Fill;
        _listEmpty.Text = "把文件或文件夹拖进这个窗口，或用上面的按钮添加";
        _listEmpty.TextAlign = ContentAlignment.MiddleCenter;
        _listEmpty.BackColor = Ui.P.Card;
        _listEmpty.ForeColor = Ui.Ink3;
        _listEmpty.Font = Ui.F(9f);
        listHost.Controls.Add(_listEmpty);

        _cardList.Controls.Add(listHost);
        _cardList.Controls.Add(listHead);

        // ===== 卡二：输出设置 =====
        _cardOpt.Dock = DockStyle.Bottom;
        _cardOpt.Height = 172;

        _lblFmt.Text = "格式"; _lblLvl.Text = "级别"; _lblVol.Text = "分卷";
        _lblPwd.Text = "密码"; _lblOut.Text = "存到";
        foreach (var l in new[] { _lblFmt, _lblLvl, _lblVol, _lblPwd, _lblOut })
        {
            l.Font = Ui.F(8.8f);
            l.ForeColor = Ui.Ink2;
            l.AutoSize = false;
            l.Height = 34;
            l.TextAlign = ContentAlignment.MiddleLeft;
            _cardOpt.Controls.Add(l);
        }

        _format.SetItems("ZIP", "QUP", "TAR.GZ", "TAR", "GZ", "7Z");
        _format.SelectedIndex = 1;
        _level.SetItems("存储", "快速", "标准", "极限");
        _level.SelectedIndex = 2;
        _volume.SetItems("不分卷", "100 MB", "700 MB（CD）", "1 GB", "2 GB", "4 GB");
        _volume.SelectedIndex = 0;

        _pwd = new Field(false);
        _pwd.Box.PasswordChar = '●';
        _pwd.Box.PlaceholderText = "留空不加密";

        _browse = new FlatButton("浏览", null, FlatButton.Kind.Ghost, 76) { Height = 34 };
        _browse.Click += (_, _) => Browse();

        _cardOpt.Controls.AddRange(new Control[] { _format, _level, _volume, _pwd, _out, _browse });
        _cardOpt.Resize += (_, _) => LayoutOpt();

        // ===== 脚栏 =====
        var foot = new Panel { Dock = DockStyle.Bottom, Height = 68, BackColor = Ui.P.Foot };
        foot.Paint += (_, e) =>
        {
            using var pen = new Pen(Ui.P.Line);
            e.Graphics.DrawLine(pen, 0, 0, foot.Width, 0);
        };

        _hint.AutoSize = false;
        _hint.Font = Ui.F(8.5f);
        _hint.ForeColor = Ui.Ink3;

        _bar.Height = 4;
        _start = new FlatButton("开始压缩", null, FlatButton.Kind.Primary, 112) { Height = 34 };
        _cancel = new FlatButton("取消", null, FlatButton.Kind.Ghost, 76) { Height = 34 };
        foot.Controls.AddRange(new Control[] { _hint, _bar, _start, _cancel });
        foot.Resize += (_, _) => LayoutFoot();

        // 先加被填充的，再加固定边：Dock 是按 z 序反向占位的
        var fillWrap = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Ui.P.Bg,
            Padding = new Padding(0, 0, 0, 12)
        };
        fillWrap.Controls.Add(_cardList);
        Controls.Add(fillWrap);
        Controls.Add(_cardOpt);
        Controls.Add(foot);
        Controls.Add(head);

        LayoutListHead();
        LayoutOpt();
        LayoutFoot();

        _start.Click += (_, _) => Start();
        _cancel.Click += (_, _) =>
        {
            if (_running) { try { _cts?.Cancel(); } catch { } _hint.Text = "正在取消…"; }
            else DialogResult = DialogResult.Cancel;
        };
        _format.Changed += (_, _) => { SyncExtension(); SyncCapability(); };
        _volume.Changed += (_, _) => SyncHint();
        _btnFile.Click += (_, _) => AddFiles();
        _btnDir.Click += (_, _) => AddFolder();
        _btnDel.Click += (_, _) => RemoveSelected();
        _btnClear.Click += (_, _) => { _list.Items.Clear(); ResultPath = null; SyncHint(); };

        DragEnter += OnDragEnterAny;
        DragDrop += OnDragDropAny;

        Shown += (_, _) =>
        {
            ApplyNativeTheme();
            _list.Focus();
            if (AutoStart) BeginInvoke(Start);
        };

        if (initial != null) Add(initial);
        WireDrop(this);
        SyncHint();
    }

    // 卡片、清单、胶囊按钮这些子控件会盖住窗体，OLE 拖放命中子控件时窗体收不到 DragDrop，
    // 所以把同一个处理挂到整棵子控件树上，窗口里任何位置都能接住文件。
    private void WireDrop(Control root)
    {
        foreach (Control c in root.Controls)
        {
            // 输入框保持自己的文本拖放，不接管
            if (c is TextBoxBase) continue;
            c.AllowDrop = true;
            c.DragEnter += OnDragEnterAny;
            c.DragDrop += OnDragDropAny;
            WireDrop(c);
        }
    }

    private static void OnDragEnterAny(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
    }

    private void OnDragDropAny(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths) Add(paths);
        Activate();
    }

    private void LayoutListHead()
    {
        int right = _cardList.ClientSize.Width - 14;
        int y = 12;
        foreach (var b in new Control[] { _btnClear, _btnDel, _btnDir, _btnFile })
        {
            right -= b.Width;
            b.SetBounds(right, y, b.Width, 32);
            right -= 6;
        }
        int room = Math.Max(80, right - 14 - 24);
        _listTitle.SetBounds(14, 16, room, 24);
    }

    private void LayoutOpt()
    {
        int w = _cardOpt.ClientSize.Width;
        int right = w - 16;

        _lblFmt.SetBounds(14, 16, 40, 34);
        _format.SetBounds(58, 16, Math.Max(200, right - 58), 34);

        _lblLvl.SetBounds(14, 60, 40, 34);
        _level.SetBounds(58, 60, 220, 34);
        _lblVol.SetBounds(296, 60, 40, 34);
        _volume.SetBounds(332, 60, 148, 34);
        _lblPwd.SetBounds(486, 60, 40, 34);
        _pwd.SetBounds(530, 60, Math.Max(80, right - 530), 34);

        _lblOut.SetBounds(14, 104, 40, 34);
        int bw = 76;
        _browse.SetBounds(right - bw, 104, bw, 34);
        _out.SetBounds(58, 104, Math.Max(120, right - bw - 10 - 58), 34);
    }

    private void LayoutFoot()
    {
        var foot = _hint.Parent!;
        int w = foot.ClientSize.Width;
        const int gap = 8;
        int bx = w - 20 - _cancel.Width - gap - _start.Width;
        _start.SetBounds(bx, 8, _start.Width, 34);
        _cancel.SetBounds(w - 20 - _cancel.Width, 8, _cancel.Width, 34);
        _hint.SetBounds(2, 14, Math.Max(120, bx - 2 - 14), 20);
        _bar.SetBounds(2, 56, w - 24, 4);
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? sub, string? id);

    private void ApplyNativeTheme()
    {
        try
        {
            int on = Ui.IsDark ? 1 : 0;
            DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));
            if (_list.IsHandleCreated)
                SetWindowTheme(_list.Handle, Ui.IsDark ? "DarkMode_Explorer" : "Explorer", null);
        }
        catch { }
    }

    // ===== 添加 =====
    private void AddFiles()
    {
        using var dlg = new OpenFileDialog { Multiselect = true, Title = "选择文件" };
        if (dlg.ShowDialog(this) == DialogResult.OK) Add(dlg.FileNames);
    }

    private void AddFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "选一个文件夹，里面的东西会连目录一起打包",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) Add(new[] { dlg.SelectedPath });
    }

    private void Add(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (_list.Items.Cast<Item>().Any(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase))) continue;

            if (Directory.Exists(p))
            {
                var it = new Item { Path = p, IsDir = true, Scanning = true, Note = "正在统计…" };
                _list.Items.Add(it);
                Task.Run(() =>
                {
                    long size = 0;
                    int n = 0;
                    try
                    {
                        foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories))
                        {
                            n++;
                            try { size += new FileInfo(f).Length; } catch { }
                        }
                    }
                    catch { }
                    BeginInvoke(() =>
                    {
                        it.Scanning = false;
                        it.Size = size;
                        it.Count = n;
                        it.Note = $"共 {n:N0} 个文件 · {Ui.Size(size)}";
                        _list.Invalidate();
                        SyncHint();
                    });
                });
            }
            else if (File.Exists(p))
            {
                long size = 0;
                try { size = new FileInfo(p).Length; } catch { }
                _list.Items.Add(new Item { Path = p, Size = size, Note = Ui.Size(size) });
            }
        }

        if (_out.Box.Text.Trim().Length == 0)
        {
            string first = paths.FirstOrDefault() ?? "";
            if (first.Length > 0)
            {
                string dir = Directory.Exists(first) ? Path.GetDirectoryName(first.TrimEnd('\\'))! : Path.GetDirectoryName(first)!;
                string name = Directory.Exists(first) ? new DirectoryInfo(first.TrimEnd('\\')).Name : Path.GetFileNameWithoutExtension(first);
                _out.Box.Text = Path.Combine(dir, name + Extension());
            }
        }
        SyncHint();
    }

    private void RemoveSelected()
    {
        for (int i = _list.SelectedIndices.Count - 1; i >= 0; i--) _list.Items.RemoveAt(_list.SelectedIndices[i]);
        SyncHint();
    }

    private string Extension() => _format.SelectedIndex switch
    {
        1 => ".qup",
        2 => ".tar.gz",
        3 => ".tar",
        4 => ".gz",
        5 => ".7z",
        _ => ".zip"
    };

    /// <summary>只有 ZIP 和 7Z 走 7z 内核，能加密、能分卷。别的格式把这两项灰掉，别让人选了白选。</summary>
    private bool EngineWrite => _format.SelectedIndex == 0 || _format.SelectedIndex == 5;

    private void SyncCapability()
    {
        bool on = EngineWrite;
        _volume.Enabled = on;
        _pwd.Enabled = on;
        if (!on)
        {
            _volume.SelectedIndex = 0;
            _pwd.Box.Text = "";
        }
        _volume.Invalidate();
        _pwd.Invalidate();
        SyncHint();
    }

    private void SyncExtension()
    {
        string cur = _out.Box.Text.Trim();
        if (cur.Length == 0) return;
        string without = cur;
        foreach (var ext in new[] { ".qup", ".tar.gz", ".tar", ".gz", ".zip", ".7z" })
            if (cur.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) { without = cur[..^ext.Length]; break; }
        _out.Box.Text = without + Extension();
    }

    private void Browse()
    {
        string ext = Extension();
        using var dlg = new SaveFileDialog
        {
            Filter = $"压缩包|*{ext}",
            FileName = Path.GetFileName(_out.Box.Text.Trim().Length > 0 ? _out.Box.Text.Trim() : "新建压缩包" + ext)
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) _out.Box.Text = dlg.FileName;
    }

    private void PreviewSelected()
    {
        if (_list.SelectedItem is Item it && !it.IsDir)
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(it.Path) { UseShellExecute = true }); } catch { }
    }

    private void SyncHint()
    {
        bool empty = _list.Items.Count == 0;
        _list.Visible = !empty;
        _listEmpty.Visible = empty;
        if (_running) return;
        int n = _list.Items.Count;
        long size = _list.Items.Cast<Item>().Sum(i => i.Size);
        _hint.Text = n == 0
            ? "还没加东西。把文件或文件夹拖进这个窗口也行。"
            : $"{n} 项 · 共 {Ui.Size(size)}" +
              (EngineWrite
                  ? (_volume.SelectedIndex > 0 ? "，会切成 .001/.002 分卷" : "，密码留空就是不加密")
                  : "，这个格式不支持加密和分卷");
    }

    private void DrawListItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _list.Items.Count) return;
        var it = (Item)_list.Items[e.Index];
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool sel = (e.State & DrawItemState.Selected) != 0;

        var row = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 2, e.Bounds.Width - 8, e.Bounds.Height - 4);
        Ui.FillRound(g, row, 8, sel ? Ui.AccentSoft : Ui.P.Card);
        if (sel) Ui.FillRound(g, new Rectangle(row.X + 3, row.Y + 8, 3, row.Height - 16), 2, Ui.Accent);

        int size = 16;
        var img = it.IsDir
            ? VectorIcons.Get("folder", size, VectorIcons.FolderColor)
            : VectorIcons.Get(VectorIcons.ForFile(it.Path).Icon, size, VectorIcons.ForFile(it.Path).Color);
        g.DrawImage(img, row.X + 12, row.Y + (row.Height - size) / 2, size, size);

        int textX = row.X + 36;
        var nameRect = new Rectangle(textX, row.Y, Math.Max(60, row.Width - 300), row.Height);
        TextRenderer.DrawText(g, it.Path, Ui.F(9f), nameRect, sel ? Ui.Accent : Ui.Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var noteRect = new Rectangle(row.Right - 246, row.Y, 236, row.Height);
        TextRenderer.DrawText(g, it.Note, Ui.F(8.5f), noteRect, Ui.Ink3,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        using var pen = new Pen(Ui.P.Line2);
        g.DrawLine(pen, row.X + 10, e.Bounds.Bottom - 1, row.Right - 10, e.Bounds.Bottom - 1);
    }

    private void Start()
    {
        if (_running) return;
        if (_list.Items.Count == 0) { MessageBox.Show(this, "先添加要压缩的文件或文件夹。", "Quiddre Unzip"); return; }

        string outFile = _out.Box.Text.Trim();
        if (outFile.Length == 0) { MessageBox.Show(this, "先选择输出路径。", "Quiddre Unzip"); return; }

        OutFormat fmt = _format.SelectedIndex switch
        {
            1 => OutFormat.QuP,
            2 => OutFormat.TarGz,
            3 => OutFormat.Tar,
            4 => OutFormat.Gz,
            5 => OutFormat.SevenZip,
            _ => OutFormat.Zip
        };
        if (fmt == OutFormat.Gz && _list.Items.Count != 1)
        {
            MessageBox.Show(this, "GZ 只能压单个文件。", "Quiddre Unzip");
            return;
        }

        // 分卷 / 密码只有 ZIP、7Z 走得到，别的格式上面已经灰掉了
        CreateOptions? opts = null;
        if (EngineWrite)
        {
            long vol = _volume.SelectedIndex switch
            {
                1 => 100L * 1024 * 1024,
                2 => 700L * 1024 * 1024,
                3 => 1024L * 1024 * 1024,
                4 => 2L * 1024 * 1024 * 1024,
                5 => 4L * 1024 * 1024 * 1024,
                _ => 0L
            };
            string? pwd = _pwd.Box.Text.Length > 0 ? _pwd.Box.Text : null;
            if (pwd != null && pwd.Length < 4)
            {
                MessageBox.Show(this, "密码太短了，至少四个字符。", "Quiddre Unzip");
                return;
            }
            opts = new CreateOptions { Password = pwd, VolumeBytes = vol };
        }

        var paths = _list.Items.Cast<Item>().Select(i => i.Path).ToList();
        int level = Math.Max(0, _level.SelectedIndex);

        _running = true;
        _start.Enabled = false;
        _bar.Value = 0;
        _hint.Text = "正在压缩…";
        _cts = new CancellationTokenSource();

        var progress = new Progress<ProgressInfo>(p =>
        {
            _bar.Value = p.Percent;
            _hint.Text = string.IsNullOrEmpty(p.Current) ? $"{p.Percent}%" : $"{p.Percent}%   {p.Current}";
        });

        Task.Run(() =>
        {
            try
            {
                string made = Creator.Create(paths, outFile, fmt, level, progress, _cts.Token, opts);
                BeginInvoke(() =>
                {
                    _bar.Value = 100;
                    _running = false;
                    _cts = null;
                    // 分卷时真正生成的是 .001 那一卷，结果路径以实际文件为准
                    ResultPath = made;
                    if (File.Exists(made) && !string.Equals(made, outFile, StringComparison.OrdinalIgnoreCase))
                        _out.Box.Text = made;
                    DialogResult = DialogResult.OK;
                    Close();
                });
            }
            catch (OperationCanceledException)
            {
                BeginInvoke(() =>
                {
                    _running = false;
                    _cts = null;
                    _start.Enabled = true;
                    _bar.Value = 0;
                    try { if (File.Exists(outFile + ".qpart")) File.Delete(outFile + ".qpart"); } catch { }
                    SyncHint();
                });
            }
            catch (Exception ex)
            {
                BeginInvoke(() =>
                {
                    _running = false;
                    _cts = null;
                    _start.Enabled = true;
                    _bar.Value = 0;
                    _hint.Text = "失败";
                    MessageBox.Show(this, ex.Message, "压缩失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    SyncHint();
                });
            }
        });
    }
}
