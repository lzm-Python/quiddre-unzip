using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using Quiddre.Core;
using Quiddre.Core.Formats;

namespace Quiddre.App;

public sealed class MainForm : Form
{
    private readonly ToolStrip _bar = new();
    private readonly ListView _list = new();
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _info = new();
    private readonly ToolStripProgressBar _progress = new();

    private IArchiveSource? _source;
    private string? _currentPath;
    private CancellationTokenSource? _cts;

    public MainForm() : this(Array.Empty<string>()) { }

    public MainForm(string[] args)
    {
        Text = "Quiddre Unzip";
        Width = 960;
        Height = 640;
        MinimumSize = new Size(760, 500);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;
        BackColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildToolbar();
        BuildList();
        BuildStatus();

        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
        };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;

            // 拖进来的是文件夹、或者不止一个东西，那就是要打包，直接开新建窗口
            if (files.Length > 1 || Directory.Exists(files[0]))
            {
                CreateNew(files);
                return;
            }

            // 单个文件：认得出是压缩包就打开，认不出就问一句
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
        };

        Shown += (_, _) =>
        {
            if (args.Length > 0 && File.Exists(args[0]))
                OpenArchive(args[0]);
        };
    }

    private void BuildToolbar()
    {
        _bar.Dock = DockStyle.Top;
        _bar.GripStyle = ToolStripGripStyle.Hidden;
        _bar.RenderMode = ToolStripRenderMode.System;
        _bar.Padding = new Padding(8, 4, 8, 4);
        _bar.Font = new Font("Microsoft YaHei UI", 9.5F);
        _bar.ImageScalingSize = new Size(20, 20);

        AddButton("打开压缩包", "open", Open_Click);
        _bar.Items.Add(new ToolStripSeparator());
        AddButton("解压全部", "extractAll", (_, _) => Extract(false));
        AddButton("解压选中", "extractSel", (_, _) => Extract(true));
        _bar.Items.Add(new ToolStripSeparator());
        AddButton("新建压缩包", "create", (_, _) => CreateNew());
        AddButton("APK 信息", "apk", (_, _) => ShowApk());
        _bar.Items.Add(new ToolStripSeparator());
        AddButton("关于", "about", (_, _) => ShowAbout());

        Controls.Add(_bar);
    }

    private void AddButton(string text, string icon, EventHandler onClick)
    {
        var b = new ToolStripButton(text)
        {
            AutoSize = false,
            Width = 112,
            DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
            TextImageRelation = TextImageRelation.ImageBeforeText,
            ImageAlign = ContentAlignment.MiddleLeft,
            TextAlign = ContentAlignment.MiddleLeft,
            Image = VectorIcons.Get(icon)
        };
        b.Click += onClick;
        _bar.Items.Add(b);
    }

    private void BuildList()
    {
        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HideSelection = false;
        _list.BorderStyle = BorderStyle.None;
        _list.GridLines = false;
        _list.Columns.Add("名称", 460);
        _list.Columns.Add("大小", 110, HorizontalAlignment.Right);
        _list.Columns.Add("修改时间", 160);
        _list.Columns.Add("状态", 80);
        _list.DoubleClick += (_, _) => OpenSelectedEntry();
        Controls.Add(_list);
    }

    private void BuildStatus()
    {
        _status.Dock = DockStyle.Bottom;
        _info.Spring = true;
        _info.TextAlign = ContentAlignment.MiddleLeft;
        _info.Text = "拖入压缩包，或点击“打开压缩包”";
        _progress.Visible = false;
        _progress.Width = 220;
        _status.Items.Add(_info);
        _status.Items.Add(_progress);
        Controls.Add(_status);
    }

    private void Open_Click(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Title = "打开压缩包",
            Filter = "所有支持的格式|" + string.Join(";", FormatDb.ReadableExts().Select(x => "*" + x)) +
                     "|所有文件|*.*"
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) OpenArchive(dlg.FileName);
    }

    private void OpenArchive(string path)
    {
        try
        {
            CloseSource();
            _info.Text = "正在读取…";
            _source = OpenWithPassword(path, null);
            _currentPath = path;
            Text = $"{Path.GetFileName(path)}  —  Quiddre Unzip";
            Populate();
            _info.Text = $"{_source.FormatName} · {_source.Items.Count(i => !i.IsDirectory)} 个文件";
        }
        catch (Exception ex)
        {
            if (ex.Message == "PASSWORD") return;
            _info.Text = "打开失败";
            MessageBox.Show(this, ex.Message, "Quiddre Unzip", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private IArchiveSource OpenWithPassword(string path, string? pwd)
    {
        while (true)
        {
            try
            {
                return ArchiveOpener.Open(path, pwd);
            }
            catch (Exception ex) when (ex.Message.Contains("密码") || ex.Message == "PASSWORD")
            {
                string? input = PasswordDialog.Ask(this, Path.GetFileName(path));
                if (input == null) throw new InvalidOperationException("已取消");
                pwd = input;
                if (ex.Message == "PASSWORD") continue;
                return ArchiveOpener.Open(path, pwd);
            }
        }
    }

    private void Populate()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        if (_source != null)
        {
            foreach (var item in _source.Items.Where(i => !i.IsDirectory).OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase))
            {
                var lvi = new ListViewItem(item.Path);
                lvi.SubItems.Add(FormatSize(item.Size));
                lvi.SubItems.Add(item.Modified?.ToString("yyyy-MM-dd HH:mm") ?? "");
                lvi.SubItems.Add(item.Encrypted ? "加密" : "");
                lvi.Tag = item;
                _list.Items.Add(lvi);
            }
        }
        _list.EndUpdate();
    }

    private static string FormatSize(long n)
    {
        if (n < 1024) return n + " B";
        if (n < 1024L * 1024) return (n / 1024.0).ToString("0.0") + " KB";
        if (n < 1024L * 1024 * 1024) return (n / 1024.0 / 1024).ToString("0.0") + " MB";
        return (n / 1024.0 / 1024 / 1024).ToString("0.00") + " GB";
    }

    private void CloseSource()
    {
        _source?.Dispose();
        _source = null;
        _list.Items.Clear();
    }

    private void Extract(bool selectedOnly)
    {
        if (_source == null) { MessageBox.Show(this, "先打开一个压缩包。", "Quiddre Unzip"); return; }

        HashSet<string>? selected = null;
        if (selectedOnly)
        {
            selected = _list.SelectedItems.Cast<ListViewItem>()
                              .Select(i => ((ArchiveItem)i.Tag!).Path).ToHashSet();
            if (selected.Count == 0) { MessageBox.Show(this, "先选中要解压的文件。", "Quiddre Unzip"); return; }
        }

        using var dlg = new FolderBrowserDialog { Description = "选择解压到的目录" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string dest = dlg.SelectedPath;
        if (Safety.IsForbiddenTarget(dest))
        {
            MessageBox.Show(this, "不建议直接解压到系统目录，请换一个文件夹。", "Quiddre Unzip");
            return;
        }

        RunBackground("解压", progress => _source!.Extract(dest, selected, progress, _cts!.Token), () =>
        {
            _info.Text = "解压完成";
            if (MessageBox.Show(this, "解压完成，是否打开目标文件夹？", "Quiddre Unzip",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start("explorer.exe", dest);
        });
    }

    private void OpenSelectedEntry()
    {
        if (_source == null || _list.SelectedItems.Count == 0) return;
        var item = (ArchiveItem)_list.SelectedItems[0].Tag!;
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
        SetBusy(true);
        _progress.Visible = true;
        _progress.Value = 0;

        var progress = new Progress<ProgressInfo>(p =>
        {
            _info.Text = $"{p.Phase}：{p.Current}";
            _progress.Value = Math.Clamp(p.Percent, 0, 100);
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
                _progress.Visible = false;
                done?.Invoke();
            });
        });
    }

    private void SetBusy(bool busy)
    {
        foreach (ToolStripItem i in _bar.Items)
            if (i is ToolStripButton) i.Enabled = !busy;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
    }

    private void CreateNew(IEnumerable<string>? initial = null)
    {
        using var f = new CreateForm(initial);
        f.ShowDialog(this);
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

    private void ShowAbout()
    {
        string ver = Application.ProductVersion.Split('+')[0];
        MessageBox.Show(this,
            $"Quiddre Unzip {ver}\n\n免安装解压工具\n" +
            "压缩：ZIP、QUP、TAR、TAR.GZ、GZ（文件、文件夹都行）\n" +
            "解压：常见 50+ 格式\n" +
            "附加：APK 应用信息解析\n\n" +
            "本软件永久免费，不含广告。\n\n" +
            "© 2026 Quiddre (LZM). All Rights Reserved.\n" +
            "本软件为 Quiddre 生态系统的一部分，遵循开源协议，30年不闭源。",
            "关于 Quiddre Unzip", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
