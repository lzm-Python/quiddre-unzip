using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using Quiddre.Core;

namespace Quiddre.App;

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
    private readonly ComboBox _format = new();
    private readonly ComboBox _level = new();
    private readonly ComboBox _volume = new();
    private readonly TextBox _pwd = new();
    private readonly Field _out = new();
    private readonly Label _hint = new();
    private readonly ThinBar _bar = new();
    private readonly FlatButton _start;
    private readonly FlatButton _cancel;

    private CancellationTokenSource? _cts;
    private bool _running;

    public string? ResultPath { get; private set; }

    public CreateForm() : this(null) { }

    public CreateForm(IEnumerable<string>? initial)
    {
        Text = "新建压缩包";
        Width = 660;
        Height = 640;
        MinimumSize = new Size(600, 560);
        StartPosition = FormStartPosition.CenterParent;
        Font = Ui.F(9.5f);
        BackColor = Color.White;
        AllowDrop = true;

        // ===== 顶部标题 =====
        var head = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Color.White };
        var title = new Label
        {
            Text = "新建压缩包",
            Font = Ui.F(12f, FontStyle.Bold),
            ForeColor = Ui.Ink,
            AutoSize = true,
            Location = new Point(18, 14)
        };
        var sub = new Label
        {
            Text = "文件夹会连目录结构一起打包，空文件夹也保留",
            Font = Ui.F(8.8f),
            ForeColor = Ui.Ink3,
            AutoSize = true,
            Location = new Point(19, 38)
        };
        head.Controls.Add(title);
        head.Controls.Add(sub);

        // ===== 工具条 =====
        var tools = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Color.White, Padding = new Padding(14, 4, 14, 0) };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
            BackColor = Color.White,
            AutoSize = false
        };
        var btnFile = new FlatButton("添加文件", "addFile", FlatButton.Kind.Ghost);
        var btnDir = new FlatButton("添加文件夹", "addFolder", FlatButton.Kind.Ghost);
        var btnDel = new FlatButton("移除", null, FlatButton.Kind.Ghost, 62);
        var btnClear = new FlatButton("清空", null, FlatButton.Kind.Ghost, 62);
        btnFile.Margin = new Padding(0, 0, 4, 0);
        btnDir.Margin = new Padding(0, 0, 12, 0);
        btnDel.Margin = new Padding(0, 0, 4, 0);
        flow.Controls.Add(btnFile);
        flow.Controls.Add(btnDir);
        flow.Controls.Add(btnDel);
        flow.Controls.Add(btnClear);
        tools.Controls.Add(flow);

        // ===== 列表 =====
        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 2, 18, 8), BackColor = Color.White };
        var listBox = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        listBox.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Ui.StrokeRound(e.Graphics, new Rectangle(0, 0, listBox.Width - 1, listBox.Height - 1), 9, Ui.Line);
        };

        _list.Dock = DockStyle.Fill;
        _list.BorderStyle = BorderStyle.None;
        _list.DrawMode = DrawMode.OwnerDrawFixed;
        _list.ItemHeight = 32;
        _list.SelectionMode = SelectionMode.MultiExtended;
        _list.IntegralHeight = false;
        _list.BackColor = Color.White;
        _list.Margin = new Padding(0);
        _list.DrawItem += DrawListItem;
        _list.DoubleClick += (_, _) => PreviewSelected();

        var pad = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1) };
        pad.Controls.Add(_list);
        listBox.Controls.Add(pad);
        listHost.Controls.Add(listBox);

        // ===== 选项区 =====
        var opt = new Panel { Dock = DockStyle.Bottom, Height = 178, BackColor = Color.White, Padding = new Padding(18, 0, 18, 0) };
        var lFmt = new Label { Text = "格式", Font = Ui.F(8.8f), ForeColor = Ui.Ink2, AutoSize = true, Location = new Point(19, 10) };
        _format.DropDownStyle = ComboBoxStyle.DropDownList;
        _format.FlatStyle = FlatStyle.Flat;
        _format.Font = Ui.F(9.3f);
        _format.Items.AddRange(new object[] { "ZIP（兼容优先）", "QUP（自家格式，更小）", "TAR.GZ（Linux）", "TAR（不压缩）", "GZ（单文件）", "7Z（更小，可加密）" });
        _format.SelectedIndex = 1;
        _format.SetBounds(66, 4, 210, 26);

        var lLvl = new Label { Text = "级别", Font = Ui.F(8.8f), ForeColor = Ui.Ink2, AutoSize = true, Location = new Point(300, 10) };
        _level.DropDownStyle = ComboBoxStyle.DropDownList;
        _level.FlatStyle = FlatStyle.Flat;
        _level.Font = Ui.F(9.3f);
        _level.Items.AddRange(new object[] { "仅存储（最快）", "快速", "标准", "极限（最小）" });
        _level.SelectedIndex = 2;
        _level.SetBounds(346, 4, 200, 26);

        var lOut = new Label { Text = "存到", Font = Ui.F(8.8f), ForeColor = Ui.Ink2, AutoSize = true, Location = new Point(19, 50) };
        _out.SetBounds(66, 44, 300, 34);
        _out.Anchor = AnchorStyles.Left | AnchorStyles.Top;
        var browse = new FlatButton("浏览", null, FlatButton.Kind.Ghost, 72) { Height = 34 };
        browse.Anchor = AnchorStyles.Left | AnchorStyles.Top;
        browse.Click += (_, _) => Browse();

        // 分卷 + 密码：只有 ZIP 和 7Z 能选，别的格式这两项会自己灰掉
        var lVol = new Label { Text = "分卷", Font = Ui.F(8.8f), ForeColor = Ui.Ink2, AutoSize = true, Location = new Point(19, 92) };
        _volume.DropDownStyle = ComboBoxStyle.DropDownList;
        _volume.FlatStyle = FlatStyle.Flat;
        _volume.Font = Ui.F(9.3f);
        _volume.Items.AddRange(new object[] { "不分卷", "100 MB", "700 MB（CD）", "1 GB", "2 GB", "4 GB" });
        _volume.SelectedIndex = 0;
        _volume.SetBounds(66, 86, 210, 26);

        var lPwd = new Label { Text = "密码", Font = Ui.F(8.8f), ForeColor = Ui.Ink2, AutoSize = true, Location = new Point(300, 92) };
        _pwd.Font = Ui.F(9.3f);
        _pwd.BorderStyle = BorderStyle.FixedSingle;
        _pwd.PasswordChar = '●';
        _pwd.SetBounds(346, 86, 200, 26);
        var pwdTip = new Label
        {
            Text = "留空不加密",
            Font = Ui.F(8f),
            ForeColor = Ui.Ink3,
            AutoSize = true,
            Location = new Point(552, 92)
        };

        _hint.AutoSize = false;
        _hint.Font = Ui.F(8.5f);
        _hint.ForeColor = Ui.Ink3;
        _hint.SetBounds(19, 120, 600, 50);
        _hint.Anchor = AnchorStyles.Left | AnchorStyles.Top;

        opt.Controls.AddRange(new Control[] { lFmt, _format, lLvl, _level, lOut, _out, browse, lVol, _volume, lPwd, _pwd, pwdTip, _hint });

        // 选项区宽度以容器实际宽度为准：直接用窗体宽度算出来的值会差一圈，
        // 表现就是"存到"那一行跑到窗口外面去（浏览按钮被挤出可视区）。
        void LayoutRow()
        {
            int right = opt.ClientSize.Width - 18;
            browse.SetBounds(right - 72, 44, 72, 34);
            _out.SetBounds(66, 44, Math.Max(160, browse.Left - 12 - 66), 34);
            _hint.SetBounds(19, 120, Math.Max(200, right - 19), 50);
            pwdTip.Left = Math.Min(pwdTip.Left, right - pwdTip.Width);
        }
        opt.SizeChanged += (_, _) => LayoutRow();
        LayoutRow();

        // ===== 底部 =====
        var foot = new Panel { Dock = DockStyle.Bottom, Height = 62, BackColor = Ui.Soft };
        foot.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Ui.Line);
            e.Graphics.DrawLine(pen, 0, 0, foot.Width, 0);
            Ui.FillRound(e.Graphics, new Rectangle(18, 48, foot.Width - 36, 4), 2, Color.FromArgb(0xE4, 0xE6, 0xEA));
        };

        _bar.SetBounds(18, 48, Width - 36, 4);
        _bar.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        // 不要设 Color.Transparent：这个进度条是自己画的，OnPaint 里已经用父容器的底色清过一遍

        _start = new FlatButton("开始压缩", null, FlatButton.Kind.Primary, 104) { Height = 34 };
        _start.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _start.SetBounds(Width - 168, 8, 104, 34);
        _cancel = new FlatButton("取消", null, FlatButton.Kind.Ghost, 72) { Height = 34 };
        _cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _cancel.SetBounds(Width - 68, 8, 72, 34);

        foot.Controls.AddRange(new Control[] { _bar, _start, _cancel });

        Controls.Add(listHost);
        Controls.Add(tools);
        Controls.Add(head);
        Controls.Add(opt);
        Controls.Add(foot);

        _start.Click += (_, _) => Start();
        _cancel.Click += (_, _) =>
        {
            if (_running) { try { _cts?.Cancel(); } catch { } _hint.Text = "正在取消…"; }
            else DialogResult = DialogResult.Cancel;
        };
        _format.SelectedIndexChanged += (_, _) => { SyncExtension(); SyncCapability(); };
        btnFile.Click += (_, _) => AddFiles();
        btnDir.Click += (_, _) => AddFolder();
        btnDel.Click += (_, _) => RemoveSelected();
        btnClear.Click += (_, _) => { _list.Items.Clear(); ResultPath = null; SyncHint(); };

        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths) Add(paths);
        };

        if (initial != null) Add(initial);
        SyncHint();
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
            _pwd.Text = "";
        }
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
        if (_running) return;
        int n = _list.Items.Count;
        long size = _list.Items.Cast<Item>().Sum(i => i.Size);
        _hint.Text = n == 0
            ? "还没加东西。把文件或文件夹拖进这个窗口也行。"
            : $"{n} 项 · 共 {Ui.Size(size)}" +
              (EngineWrite ? "，密码留空就是不加密，选分卷会切成 .001/.002" : "，这个格式不支持加密和分卷");
    }

    private void DrawListItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _list.Items.Count) return;
        var it = (Item)_list.Items[e.Index];
        var g = e.Graphics;
        bool sel = (e.State & DrawItemState.Selected) != 0;

        using (var b = new SolidBrush(sel ? Ui.AccentSoft : Color.White)) g.FillRectangle(b, e.Bounds);

        int size = 16;
        var img = it.IsDir
            ? VectorIcons.Get("folder", size, VectorIcons.FolderColor)
            : VectorIcons.Get(VectorIcons.ForFile(it.Path).Icon, size, VectorIcons.ForFile(it.Path).Color);
        g.DrawImage(img, e.Bounds.X + 12, e.Bounds.Y + (e.Bounds.Height - size) / 2, size, size);

        int textX = e.Bounds.X + 36;
        string name = it.IsDir ? it.Path : it.Path;
        var nameRect = new Rectangle(textX, e.Bounds.Y, Math.Max(60, e.Bounds.Width - 300), e.Bounds.Height);
        TextRenderer.DrawText(g, name, Ui.F(9f), nameRect, sel ? Ui.Accent : Ui.Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var noteRect = new Rectangle(e.Bounds.Right - 250, e.Bounds.Y, 238, e.Bounds.Height);
        TextRenderer.DrawText(g, it.Note, Ui.F(8.5f), noteRect, Ui.Ink3,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        using (var pen = new Pen(Color.FromArgb(0xF5, 0xF6, 0xF8)))
            g.DrawLine(pen, e.Bounds.X + 8, e.Bounds.Bottom - 1, e.Bounds.Right - 8, e.Bounds.Bottom - 1);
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
            string? pwd = _pwd.Text.Length > 0 ? _pwd.Text : null;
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
