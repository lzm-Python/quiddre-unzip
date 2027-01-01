using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Quiddre.Core;
using Quiddre.Core.Formats;
using Microsoft.Win32;

namespace Quiddre.App;

public sealed class MainForm : Form
{
    // ===== 命令条 =====
    private readonly Panel _bar = new();
    private FlatButton _btnOpen = null!, _btnNew = null!, _btnAll = null!, _btnSel = null!;
    private FlatButton _btnTheme = null!, _btnMore = null!;
    private Field _search = null!;

    // ===== 身份区 =====
    private HeroPanel _hero = null!;

    // ===== 画布 =====
    private readonly Panel _canvas = new();
    private readonly Card _treeCard = new();
    private readonly Card _listCard = new();
    private readonly Card _prevCard = new();
    private DirTree _tree = null!;
    private ArchiveList _list = null!;
    private PreviewPanel _prev = null!;
    private EmptyPanel _empty = null!;
    private CrumbBar _crumb = null!;
    private Panel _listHost = new();
    private StatusPanel _foot = null!;

    private IArchiveSource? _source;
    private string? _currentPath;
    private string _scope = "";
    private string _filter = "";
    private CancellationTokenSource? _cts;
    private ExtractReport? _lastReport;
    private CancellationTokenSource? _previewCts;

    private long _lastDone;
    private long _lastTick;
    private double _speed;

    private readonly HashSet<string> _collapsed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _dirCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _allDirs = new();

    public MainForm() : this(Array.Empty<string>()) { }

