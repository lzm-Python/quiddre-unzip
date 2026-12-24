using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using Quiddre.Core;
using Quiddre.Core.Formats;

namespace Quiddre.App;

public sealed class MainForm : Form
{
    private readonly Panel _bar = new();
    private readonly Panel _stage = new();
    private EmptyPanel _empty = null!;
    private Panel _listWrap = new();
    private TableLayoutPanel _grid = null!;
    private readonly Panel _info = new();
    private readonly Label _badge = new();
    private readonly Label _fname = new();
    private readonly Label _meta = new();
    private readonly Label _count = new();
    private readonly ArchiveList _list = new();
    private StatusPanel _status = null!;

    private FlatButton _btnOpen, _btnAll, _btnSel, _btnNew, _btnApk, _btnIcons, _btnAbout;

    private IArchiveSource? _source;
    private string? _currentPath;
    private CancellationTokenSource? _cts;
    private ExtractReport? _lastReport;

    private long _lastDone;
    private long _lastTick;
    private double _speed;
    private string _badgeText = "";

    public MainForm() : this(Array.Empty<string>()) { }

    public MainForm(string[] args)
    {
        Text = "Quiddre Unzip";
        Width = 1040;
        Height = 700;
        MinimumSize = new Size(860, 580);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        Font = Ui.F(9.5f);
        AllowDrop = true;
        KeyPreview = true;

        BuildBar();
        BuildStage();
        BuildStatus();
        Compose();

        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) => OnDropped(e.Data);

        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.O) Open_Click(null, EventArgs.Empty);
            else if (e.Control && e.KeyCode == Keys.N) CreateNew();
        };

        Shown += (_, _) =>
        {
            if (args.Length > 0 && File.Exists(args[0])) OpenArchive(args[0]);
        };
    }

    /// <summary>三行根布局：工具栏 / 内容 / 状态栏，避免 Dock 叠放顺序问题。</summary>
    private void Compose()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.White,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));

        _bar.Dock = DockStyle.Fill;
        _stage.Dock = DockStyle.Fill;
        _status.Dock = DockStyle.Fill;
        root.Controls.Add(_bar, 0, 0);
        root.Controls.Add(_stage, 0, 1);
        root.Controls.Add(_status, 0, 2);
        Controls.Add(root);
    }

    // ===== 顶栏 =====
    private void BuildBar()
    {
        _bar.Dock = DockStyle.Top;
        _bar.Height = 58;
        _bar.BackColor = Color.White;
        _bar.Paint += (_, e) =>
        {
            using var pen = new Pen(Ui.Line2);
            e.Graphics.DrawLine(pen, 0, _bar.Height - 1, _bar.Width, _bar.Height - 1);
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = Color.White,
            Padding = new Padding(12, 12, 0, 0)
        };

        _btnOpen = new FlatButton("打开压缩包", "open", FlatButton.Kind.Primary);
        _btnAll = new FlatButton("解压全部", "extractAll");
        _btnSel = new FlatButton("解压选中", "extractSel");
        _btnNew = new FlatButton("新建压缩包", "create", FlatButton.Kind.Soft);
        _btnApk = new FlatButton("APK 信息", "apk");
        _btnIcons = new FlatButton("关联图标");

        _btnOpen.Click += Open_Click;
        _btnAll.Click += (_, _) => Extract(false);
        _btnSel.Click += (_, _) => Extract(true);
        _btnNew.Click += (_, _) => CreateNew();
        _btnApk.Click += (_, _) => ShowApk();
        _btnIcons.Click += (_, _) => ApplyFileIcons();

        foreach (var b in new[] { _btnOpen, _btnAll, _btnSel })
        {
            b.Margin = new Padding(0, 0, 4, 0);
            flow.Controls.Add(b);
        }
        flow.Controls.Add(new Panel { Width = 9, Height = 34, BackColor = Color.White, Margin = new Padding(0) });
        _btnNew.Margin = new Padding(0, 0, 4, 0);
        flow.Controls.Add(_btnNew);
        _btnApk.Margin = new Padding(0, 0, 4, 0);
        flow.Controls.Add(_btnApk);
        _btnIcons.Margin = new Padding(0, 0, 4, 0);
        flow.Controls.Add(_btnIcons);

        _btnAbout = new FlatButton("关于", "about");
        _btnAbout.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _btnAbout.Left = _bar.Width - _btnAbout.Width - 12;
        _btnAbout.Top = 12;
        _btnAbout.Click += (_, _) => ShowAbout();
        _bar.Resize += (_, _) => _btnAbout.Left = _bar.Width - _btnAbout.Width - 12;

        _bar.Controls.Add(flow);
        _bar.Controls.Add(_btnAbout);
        SetButtons(false);
    }

    private void SetButtons(bool hasArchive)
    {
        _btnAll.Enabled = hasArchive;
        _btnSel.Enabled = hasArchive;
        _btnApk.Enabled = hasArchive;
    }

    // ===== 内容区 =====
    private void BuildStage()
    {
        _stage.Dock = DockStyle.Fill;
        _stage.BackColor = Color.White;

        _empty = new EmptyPanel { Dock = DockStyle.Fill };
        _empty.OpenClick += (_, _) => Open_Click(null, EventArgs.Empty);
        _empty.CreateClick += (_, _) => CreateNew();
        _empty.AllowDrop = true;
        _empty.DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) { e.Effect = DragDropEffects.Copy; _empty.Hot = true; } };
        _empty.DragLeave += (_, _) => _empty.Hot = false;
        _empty.DragDrop += (_, e) => { _empty.Hot = false; OnDropped(e.Data); };

        _listWrap.Dock = DockStyle.Fill;
        _listWrap.Visible = false;
        _listWrap.BackColor = Color.White;

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.White,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        _listWrap.Controls.Add(grid);
        _grid = grid;

        BuildInfo();
        BuildList();

        _stage.Controls.Add(_listWrap);
        _stage.Controls.Add(_empty);
    }

    private void BuildInfo()
    {
        _info.Dock = DockStyle.Fill;
        _info.Height = 54;
        _info.BackColor = Ui.Soft;
        _info.Paint += (_, e) =>
        {
            using var pen = new Pen(Ui.Line);
            e.Graphics.DrawLine(pen, 0, _info.Height - 1, _info.Width, _info.Height - 1);
        };

        _badge.AutoSize = false;
        _badge.Size = new Size(48, 20);
        _badge.Location = new Point(16, 17);
        _badge.TextAlign = ContentAlignment.MiddleCenter;
        _badge.Font = Ui.F(8f, FontStyle.Bold);
        _badge.ForeColor = Ui.Accent;
        _badge.BackColor = Color.Transparent;
        _badge.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Ui.FillRound(e.Graphics, new Rectangle(0, 0, _badge.Width - 1, _badge.Height - 1), 5, Ui.AccentSoft);
            Ui.StrokeRound(e.Graphics, new Rectangle(0, 0, _badge.Width - 1, _badge.Height - 1), 5, Ui.AccentLine);
            TextRenderer.DrawText(e.Graphics, _badgeText, _badge.Font, _badge.ClientRectangle, Ui.Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };

        _fname.AutoSize = true;
        _fname.Font = Ui.F(10f, FontStyle.Bold);
        _fname.ForeColor = Ui.Ink;
        _fname.Location = new Point(74, 8);

        _meta.AutoSize = true;
        _meta.Font = Ui.F(8.5f);
        _meta.ForeColor = Ui.Ink3;
        _meta.Location = new Point(75, 29);

        _count.AutoSize = false;
        _count.Width = 160;
        _count.Height = 20;
        _count.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _count.TextAlign = ContentAlignment.MiddleRight;
        _count.Font = Ui.F(8.5f);
        _count.ForeColor = Ui.Ink3;
        _count.Location = new Point(_info.Width - 176, 17);

        _info.Controls.AddRange(new Control[] { _badge, _fname, _meta, _count });
    }

    private void BuildList()
    {
        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HideSelection = false;
        _list.BorderStyle = BorderStyle.None;
        _list.OwnerDraw = true;
        _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _list.MultiSelect = true;
        _list.BackColor = Color.White;

        _list.Columns.Add("名称", 560);
        _list.Columns.Add("大小", 110, HorizontalAlignment.Right);
        _list.Columns.Add("修改时间", 150, HorizontalAlignment.Left);
        _list.Columns.Add("状态", 62, HorizontalAlignment.Left);

        // 用小图标列表把行高压到 30
        var spacer = new ImageList { ImageSize = new Size(1, 30) };
        _list.SmallImageList = spacer;

        _list.Resize += (_, _) => LayoutColumns();
        _list.DoubleClick += (_, _) => OpenSelectedEntry();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { OpenSelectedEntry(); e.Handled = true; } };

        _list.Dock = DockStyle.Fill;
        _grid.Controls.Add(_list, 0, 1);
        _grid.Controls.Add(_info, 0, 0);
    }

    private void LayoutColumns()
    {
        int fixedW = 110 + 150 + 62;
        _list.Columns[0].Width = Math.Max(200, _list.ClientSize.Width - fixedW - 24);
    }

    // ===== 状态栏 =====
    private void BuildStatus()
    {
        _status = new StatusPanel { Dock = DockStyle.Bottom };
        _status.CancelRequested += (_, _) =>
        {
            try { _cts?.Cancel(); } catch { }
            _status.Current = "正在取消…";
        };
    }

    // ===== 拖放 =====
    private void OnDropped(IDataObject? data)
    {
        if (data?.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;

        if (files.Length > 1 || Directory.Exists(files[0]))
        {
            CreateNew(files);
            return;
        }

        var fmt = FormatDb.Resolve(files[0]);
        if (fmt.Kind != ReaderKind.Unsupported)
        {
            OpenArchive(files[0]);
            return;
        }

        var r = MessageBox.Show(this,
            $"“{Path.GetFileName(files[0])}”不是压缩包。\n\n要把它压起来吗？",
            "Quiddre Unzip", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (r == DialogResult.Yes) CreateNew(files);
    }

    // ===== 打开 =====
    private void Open_Click(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Title = "打开压缩包",
            Filter = "所有支持的格式|" + string.Join(";", FormatDb.ReadableExts().Select(x => "*" + x)) +
                     ";*.exe;*.pak;*.unity3d;*.unityweb;*.assetbundle;*.bundle;*.001;*.r00;*.z01;*.part1.rar" +
                     "|所有文件|*.*"
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) OpenArchive(dlg.FileName);
    }

    private void OpenArchive(string path)
    {
        try
        {
            CloseSource();
            _status.Current = "正在读取…";
            _source = OpenWithPassword(path, null);
            _currentPath = path;

            Text = $"{Path.GetFileName(path)}  —  Quiddre Unzip";
            _empty.Visible = false;
            _listWrap.Visible = true;
            Populate();

            int files = _source.Items.Count(i => !i.IsDirectory);
            long total = _source.Items.Where(i => !i.IsDirectory).Sum(i => i.Size);
            _badgeText = BadgeOf(path);
            _badge.Invalidate();
            _fname.Text = Path.GetFileName(path);
            _meta.Text = $"{_source.FormatName} · {Ui.Size(total)} · {files} 个文件";
            _count.Text = _source.Items.Count(i => i.IsDirectory) > 0
                ? $"{_source.Items.Count(i => i.IsDirectory)} 个文件夹"
                : "";
            _status.Current = "就绪";
            SetButtons(true);

        }
        catch (Exception ex)
        {
            if (ex is PasswordRequiredException) return;
            _status.Current = "打开失败";

            // 缺 Oodle 库不是“包坏了”，先把补库这一步摆在前面
            if (OfferOodle(ex.Message))
            {
                OpenArchive(path);
                return;
            }

            string title = ex is ArchiveOpenException ? "打不开这个包" : "Quiddre Unzip";
            var ask = MessageBox.Show(this,
                ex.Message + "\n\n要不要顺手导出一份诊断报告？" +
                "报告里只有文件大小、头尾字节、格式判定和报错原文，不含压缩包里的内容。" +
                "把那个 txt 发回来，就能照着真实数据定位。",
                title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (ask == DialogResult.Yes) ExportDiag(ex, path);
        }
    }

    /// <summary>
    /// 报错里提到 Oodle 时，问一句要不要手指定 oo2core dll。返回 true 表示用户指完了、可以重试打开。
    /// </summary>
    private bool OfferOodle(string? message)
    {
        if (message == null || !message.Contains("Oodle") || !message.Contains("oo2core")) return false;
        if (MessageBox.Show(this,
                message + "\n\n要现在指一下那个 dll 在哪吗？指一次就记住了，以后不用再指。",
                "缺 Oodle 解压库", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;

        using var dlg = new OpenFileDialog
        {
            Title = "选游戏目录里的 oo2core_*_win64.dll",
            Filter = "Oodle 解压库|oo2core*.dll|所有 dll|*.dll",
            CheckFileExists = true
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;

        Settings.OodleDll = dlg.FileName;
        Quiddre.Core.Formats.Unreal.OodleDecoder.Reset();
        return true;
    }

    private void ExportDiag(Exception? error, string? path, string? extra = null)
    {
        try
        {
            string file = Quiddre.Core.Diagnostics.DiagReport.Write(path, error, AppVersion(), extra);
            _status.Current = "诊断报告：" + Path.GetFileName(file);
            if (MessageBox.Show(this, "报告已存到：\n" + file + "\n\n打开它所在的文件夹吗？",
                    "诊断报告", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start("explorer.exe", "/select,\"" + file + "\"");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "报告没写成：" + ex.Message, "Quiddre Unzip", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>解压有跳过时的收尾：先看是不是缺 Oodle 库，再问要不要把失败原文导成报告。</summary>
    private void ExportFailed(ExtractReport rep)
    {
        bool oodle = rep.Errors.Any(e => e.Contains("oo2core"));
        if (oodle && OfferOodle("这个包里有文件是用 Oodle 压的，缺解压库，所以没解开。"))
        {
            MessageBox.Show(this, "记住了。再点一次解压就行。", "Quiddre Unzip", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (MessageBox.Show(this,
                "要不要把这次失败的条目导成诊断报告？只记名字和报错原文，不含文件内容。",
                "诊断报告", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            ExportDiag(null, _currentPath, "解压失败（共 " + rep.Failed + " 条，这里最多记 40 条）：\n" + rep.ErrorText(40));
    }

    private static string AppVersion() => Application.ProductVersion.Split('+')[0];

    private static string BadgeOf(string path)
    {
        string ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        if (ext.Length == 0 || ext.Length > 4) ext = ext.Length > 4 ? ext[..4] : "包";
        return ext;
    }

    private IArchiveSource OpenWithPassword(string path, string? pwd)
    {
        int tries = 0;
        while (true)
        {
            try
            {
                // 带兜底链：专用解码 → 7-Zip 内核 → 通用解码，三跳都不成会抛带人话的 ArchiveOpenException
                return ArchiveOpener.OpenSmart(path, pwd);
            }
            catch (PasswordRequiredException)
            {
                if (tries++ >= 3)
                    throw new InvalidOperationException("密码连试三次都不对。确认一下密码，或者找发件人再要一份。");
                string? input = PasswordDialog.Ask(this, Path.GetFileName(path));
                if (input == null) throw new InvalidOperationException("已取消");
                pwd = input;
            }
        }
    }

    private void Populate()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        if (_source != null)
        {
            var files = _source.Items.Where(i => !i.IsDirectory)
                                     .OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
                                     .ToList();

            // 目录集合：显式空目录 + 文件的父目录
            var dirs = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in _source.Items.Where(i => i.IsDirectory))
                dirs.Add(i.Path.TrimEnd('/'));
            foreach (var f in files)
            {
                string d = Path.GetDirectoryName(f.Path.Replace('/', '\\'))?.Replace('\\', '/') ?? "";
                while (d.Length > 0)
                {
                    dirs.Add(d);
                    d = Path.GetDirectoryName(d.Replace('/', '\\'))?.Replace('\\', '/') ?? "";
                }
            }

            // 按路径顺序把目录行和文件行交织起来
            var all = new List<(string Key, Row Row)>();
            foreach (var d in dirs) all.Add((d + "/", new Row { Dir = d, Depth = d.Count(c => c == '/') }));
            foreach (var f in files) all.Add((f.Path, new Row { Item = f, Depth = 0 }));

            foreach (var (key, row) in all.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (row.Item != null &&
                    Path.GetDirectoryName(row.Item.Path.Replace('/', '\\'))?.Replace('\\', '/') is string parent &&
                    parent.Length > 0)
                    row.Depth = parent.Count(c => c == '/') + 1;

                var lvi = new ListViewItem(row.IsDir ? (row.Dir ?? "") : row.Item!.Path) { Tag = row };
                lvi.SubItems.Add(row.IsDir ? "" : Ui.Size(row.Item!.Size));
                lvi.SubItems.Add(row.IsDir ? "" : (row.Item!.Modified?.ToString("yyyy-MM-dd HH:mm") ?? ""));
                lvi.SubItems.Add(row.IsDir ? "" : (row.Item!.Encrypted ? "加密" : ""));
                _list.Items.Add(lvi);
            }
        }
        _list.EndUpdate();
        LayoutColumns();
    }

    private void CloseSource()
    {
        _source?.Dispose();
        _source = null;
        _list.Items.Clear();
    }

    // ===== 解压 =====
    private void Extract(bool selectedOnly)
    {
        if (_source == null) { MessageBox.Show(this, "先打开一个压缩包。", "Quiddre Unzip"); return; }

        HashSet<string>? selected = null;
        if (selectedOnly)
        {
            selected = _list.SelectedItems.Cast<ListViewItem>()
                            .Select(i => ((Row)i.Tag!).Item)
                            .Where(i => i != null)
                            .Select(i => i!.Path)
                            .ToHashSet();
            if (selected.Count == 0) { MessageBox.Show(this, "先选中要解压的文件。", "Quiddre Unzip"); return; }
        }

        using var dlg = new FolderBrowserDialog { Description = "选择解压到的目录", UseDescriptionForTitle = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string dest = dlg.SelectedPath;
        if (Safety.IsForbiddenTarget(dest))
        {
            MessageBox.Show(this, "不建议直接解压到系统目录，请换一个文件夹。", "Quiddre Unzip");
            return;
        }

        var src = _source;
        RunBackground("解压", progress => _lastReport = src.Extract(dest, selected, progress, _cts!.Token), () =>
        {
            var rep = _lastReport;
            _status.Current = rep?.Summary() ?? "解压完成";
            if (rep == null) return;

            if (rep.Failed > 0)
            {
                string? log = rep.WriteLog(dest);
                MessageBox.Show(this,
                    $"解出 {rep.Ok} 个文件，{rep.Failed} 个没成功。\n\n前几条：\n{rep.ErrorText(8)}" +
                    (log != null ? $"\n\n完整清单：{log}" : ""),
                    "解压完成（有跳过）", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ExportFailed(rep);
                return;
            }

            if (MessageBox.Show(this, $"解压完成，共 {rep.Ok} 个文件。\n是否打开目标文件夹？", "Quiddre Unzip",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start("explorer.exe", dest);
        });
    }

    private void OpenSelectedEntry()
    {
        if (_source == null || _list.SelectedItems.Count == 0) return;
        if ((_list.SelectedItems[0].Tag as Row)?.Item is not ArchiveItem item) return;

        try
        {
            var bytes = _source.ReadEntry(item.Path);
            string ext = Path.GetExtension(item.Path);
            string temp = Path.Combine(Path.GetTempPath(), "Quiddre", Guid.NewGuid().ToString("N") + ext);
            Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
            File.WriteAllBytes(temp, bytes);
            Process.Start(new ProcessStartInfo(temp) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Quiddre Unzip");
        }
    }

    private void RunBackground(string phase, Action<IProgress<ProgressInfo>> work, Action? done)
    {
        _cts = new CancellationTokenSource();
        _lastReport = null;
        SetBusy(true);
        _lastDone = 0;
        _lastTick = 0;
        _speed = 0;
        _status.Busy = true;
        _status.Percent = 0;
        _status.SpeedText = "";
        _status.Remaining = "";
        _status.Current = phase + "…";

        var progress = new Progress<ProgressInfo>(p =>
        {
            _status.Current = string.IsNullOrEmpty(p.Current) ? p.Phase : $"{p.Phase}：{p.Current}";
            _status.Percent = p.Percent;

            long now = Environment.TickCount64;
            if (_lastTick > 0 && now > _lastTick && p.DoneBytes >= _lastDone)
            {
                double inst = (p.DoneBytes - _lastDone) * 1000.0 / (now - _lastTick);
                _speed = _speed <= 0 ? inst : _speed * 0.7 + inst * 0.3;
                _status.SpeedText = _speed > 1024 ? Ui.Size((long)_speed) + "/s" : "";
                if (p.TotalBytes > 0 && _speed > 1024 * 64)
                {
                    double left = (p.TotalBytes - p.DoneBytes) / _speed;
                    _status.Remaining = left >= 1 ? "剩 " + TimeSpan.FromSeconds(left).ToString(@"mm\:ss") : "";
                }
            }
            _lastDone = p.DoneBytes;
            _lastTick = now;
        });

        Task.Run(() =>
        {
            try { work(progress); }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                BeginInvoke(() => MessageBox.Show(this, ex.Message, "Quiddre Unzip", MessageBoxButtons.OK, MessageBoxIcon.Error));
            }
            BeginInvoke(() =>
            {
                SetBusy(false);
                _status.Busy = false;
                _status.Percent = 100;
                done?.Invoke();
            });
        });
    }

    private void SetBusy(bool busy)
    {
        _btnOpen.Enabled = !busy;
        _btnNew.Enabled = !busy;
        _btnAll.Enabled = !busy && _source != null;
        _btnSel.Enabled = !busy && _source != null;
        _btnApk.Enabled = !busy && _source != null;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        _status.ShowCancel = busy;
    }

    private void CreateNew(IEnumerable<string>? initial = null)
    {
        using var f = new CreateForm(initial);
        if (f.ShowDialog(this) == DialogResult.OK && f.ResultPath != null)
        {
            _status.Current = "已生成：" + f.ResultPath;
            if (MessageBox.Show(this, "要现在打开这个压缩包吗？", "Quiddre Unzip",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                OpenArchive(f.ResultPath);
        }
    }

    private void ShowApk()
    {
        if (_currentPath == null) { MessageBox.Show(this, "先打开一个 APK。", "Quiddre Unzip"); return; }
        if (!_currentPath.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) &&
            !_currentPath.EndsWith(".xapk", StringComparison.OrdinalIgnoreCase) &&
            !_currentPath.EndsWith(".apks", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "当前文件不是 APK。", "Quiddre Unzip");
            return;
        }
        var info = ApkInspector.Inspect(_currentPath);
        new ApkInfoForm(info).ShowDialog(this);
    }

    private void ApplyFileIcons()
    {
        var log = FileIcons.Install();
        string msg = "已把 zip / zipx / rar / 7z / qup / tar / gz / xz / bz2 / zst / iso / cab / wim / dmg / chm / rpm / deb 这些压缩包的图标换成 Quiddre Unzip 的样式。`n`n" +
                     "桌面或资源管理器没立刻变的话，按一下 F5，或者重启资源管理器。`n`n" +
                     "图标文件：" + FileIcons.IconPath + "`n" +
                     "只改图标，双击仍然按你原来的方式打开。";
        MessageBox.Show(this, msg, "图标已更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowAbout()
    {
        string ver = Application.ProductVersion.Split('+')[0];
        MessageBox.Show(this,
            $"Quiddre Unzip {ver}\n\n免安装解压工具\n" +
            "压缩：ZIP、QUP、TAR、TAR.GZ、GZ（文件、文件夹都行）\n" +
            "解压：常见 50+ 格式，含 7z 极限压缩的大包\n" +
            "附加：APK 应用信息解析\n\n" +
            "本软件永久免费，不含广告。\n\n" +
            "© 2026 Quiddre (LZM). All Rights Reserved.\n" +
            "本软件为 Quiddre 生态系统的一部分，遵循开源协议，30年不闭源。",
            "关于 Quiddre Unzip", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}

// ===== 空状态 =====
internal sealed class EmptyPanel : Panel
{
    private FlatButton _open, _create;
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
        BackColor = Color.White;

        _open = new FlatButton("选择文件", null, FlatButton.Kind.Primary, 104) { Height = 36 };
        _create = new FlatButton("新建压缩包", null, FlatButton.Kind.Soft, 118) { Height = 36 };
        _open.Click += (_, _) => OpenClick?.Invoke(this, EventArgs.Empty);
        _create.Click += (_, _) => CreateClick?.Invoke(this, EventArgs.Empty);
        Controls.Add(_open);
        Controls.Add(_create);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        int cy = Height / 2;
        int top = cy - 108;
        _open.Location = new Point(Width / 2 - 118, top + 176);
        _create.Location = new Point(Width / 2 + 12, top + 176);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.White);

        var box = new Rectangle(26, 24, Math.Max(10, Width - 52), Math.Max(10, Height - 48));
        Ui.FillRound(g, box, 14, _hot ? Color.FromArgb(0xFB, 0xFB, 0xFF) : Color.White);
        Ui.StrokeRound(g, box, 14, _hot ? Ui.Accent : Color.FromArgb(0xD3, 0xD7, 0xDF), _hot ? 2f : 1.5f, DashStyle.Dash);

        int cx = Width / 2;
        int cy = Height / 2;
        int top = cy - 108;

        var circle = new Rectangle(cx - 32, top, 64, 64);
        Ui.FillRound(g, circle, 18, Ui.AccentSoft);
        var logo = VectorIcons.Get("drop", 30, Ui.Accent);
        g.DrawImage(logo, cx - 15, top + 17, 30, 30);

        TextRenderer.DrawText(g, "把压缩包拖到这里", Ui.F(13.5f, FontStyle.Bold),
            new Rectangle(0, top + 80, Width, 26), Ui.Ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        TextRenderer.DrawText(g, "ZIP、7Z、RAR、QUP、TAR、ISO 等 50 多种格式；文件夹拖进来直接新建压缩包",
            Ui.F(9.5f), new Rectangle(0, top + 110, Width, 22), Ui.Ink3,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        TextRenderer.DrawText(g, "ZIP   ·   QUP   ·   7Z   ·   RAR   ·   TAR.GZ   ·   ISO   ·   APK   ·   +40",
            Ui.F(8.5f), new Rectangle(0, top + 226, Width, 20), Color.FromArgb(0xB4, 0xBA, 0xC4),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

// ===== 列表行数据 =====
internal sealed class Row
{
    public ArchiveItem? Item;
    public string? Dir;
    public int Depth;
    public bool IsDir => Item == null;
}

// ===== 可预览图标的列表 =====
internal sealed class ArchiveList : ListView
{
    public ArchiveList()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        DoubleBuffered = true;
        OwnerDraw = true;
        DrawColumnHeader += OnDrawHeader;
        DrawItem += OnDrawRow;
    }

    private void OnDrawHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        var g = e.Graphics;
        g.FillRectangle(new SolidBrush(Color.White), e.Bounds);
        using (var pen = new Pen(Ui.Line))
            g.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

        var textRect = new Rectangle(e.Bounds.X + 12, e.Bounds.Y, e.Bounds.Width - 16, e.Bounds.Height);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        if (e.ColumnIndex == 1) flags |= TextFormatFlags.Right;
        TextRenderer.DrawText(g, e.Header!.Text, Ui.F(8.5f), textRect, Ui.Ink3, flags);
    }

    private void OnDrawRow(object? sender, DrawListViewItemEventArgs e)
    {
        e.DrawDefault = false;
        var g = e.Graphics;
        var row = e.Item.Tag as Row;
        bool sel = e.Item.Selected;
        var bd = e.Bounds;

        using (var b = new SolidBrush(sel ? Ui.AccentSoft : Color.White)) g.FillRectangle(b, bd);
        using (var pen = new Pen(Color.FromArgb(0xF5, 0xF6, 0xF8)))
            g.DrawLine(pen, bd.X + 10, bd.Bottom - 1, bd.Right - 10, bd.Bottom - 1);

        int c0 = Columns[0].Width;
        int indent = 12 + (row?.Depth ?? 0) * 16;
        int size = 22;

        var img = row?.IsDir == true
            ? VectorIcons.Get("folder", size, VectorIcons.FolderColor)
            : (row?.Item != null ? Load(row.Item.Path, size) : VectorIcons.Get("file", size, VectorIcons.GrayColor));
        g.DrawImage(img, bd.X + indent, bd.Y + (bd.Height - size) / 2, size, size);

        string name = row?.IsDir == true
            ? Path.GetFileName((row.Dir ?? "").TrimEnd('/'))
            : (row?.Item?.Path ?? e.Item.Text);
        if (row?.IsDir != true && name.Contains('/')) name = name[(name.LastIndexOf('/') + 1)..];

        var nr = new Rectangle(bd.X + indent + size + 8, bd.Y, Math.Max(10, c0 - indent - size - 24), bd.Height);
        TextRenderer.DrawText(g, name, Ui.F(9f, row?.IsDir == true ? FontStyle.Bold : FontStyle.Regular), nr,
            sel ? Ui.Accent : (row?.IsDir == true ? Ui.Ink : Ui.Ink2),
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (row == null || row.IsDir) return;

        Color dim = sel ? Ui.Accent : Ui.Ink3;
        int x1 = bd.X + c0;
        int x2 = x1 + Columns[1].Width;
        int x3 = x2 + Columns[2].Width;

        TextRenderer.DrawText(g, e.Item.SubItems[1].Text, Ui.F(8.8f),
            new Rectangle(x1, bd.Y, Columns[1].Width - 14, bd.Height), sel ? Ui.Accent : Ui.Ink2,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        TextRenderer.DrawText(g, e.Item.SubItems[2].Text, Ui.F(8.8f),
            new Rectangle(x2 + 6, bd.Y, Columns[2].Width - 12, bd.Height), dim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        TextRenderer.DrawText(g, e.Item.SubItems[3].Text, Ui.F(8.8f),
            new Rectangle(x3 + 6, bd.Y, Math.Max(10, bd.Right - x3 - 10), bd.Height), dim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
    private static readonly Dictionary<string, Image> TypeIcons = new();

    private static Image Load(string path, int size)
    {
        var (icon, color) = VectorIcons.ForFile(path);
        string key = icon + size;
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

    private string _current = "就绪 · 拖入压缩包，或点击“打开压缩包”";
    private int _percent;
    private bool _busy, _showCancel;
    private Rectangle _cancelRect;

    public StatusPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 34;
        BackColor = Ui.Soft;
        Cursor = Cursors.Default;
        Font = Ui.F(8.5f);
    }

    public string Current { get => _current; set { _current = value ?? ""; Invalidate(); } }
    public int Percent { get => _percent; set { _percent = Math.Clamp(value, 0, 100); Invalidate(); } }
    public string SpeedText = "";
    public string Remaining = "";

    public bool Busy { get => _busy; set { _busy = value; SpeedText = ""; Remaining = ""; Invalidate(); } }
    public bool ShowCancel { get => _showCancel; set { _showCancel = value; Invalidate(); } }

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
        g.Clear(Ui.Soft);
        using (var pen = new Pen(Ui.Line)) g.DrawLine(pen, 0, 0, Width, 0);

        int pad = 14;
        int right = Width - pad;
        int cy = Height / 2;

        // 右侧：取消 / 速度 / 进度 / 百分比 / 剩余
        if (_showCancel)
        {
            _cancelRect = new Rectangle(right - 34, cy - 9, 34, 18);
            TextRenderer.DrawText(g, "取消", Font, _cancelRect, Ui.Accent,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            right -= 46;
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

            int barW = 150;
            var track = new Rectangle(right - barW, cy - 2, barW, 4);
            Ui.FillRound(g, track, 2, Color.FromArgb(0xE4, 0xE6, 0xEA));
            int w = (int)(barW * _percent / 100.0);
            if (w > 0) Ui.FillRound(g, new Rectangle(track.X, track.Y, w, 4), 2, Ui.Accent);
            right -= barW + 12;

            if (!string.IsNullOrEmpty(SpeedText))
            {
                var sp = new Rectangle(right - 90, 0, 90, Height);
                TextRenderer.DrawText(g, SpeedText, Font, sp, Ui.Ink3, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                right -= 96;
            }
        }
        else
        {
            string ver = "v" + Application.ProductVersion.Split('+')[0];
            var vr = new Rectangle(Width - 120, 0, 106, Height);
            TextRenderer.DrawText(g, ver, Font, vr, Color.FromArgb(0xB4, 0xBA, 0xC4),
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }

        var textRect = new Rectangle(pad, 0, Math.Max(40, right - pad - 8), Height);
        TextRenderer.DrawText(g, _current, Font, textRect, Ui.Ink3,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}