    public MainForm(string[] args)
    {
        Text = "Quiddre Unzip";
        Width = 1180;
        Height = 790;
        MinimumSize = new Size(900, 620);
        StartPosition = FormStartPosition.CenterScreen;
        Font = Ui.F(9.5f);
        AllowDrop = true;
        KeyPreview = true;
        DoubleBuffered = true;

        Ui.SetDark(ResolveDark());

        BuildBar();
        BuildHero();
        BuildCanvas();
        BuildFoot();
        Compose();
        ApplyTheme();

        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        DragEnter += OnDragEnterAny;
        DragDrop += OnDragDropAny;

        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.O) Open_Click(null, EventArgs.Empty);
            else if (e.Control && e.KeyCode == Keys.N) CreateNew();
            else if (e.Control && e.KeyCode == Keys.F) { _search.Box.Focus(); _search.Box.SelectAll(); }
            else if (e.KeyCode == Keys.Escape && _search.Box.Focused)
            {
                _search.Box.Text = "";
                _list.Focus();
            }
        };

        Resize += (_, _) => LayoutCanvas();

        ReadSelectArg(args);

        Shown += (_, _) =>
        {
            ApplyNativeTheme();
            LayoutCanvas();
            if (args.Length > 0 && File.Exists(args[0]))
            {
                OpenArchive(args[0]);
                if (_autoSelect.Length > 0) BeginInvoke(ApplyAutoSelect);
            }
        };

        WireDrop(this, new Control[] { _empty });
    }

    // 卡片、横幅、列表这些子控件会盖住窗体，OLE 拖放命中子控件时窗体收不到 DragDrop，
    // 所以把同一个处理挂到整棵子控件树上；空态面板有自己的高亮反馈，跳过它。
    private void WireDrop(Control root, Control[] skip)
    {
        foreach (Control c in root.Controls)
        {
            if (Array.IndexOf(skip, c) >= 0) continue;
            // 输入框保持自己的文本拖放，不接管
            if (c is TextBoxBase) continue;
            c.AllowDrop = true;
            c.DragEnter += OnDragEnterAny;
            c.DragDrop += OnDragDropAny;
            WireDrop(c, skip);
        }
    }

    private static void OnDragEnterAny(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
    }

    private void OnDragDropAny(object? sender, DragEventArgs e)
    {
        OnDropped(e.Data);
    }

    private string _autoSelect = "";

    // 截图/自动化用：--select <包内路径> 直接定位到某个条目
    private void ReadSelectArg(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], "--select", StringComparison.OrdinalIgnoreCase))
                _autoSelect = args[i + 1];
    }

    private void ApplyAutoSelect()
    {
        if (_source == null || _autoSelect.Length == 0) return;
        var item = _source.Items.FirstOrDefault(i =>
            !i.IsDirectory && string.Equals(i.Path, _autoSelect, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;
        _scope = ParentOf(item.Path);
        _tree.SetScope(_scope);
        Populate();
        foreach (ListViewItem li in _list.Items)
        {
            if (li.Tag is Row r && r.Item != null &&
                string.Equals(r.Item.Path, item.Path, StringComparison.OrdinalIgnoreCase))
            {
                li.Selected = true;
                _list.Focus();
                break;
            }
        }
    }

    private static bool ResolveDark()
    {
        string theme = Settings.Theme;
        if (theme == "dark") return true;
        if (theme == "light") return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    // ===== 组装 =====
    private void Compose()
    {
        BackColor = Ui.P.Bg;
        Controls.Add(_canvas);
        Controls.Add(_hero);
        Controls.Add(_bar);
        Controls.Add(_foot);
    }

    // ===== 命令条 =====
    private void BuildBar()
    {
        _bar.Dock = DockStyle.Top;
        _bar.Height = 62;
        _bar.BackColor = Ui.P.Bg;

        _btnOpen = new FlatButton("打开压缩包", "open", FlatButton.Kind.Primary);
        _btnNew = new FlatButton("新建", "create", FlatButton.Kind.Glass);
        _btnAll = new FlatButton("解压全部", "extractAll", FlatButton.Kind.Glass);
        _btnSel = new FlatButton("解压选中", "extractSel", FlatButton.Kind.Glass);
        _btnTheme = new FlatButton("", "moon", FlatButton.Kind.Ghost, 40);
        _btnMore = new FlatButton("", "more", FlatButton.Kind.Ghost, 40);

        _btnOpen.Click += Open_Click;
        _btnNew.Click += (_, _) => CreateNew();
        _btnAll.Click += (_, _) => Extract(false);
        _btnSel.Click += (_, _) => Extract(true);
        _btnTheme.Click += (_, _) => ToggleTheme();
        _btnMore.Click += (_, _) => ShowMoreMenu();

        _search = new Field(false, true) { Width = 236 };
        _search.Box.ForeColor = Ui.Ink;
        _search.Box.PlaceholderText = "筛选条目、路径";
        _search.Box.Text = "";
        _search.Box.TextChanged += (_, _) =>
        {
            _filter = _search.Box.Text.Trim();
            Populate();
        };

        foreach (var c in new Control[] { _btnOpen, _btnNew, _btnAll, _btnSel, _search, _btnTheme, _btnMore })
            _bar.Controls.Add(c);

        _bar.Resize += (_, _) => LayoutBar();
        LayoutBar();
        SetButtons(false);
    }

    private void LayoutBar()
    {
        int x = 16, cy = (_bar.Height - 36) / 2;
        _btnOpen.SetBounds(x, cy, _btnOpen.Width, 36); x += _btnOpen.Width + 8;
        _btnNew.SetBounds(x, cy, _btnNew.Width, 34); x += _btnNew.Width + 14;
        _btnAll.SetBounds(x, cy, _btnAll.Width, 34); x += _btnAll.Width + 6;
        _btnSel.SetBounds(x, cy, _btnSel.Width, 34);

        int right = _bar.Width - 12;
        _btnMore.SetBounds(right - 40, (_bar.Height - 36) / 2, 40, 36); right -= 44;
        _btnTheme.SetBounds(right - 40, (_bar.Height - 36) / 2, 40, 36); right -= 52;
        int sw = Math.Min(240, Math.Max(150, _bar.Width - x - 320));
        _search.SetBounds(right - sw, (_bar.Height - 36) / 2, sw, 36);
    }

    private void ToggleTheme()
    {
        Ui.SetDark(!Ui.IsDark);
        Settings.Theme = Ui.IsDark ? "dark" : "light";
        ApplyTheme();
    }

    private void ShowMoreMenu()
    {
        var menu = new ContextMenuStrip { Font = Ui.F(9.5f) };
        menu.Items.Add("APK 信息", null, (_, _) => ShowApk());
        menu.Items.Add("关联压缩包图标", null, (_, _) => ApplyFileIcons());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("网页版（浏览器打开）", null, (_, _) =>
            Process.Start(new ProcessStartInfo("https://lzm-python.github.io/quiddre-unzip/") { UseShellExecute = true }));
        menu.Items.Add("关于", null, (_, _) => ShowAbout());
        menu.Show(_btnMore, new Point(0, _btnMore.Height + 4));
    }

    private void ApplyTheme()
    {
        BackColor = Ui.P.Bg;
        _bar.BackColor = Ui.P.Bg;
        _hero.BackColor = Ui.P.Bg;
        _canvas.BackColor = Ui.P.Bg;
        _foot.BackColor = Ui.P.Foot;
        _search.BackColor = Ui.P.Card;
        _search.Repaint();
        _list.BackColor = Ui.P.Card;
        _list.ForeColor = Ui.P.Ink2;
        _btnTheme.Icon = Ui.IsDark ? "sun" : "moon";
        _empty?.ThemeChanged();
        ApplyNativeTheme();
        Invalidate(true);
        foreach (Control c in Controls) c.Invalidate(true);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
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

    private void SetButtons(bool hasArchive)
    {
        _btnAll.Enabled = hasArchive;
        _btnSel.Enabled = hasArchive;
    }

    // ===== 身份区 =====
    private void BuildHero()
    {
        _hero = new HeroPanel { Dock = DockStyle.Top, Height = 82 };
        _hero.CopyClick += (_, _) => CopyListing();
        _hero.Controls.Add(_hero.Copy);
        _hero.Visible = false;
    }

    // ===== 画布 =====
    private void BuildCanvas()
    {
        _canvas.Dock = DockStyle.Fill;
        _canvas.BackColor = Ui.P.Bg;
        _canvas.Resize += (_, _) => LayoutCanvas();

        _empty = new EmptyPanel { Visible = true };
        _empty.OpenClick += (_, _) => Open_Click(null, EventArgs.Empty);
        _empty.CreateClick += (_, _) => CreateNew();
        _empty.AllowDrop = true;
        _empty.DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) { e.Effect = DragDropEffects.Copy; _empty.Hot = true; } };
        _empty.DragLeave += (_, _) => _empty.Hot = false;
        _empty.DragDrop += (_, e) => { _empty.Hot = false; OnDropped(e.Data); };

        _tree = new DirTree();
        _tree.Dock = DockStyle.Fill;
        _tree.ScopeChanged += (_, _) => { _scope = _tree.Scope; Populate(); };
        _treeCard.Padding = new Padding(4, 4, 4, 6);
        _treeCard.Controls.Add(_tree);

        _crumb = new CrumbBar();
        _crumb.UpClick += (_, _) => GoUp();

        _listHost.Dock = DockStyle.Fill;
        _listHost.BackColor = Ui.P.Card;
        _listHost.Padding = new Padding(10, 0, 10, 10);
        _list = new ArchiveList();
        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HideSelection = false;
        _list.BorderStyle = BorderStyle.None;
        _list.OwnerDraw = true;
        _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _list.MultiSelect = true;
        _list.BackColor = Ui.P.Card;
        _list.Columns.Add("名称", 520);
        _list.Columns.Add("大小", 110, HorizontalAlignment.Right);
        _list.Columns.Add("修改时间", 150, HorizontalAlignment.Left);
        _list.Columns.Add("状态", 70, HorizontalAlignment.Left);
        _list.SmallImageList = new ImageList { ImageSize = new Size(1, 32) };
        _list.Resize += (_, _) => LayoutColumns();
        _list.DoubleClick += (_, _) => OpenSelectedEntry();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { OpenSelectedEntry(); e.Handled = true; } };
        _list.SelectedIndexChanged += (_, _) => UpdatePreview();
        _listHost.Controls.Add(_list);
        _listCard.Padding = new Padding(4, 4, 4, 6);
        _listCard.Controls.Add(_listHost);
        _listCard.Controls.Add(_crumb);

        _prev = new PreviewPanel();
        _prev.ExtractClick += (_, item) => ExtractOne(item);
        _prev.OpenClick += (_, item) => OpenExternally(item);
        _prevCard.Padding = new Padding(4, 4, 4, 6);
        _prevCard.Controls.Add(_prev);

        _canvas.Controls.Add(_treeCard);
        _canvas.Controls.Add(_listCard);
        _canvas.Controls.Add(_prevCard);
        _canvas.Controls.Add(_empty);
        LayoutCanvas();
    }

    private void LayoutCanvas()
    {
        if (_canvas.Width <= 0) return;
        int pad = 14, gap = 12;
        var area = new Rectangle(pad, 4, Math.Max(10, _canvas.Width - pad * 2), Math.Max(10, _canvas.Height - pad - 6));

        bool has = _source != null;
        bool showTree = has && area.Width >= 980;
        bool showPrev = has && area.Width >= 1120;

        int treeW = showTree ? 226 : 0;
        int prevW = showPrev ? 320 : 0;

        _empty.Visible = !has;
        _empty.SetBounds(area.X, area.Y, area.Width, area.Height);

        int x = area.X;
        if (showTree)
        {
            _treeCard.Visible = true;
            _treeCard.SetBounds(x, area.Y, treeW, area.Height);
            x += treeW + gap;
        }
        else _treeCard.Visible = false;

        int right = area.Right - (showPrev ? prevW + gap : 0);
        _listCard.Visible = has;
        _listCard.SetBounds(x, area.Y, Math.Max(200, right - x), area.Height);

        if (showPrev)
        {
            _prevCard.Visible = true;
            _prevCard.SetBounds(area.Right - prevW, area.Y, prevW, area.Height);
        }
        else _prevCard.Visible = false;

        LayoutColumns();
    }

    private static string NameOf(string path)
    {
        string t = path.TrimEnd('/');
        int i = t.LastIndexOf('/');
        return i < 0 ? t : t[(i + 1)..];
    }

    private void LayoutColumns()
    {
        if (_list.Columns.Count < 4) return;
        int fixedW = 110 + 146 + 70;
        _list.Columns[0].Width = Math.Max(180, _list.ClientSize.Width - fixedW - 24);
    }

    // ===== 脚栏 =====
    private void BuildFoot()
    {
        _foot = new StatusPanel { Dock = DockStyle.Bottom };
        _foot.CancelRequested += (_, _) =>
        {
            try { _cts?.Cancel(); } catch { }
            _foot.Current = "正在取消…";
        };
        _foot.Dock = DockStyle.Bottom;
        _foot.Height = 40;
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
            _foot.Current = "正在读取…";
            _source = OpenWithPassword(path, null);
            _currentPath = path;
            _scope = "";
            _filter = "";
            _search.Box.Text = "";

            Text = $"{Path.GetFileName(path)}  —  Quiddre Unzip";
            _empty.Visible = false;
            LayoutCanvas();

            BuildTree();
            Populate();
            UpdateHero();
            _foot.Current = "就绪";
            SetButtons(true);
            _foot.Reset();
        }
        catch (Exception ex)
        {
            if (ex is PasswordRequiredException) return;
            _foot.Current = "打开失败";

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
            _foot.Current = "诊断报告：" + Path.GetFileName(file);
            if (MessageBox.Show(this, "报告已存到：\n" + file + "\n\n打开它所在的文件夹吗？",
                    "诊断报告", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start("explorer.exe", "/select,\"" + file + "\"");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "报告没写成：" + ex.Message, "Quiddre Unzip", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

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

    private static string AppVersion() =>
        typeof(MainForm).Assembly.GetName().Version?.ToString(3) ?? "1.7.4";

    private static string BadgeOf(string path)
    {
        string ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        if (ext.Length == 0) return "包";
        return ext.Length > 4 ? ext[..4] : ext;
    }

    private IArchiveSource OpenWithPassword(string path, string? pwd)
    {
        int tries = 0;
        while (true)
        {
            try
            {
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

    // ===== 目录树与列表 =====
    private static string ParentOf(string p)
    {
        string t = p.TrimEnd('/');
        int i = t.LastIndexOf('/');
        return i < 0 ? "" : t[..i];
    }

    private void BuildTree()
    {
        _dirCounts.Clear();
        _allDirs.Clear();
        if (_source == null) return;

        foreach (var i in _source.Items.Where(i => !i.IsDirectory))
        {
            string d = ParentOf(i.Path);
            while (d.Length > 0)
            {
                _dirCounts[d] = _dirCounts.TryGetValue(d, out var n) ? n + 1 : 1;
                d = ParentOf(d);
            }
        }
        foreach (var i in _source.Items.Where(i => i.IsDirectory))
            _dirCounts.TryAdd(i.Path.TrimEnd('/'), 0);

        int rootFiles = _source.Items.Count(i => !i.IsDirectory && ParentOf(i.Path).Length == 0);
        if (rootFiles > 0) _dirCounts[""] = rootFiles;

        var dirs = new SortedSet<string>(_dirCounts.Keys.Where(k => k.Length > 0), StringComparer.OrdinalIgnoreCase);
        _allDirs.AddRange(dirs);
        _tree.Load(_allDirs, _dirCounts, "");
    }

    private void Populate()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        if (_source != null)
        {
            if (_filter.Length > 0)
            {
                foreach (var f in _source.Items.Where(i => !i.IsDirectory)
                             .Where(i => i.Path.Contains(_filter, StringComparison.OrdinalIgnoreCase))
                             .OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase))
                    AddFileRow(f, f.Path);
            }
            else
            {
                string prefix = _scope.Length > 0 ? _scope.TrimEnd('/') + "/" : "";

                foreach (var d in _dirCounts.Keys
                             .Where(d => d.Length > 0 && string.Equals(ParentOf(d), _scope, StringComparison.OrdinalIgnoreCase))
                             .OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    _list.Items.Add(new ListViewItem(NameOf(d)) { Tag = new Row { Dir = d } });

                foreach (var f in _source.Items.Where(i => !i.IsDirectory)
                             .Where(i => string.Equals(ParentOf(i.Path), _scope, StringComparison.OrdinalIgnoreCase))
                             .OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase))
                    AddFileRow(f, NameOf(f.Path));
            }
        }
        _list.EndUpdate();
        LayoutColumns();
        UpdateCrumb();
        UpdateHero();
    }

    private void AddFileRow(ArchiveItem f, string display)
    {
        var lvi = new ListViewItem(display) { Tag = new Row { Item = f } };
        lvi.SubItems.Add(Ui.Size(f.Size));
        lvi.SubItems.Add(f.Modified?.ToString("yyyy-MM-dd HH:mm") ?? "");
        lvi.SubItems.Add(f.Encrypted ? "加密" : "");
        _list.Items.Add(lvi);
    }

    private void GoUp()
    {
        if (_scope.Length == 0) return;
        _tree.SetScope(ParentOf(_scope));
    }

    private void UpdateCrumb()
    {
        if (_source == null) return;
        string name = _currentPath == null ? "" : Path.GetFileName(_currentPath);
        _crumb.Text = _filter.Length > 0
            ? $"筛选 “{_filter}”"
            : (_scope.Length == 0 ? "根目录" : _scope);
        _crumb.Root = name;
        _crumb.CountText = _filter.Length > 0
            ? $"{_list.Items.Count} 个结果"
            : $"{_list.Items.Count} 项";
        _crumb.CanUp = _scope.Length > 0;
        _crumb.Invalidate();
    }

    private void UpdateHero()
    {
        if (_source == null)
        {
            _hero.Clear();
            return;
        }

        int files = _source.Items.Count(i => !i.IsDirectory);
        long total = _source.Items.Where(i => !i.IsDirectory).Sum(i => i.Size);
        long inside = 0;
        try { inside = new FileInfo(_currentPath!).Length; } catch { }

        _hero.Set(
            Path.GetFileName(_currentPath ?? ""),
            BadgeOf(_currentPath ?? ""),
            _source.FormatName,
            total,
            files,
            inside,
            _source.Items.Any(i => i.Encrypted),
            _source.Items.Count(i => i.IsDirectory));
    }

    private void CloseSource()
    {
        _source?.Dispose();
        _source = null;
        _list.Items.Clear();
        _tree.Clear();
        _prev.ShowNothing();
        _hero.Clear();
        LayoutCanvas();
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
            _foot.Current = rep?.Summary() ?? "解压完成";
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
        OpenExternally(item);
    }

    private void OpenExternally(ArchiveItem item)
    {
        if (_source == null) return;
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

    private void ExtractOne(ArchiveItem item)
    {
        if (_source == null) return;
        using var dlg = new FolderBrowserDialog { Description = "把这个文件解压到哪", UseDescriptionForTitle = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string dest = dlg.SelectedPath;
        if (Safety.IsForbiddenTarget(dest))
        {
            MessageBox.Show(this, "不建议直接解压到系统目录，请换一个文件夹。", "Quiddre Unzip");
            return;
        }
        var src = _source;
        RunBackground("解压", p => _lastReport = src.Extract(dest, new HashSet<string> { item.Path }, p, _cts!.Token),
            () => { _foot.Current = _lastReport?.Summary() ?? "解压完成"; });
    }

    // ===== 预览 =====
    private void UpdatePreview()
    {
        if (_source == null) { _prev.ShowNothing(); return; }

        var selected = _list.SelectedItems.Cast<ListViewItem>().ToList();
        if (selected.Count == 0) { _prev.ShowNothing(); return; }
        if (selected.Count > 1) { _prev.ShowMulti(selected.Count); return; }

        if ((selected[0].Tag as Row)?.Item is not ArchiveItem item)
        {
            var dir = (selected[0].Tag as Row)?.Dir;
            if (dir != null) _prev.ShowFolder(dir, _dirCounts.TryGetValue(dir, out var n) ? n : 0);
            return;
        }

        _previewCts?.Cancel();
        _previewCts = new CancellationTokenSource();
        var token = _previewCts.Token;
        var src = _source;
        _prev.ShowLoading(item);

        Task.Run(() =>
        {
            try
            {
                if (token.IsCancellationRequested) return;
                var bytes = src.ReadEntry(item.Path);
                if (token.IsCancellationRequested) return;
                BeginInvoke(() => { if (!token.IsCancellationRequested) _prev.Show(item, bytes); });
            }
            catch (Exception ex)
            {
                BeginInvoke(() => { if (!token.IsCancellationRequested) _prev.ShowError(item, ex.Message); });
            }
        });
    }

    private void CopyListing()
    {
        if (_source == null) return;
        var sb = new StringBuilder();
        foreach (var i in _source.Items.OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
            sb.AppendLine(i.Path + (i.IsDirectory ? "/" : $"\t{i.Size}"));
        try
        {
            Clipboard.SetText(sb.ToString());
            _foot.Current = $"已复制清单（{_source.Items.Count} 行）";
        }
        catch (Exception ex) { _foot.Current = "复制失败：" + ex.Message; }
    }

    private void RunBackground(string phase, Action<IProgress<ProgressInfo>> work, Action? done)
    {
        _cts = new CancellationTokenSource();
        _lastReport = null;
        SetBusy(true);
        _lastDone = 0;
        _lastTick = 0;
        _speed = 0;
        _foot.Busy = true;
        _foot.Percent = 0;
        _foot.SpeedText = "";
        _foot.Remaining = "";
        _foot.Current = phase + "…";

        var progress = new Progress<ProgressInfo>(p =>
        {
            _foot.Current = string.IsNullOrEmpty(p.Current) ? p.Phase : $"{p.Phase}：{p.Current}";
            _foot.Percent = p.Percent;

            long now = Environment.TickCount64;
            if (_lastTick > 0 && now > _lastTick && p.DoneBytes >= _lastDone)
            {
                double inst = (p.DoneBytes - _lastDone) * 1000.0 / (now - _lastTick);
                _speed = _speed <= 0 ? inst : _speed * 0.7 + inst * 0.3;
                _foot.SpeedText = _speed > 1024 ? Ui.Size((long)_speed) + "/s" : "";
                if (p.TotalBytes > 0 && _speed > 1024 * 64)
                {
                    double left = (p.TotalBytes - p.DoneBytes) / _speed;
                    _foot.Remaining = left >= 1 ? "剩 " + TimeSpan.FromSeconds(left).ToString(@"mm\:ss") : "";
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
                _foot.Busy = false;
                _foot.Percent = 100;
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
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        _foot.ShowCancel = busy;
    }

    private void CreateNew(IEnumerable<string>? initial = null)
    {
        using var f = new CreateForm(initial);
        if (f.ShowDialog(this) == DialogResult.OK && f.ResultPath != null)
        {
            _foot.Current = "已生成：" + f.ResultPath;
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
        string msg = "已把 zip / zipx / rar / 7z / qup / tar / gz / xz / bz2 / zst / iso / cab / wim / dmg / chm / rpm / deb 这些压缩包的图标换成 Quiddre Unzip 的样式。\n\n" +
                     "桌面或资源管理器没立刻变的话，按一下 F5，或者重启资源管理器。\n\n" +
                     "图标文件：" + FileIcons.IconPath + "\n" +
                     "只改图标，双击仍然按你原来的方式打开。";
        MessageBox.Show(this, msg, "图标已更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowAbout()
    {
        using var dlg = new AboutForm();
        dlg.ShowDialog(this);
    }
}
