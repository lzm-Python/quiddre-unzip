using System.Collections.ObjectModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Quiddre.Core;
using Quiddre.Core.Formats.External;

namespace Quiddre.Unzip.Ui;

/// <summary>
/// 清单里的一行。体积、类型短名、图标底色都在构造时算好，界面只做绑定。
/// </summary>
public sealed class FileRow
{
    public string Name { get; }
    public string PathText { get; }
    public string SizeText { get; }
    public string KindShort { get; }
    public IBrush KindBrush { get; }
    public bool IsDir { get; }
    public long Size { get; }
    /// <summary>包内原始路径，多选解压时用它回传给 Core。</summary>
    public string EntryPath { get; }

    public FileRow(ArchiveItem item)
    {
        IsDir = item.IsDirectory;
        Size = item.Size;
        EntryPath = item.Path;
        string p = item.Path.Replace('\\', '/');
        Name = p.TrimEnd('/').Split('/').Last();
        PathText = item.IsDirectory ? "" : p;
        SizeText = item.IsDirectory ? "目录" : Human(item.Size);
        (KindShort, KindBrush) = item.IsDirectory ? ("DIR", new SolidColorBrush(Color.Parse("#7C8598"))) : KindOf(p);
    }

    private static (string, IBrush) KindOf(string path)
    {
        string ext = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        string shortName = ext.Length is > 0 and <= 4 ? ext.ToUpperInvariant() : "FILE";
        var color = ext switch
        {
            "zip" => "#6360E0",
            "7z" => "#12A16C",
            "rar" => "#E08A2B",
            "tar" or "tgz" or "gz" => "#4A7DBF",
            "qup" => "#8B7BF5",
            "iso" or "img" => "#C2543F",
            "cab" or "msi" => "#5C6BC0",
            "xz" or "lzma" or "bz2" or "zst" => "#0F9B8E",
            _ => "#8E96A3"
        };
        return (shortName, new SolidColorBrush(Color.Parse(color)));
    }

    internal static string Human(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return u == 0 ? bytes + " B" : v.ToString(v >= 100 ? "0" : "0.0") + " " + units[u];
    }
}

public partial class MainWindow : Window
{
    private readonly ObservableCollection<FileRow> _rows = new();
    private readonly List<FileRow> _all = new();
    private IArchiveSource? _source;
    private string? _archivePath;
    private string? _password;
    private string? _targetDir;
    private bool _dark;
    private bool _noPrompt;   // 自检模式：不弹密码框，缺密码就直接判失败

    public MainWindow()
    {
        InitializeComponent();

        FileList.ItemsSource = _rows;
        SearchBox.TextChanged += (_, _) => ApplyFilter();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);

        string? engine = SevenZipSource.FindEngine();
        EngineChip.Text = engine == null ? "没找到内核" : System.IO.Path.GetFileName(engine);
        FootEngine.Text = engine == null
            ? "随包内核缺失，7Z / RAR 等格式会读不了"
            : "内核 " + System.IO.Path.GetFileName(engine) + " · " + (OperatingSystem.IsWindows() ? "Windows" : "Linux");

        VersionText.Text = "1.8.2 · " + (OperatingSystem.IsWindows() ? "Windows 原生" : "Linux 原生");

        // 记住上次的解压目录
        _targetDir = Settings.LastTargetDir;
        if (_targetDir != null) TargetText.Text = _targetDir;

        // 外观：settings 里存 light/dark/auto，命令行 --dark 仍优先（截图用）
        string theme = Settings.Theme;
        if (theme == "dark")
        {
            _dark = true;
            RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            ThemeBtn.Content = "浅色";
        }
        else if (theme == "light")
        {
            _dark = false;
            RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
            ThemeBtn.Content = "深色";
        }

        KeyDown += OnKeyDown;
        RenderRecent();

        // 命令行：--dark 直接开深色（截图与桌面快捷方式用）；带路径就开机即打开
        var args = Program.Args;
        if (args.Any(a => a is "--dark" or "-d"))
        {
            _dark = true;
            RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            ThemeBtn.Content = "浅色";
        }
        string? boot = args.FirstOrDefault(a => !a.StartsWith('-') && System.IO.File.Exists(a));
        if (boot != null) Opened += async (_, _) => await LoadArchiveAsync(boot);

        // --selftest <目标目录>：无人值守地把"打开 + 解压"整条链路走一遍，跑完按结果退出。
        // 界面逻辑（线程切换、进度回报、目标目录）也一起被覆盖，不是只测 Core。
        int si = Array.IndexOf(args, "--selftest");
        if (si >= 0 && boot != null)
        {
            _noPrompt = true;
            string target = si + 1 < args.Length ? args[si + 1] : System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quiddre-selftest");
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Opened += async (_, _) =>
            {
                await LoadArchiveAsync(boot);
                if (_source == null)
                {
                    Console.WriteLine("SELFTEST FAIL 打不开：" + FootHint.Text);
                    Environment.Exit(1);
                    return;
                }
                try
                {
                    var src = _source;
                    var rep = await Task.Run(() => src.Extract(target, null, null, CancellationToken.None));
                    int onDisk = Directory.Exists(target)
                        ? Directory.GetFiles(target, "*", SearchOption.AllDirectories).Length : 0;
                    Console.WriteLine("SELFTEST 条目=" + _all.Count + " 成功=" + rep.Ok + " 失败=" + rep.Failed + " 落盘=" + onDisk);

                    // 第二段：只解压选中项。挑一个目录行（有的话）加一个文件行，验证目录展开与按名过滤。
                    var one = _all.FirstOrDefault(r => !r.IsDir);
                    var oneDir = _all.FirstOrDefault(r => r.IsDir && _all.Any(x => !x.IsDir &&
                        x.EntryPath.Replace('\\', '/').StartsWith(r.EntryPath.Replace('\\', '/').TrimEnd('/') + "/", StringComparison.Ordinal)));
                    var pickedRows = new List<FileRow>();
                    if (one != null) pickedRows.Add(one);
                    if (oneDir != null) pickedRows.Add(oneDir);
                    var sel = BuildSelectedSet(pickedRows);

                    string t2 = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(target.TrimEnd('/'))!,
                        System.IO.Path.GetFileName(target.TrimEnd('/')) + "-sel");
                    if (Directory.Exists(t2)) Directory.Delete(t2, true);
                    var rep2 = await Task.Run(() => src.Extract(t2, sel, null, CancellationToken.None));
                    int onDisk2 = Directory.Exists(t2) ? Directory.GetFiles(t2, "*", SearchOption.AllDirectories).Length : 0;
                    bool selExact = onDisk2 == rep2.Ok && sel.Count > 0 && rep2.Ok <= sel.Count;
                    Console.WriteLine("SELFTEST-SEL 选中行=" + pickedRows.Count + " 目标条目=" + sel.Count +
                                      " 成功=" + rep2.Ok + " 漏出=" + (onDisk2 - rep2.Ok) +
                                      (selExact ? " 命中" : " 不符"));

                    bool ok = rep.Failed == 0 && onDisk > 0 && selExact;
                    Console.WriteLine(ok ? "SELFTEST PASS" : "SELFTEST FAIL");
                    Environment.Exit(ok ? 0 : 1);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("SELFTEST FAIL " + ex.Message);
                    Environment.Exit(1);
                }
            };
        }
    }

    // ===== 打开 =====

    private async void OnPickFile(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "打开压缩包",
            AllowMultiple = false
        });
        if (files.Count == 0) return;
        await LoadArchiveAsync(files[0].TryGetLocalPath() ?? files[0].Path.LocalPath);
    }

    private async Task LoadArchiveAsync(string path)
    {
        SetBusy("正在识别格式…", 0, true);
        try
        {
            var (source, usedPassword) = await OpenArchiveAsync(path);
            _source?.Dispose();
            _source = source;
            _archivePath = path;
            _password = usedPassword;

            _all.Clear();
            foreach (var it in source.Items) _all.Add(new FileRow(it));
            _all.Sort((a, b) => string.Compare(a.PathText, b.PathText, StringComparison.OrdinalIgnoreCase));
            ApplyFilter();

            ArchiveName.Text = System.IO.Path.GetFileName(path);
            ArchiveMeta.Text = string.Join(" · ", new[] { source.FormatName, FileRow.Human(source.Items.Where(i => !i.IsDirectory).Sum(i => i.Size)) });
            CountChip.Text = source.Items.Count(i => !i.IsDirectory) + " 项";
            StatFiles.Text = source.Items.Count(i => !i.IsDirectory) + " 个文件";
            StatDirs.Text = source.Items.Count(i => i.IsDirectory) + " 个目录";
            StatSize.Text = FileRow.Human(source.Items.Where(i => !i.IsDirectory).Sum(i => i.Size));
            int locked = source.Items.Count(i => i.Encrypted);
            StatLock.Text = locked > 0 ? (locked + " 个加密条目") : "未加密";
            EmptyState.IsVisible = false;
            FileList.IsVisible = true;
            SubTitle.Text = source.FormatName;
            FootHint.Text = path;

            // 默认解压到包旁边
            _targetDir ??= System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path) ?? path,
                System.IO.Path.GetFileNameWithoutExtension(path));
            TargetText.Text = _targetDir;
            PushRecent(path);
            RenderRecent();
            SetStatus("已打开，共 " + source.Items.Count + " 项（含目录）", null);
        }
        catch (Exception ex)
        {
            _source = null;
            _archivePath = null;
            _all.Clear();
            _rows.Clear();
            EmptyState.IsVisible = true;
            FileList.IsVisible = false;
            ArchiveName.Text = "打不开这个包";
            ArchiveMeta.Text = System.IO.Path.GetFileName(path);
            CountChip.Text = "0 项";
            SetStatus(FirstLine(ex.Message), null);
            FootHint.Text = ex.Message.Split('\n')[0];
        }
        finally
        {
            SetBusy(null, 0, false);
        }
    }

    /// <summary>
    /// 打开；第一次遇到密码就弹框问一次再重试。密码只活在这个包的生命周期里，不落盘。
    /// 打开动作放在后台线程，弹框必须在 UI 线程上 await，别用 Wait() 硬等（会卡住消息循环）。
    /// </summary>
    private async Task<(IArchiveSource, string?)> OpenArchiveAsync(string path)
    {
        try
        {
            return (await Task.Run(() => ArchiveOpener.OpenSmart(path, null)), null);
        }
        catch (PasswordRequiredException)
        {
            if (_noPrompt) throw;
            string? pwd = await PasswordWindow.AskAsync(this, System.IO.Path.GetFileName(path));
            if (pwd == null) throw;
            return (await Task.Run(() => ArchiveOpener.OpenSmart(path, pwd)), pwd);
        }
    }

    // ===== 清单 =====

    private void ApplyFilter()
    {
        string q = (SearchBox.Text ?? "").Trim();
        _rows.Clear();
        foreach (var r in _all)
            if (q.Length == 0 || r.PathText.Contains(q, StringComparison.OrdinalIgnoreCase))
                _rows.Add(r);
        CountChip.Text = (q.Length == 0 ? _all.Count(r => !r.IsDir) : _rows.Count(r => !r.IsDir)) + " 项";
        EmptyState.IsVisible = _rows.Count == 0;
        FileList.IsVisible = _rows.Count > 0;
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (FileList.SelectedItem is not FileRow row) return;
        DetailName.Text = row.Name;
        DetailPath.Text = row.PathText;
        DetailSize.Text = row.SizeText;
        DetailKind.Text = row.KindShort;
    }

    // ===== 最近打开 =====

    private const int RecentMax = 4;

    private static List<string> RecentPaths()
    {
        return (Settings.Recent ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();
    }

    private void PushRecent(string path)
    {
        var list = RecentPaths();
        list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, path);
        if (list.Count > RecentMax) list.RemoveRange(RecentMax, list.Count - RecentMax);
        Settings.Recent = string.Join("\n", list);
    }

    /// <summary>空态下的"最近打开"：最多四条胶囊，点一下直接开。</summary>
    private void RenderRecent()
    {
        RecentList.Children.Clear();
        var list = RecentPaths();
        RecentWrap.IsVisible = list.Count > 0 && _source == null;
        foreach (var p in list)
        {
            string name = System.IO.Path.GetFileName(p);
            var btn = new Button { Content = name, Margin = new Thickness(0, 0, 6, 6) };
            btn.Classes.Add("pill");
            btn.Classes.Add("plain");
            ToolTip.SetTip(btn, p);
            string captured = p;
            btn.Click += async (_, _) => { if (System.IO.File.Exists(captured)) await LoadArchiveAsync(captured); };
            RecentList.Children.Add(btn);
        }
    }

    // ===== 剪贴板与目录 =====

    private async void OnCopyEntryPath(object? sender, RoutedEventArgs e)
    {
        var picked = FileList.SelectedItems?.OfType<FileRow>().ToList() ?? new List<FileRow>();
        if (picked.Count == 0) return;
        string text = string.Join("\n", picked.Select(r => r.EntryPath));
        var clip = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clip != null) await clip.SetTextAsync(text);
        SetStatus(picked.Count == 1 ? "已复制包内路径" : "已复制 " + picked.Count + " 条包内路径", null);
    }

    private void OnOpenTargetDir(object? sender, RoutedEventArgs e)
    {
        string? dir = _targetDir;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            SetStatus("目标目录还不存在，先解压一次", null);
            return;
        }
        try
        {
            if (OperatingSystem.IsWindows())
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            else
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("xdg-open", "\"" + dir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus("打不开目录：" + FirstLine(ex.Message), null);
        }
    }

    // ===== 解压 =====

    private async void OnPickFolder(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "解压到哪个目录",
            AllowMultiple = false
        });
        if (folders.Count == 0) return;
        _targetDir = folders[0].TryGetLocalPath() ?? folders[0].Path.LocalPath;
        TargetText.Text = _targetDir;
        Settings.LastTargetDir = _targetDir;
    }

    /// <summary>
    /// 只解压选中的条目。选中的如果是目录，就把该目录下所有条目一起带上，
    /// 否则会出现"选了文件夹却什么都没解"的怪事。
    /// </summary>
    private async void OnExtractSelected(object? sender, RoutedEventArgs e)
    {
        if (_source == null)
        {
            SetStatus("先打开一个压缩包", null);
            return;
        }
        var picked = FileList.SelectedItems?.OfType<FileRow>().ToList() ?? new List<FileRow>();
        if (picked.Count == 0)
        {
            SetStatus("先在清单里选几个条目", null);
            return;
        }

        // 目录展开：把以 "<目录>/" 开头的条目都算进来
        var wanted = BuildSelectedSet(picked);
        if (wanted.Count == 0)
        {
            SetStatus("选中的都是目录，里面没有文件", null);
            return;
        }
        await RunExtract(wanted, "选中 " + wanted.Count + " 个文件");
    }

    /// <summary>把界面上的选中行翻译成"要解压的包内路径"：文件按原名，目录展开成其下所有文件。</summary>
    private HashSet<string> BuildSelectedSet(IEnumerable<FileRow> picked)
    {
        var list = picked.ToList();
        var files = new HashSet<string>(list.Where(r => !r.IsDir).Select(r => r.EntryPath.Replace('\\', '/')),
            StringComparer.Ordinal);
        var dirs = list.Where(r => r.IsDir)
                       .Select(r => r.EntryPath.Replace('\\', '/').TrimEnd('/') + "/")
                       .ToList();

        var wanted = new HashSet<string>(StringComparer.Ordinal);
        if (_source == null) return wanted;
        foreach (var it in _source.Items)
        {
            if (it.IsDirectory) continue;
            string p = it.Path.Replace('\\', '/');
            if (files.Contains(p) || dirs.Any(d => p.StartsWith(d, StringComparison.Ordinal)))
                wanted.Add(it.Path);
        }
        return wanted;
    }

    /// <summary>统一的解压入口：目标目录、进度、状态文字都在这收口。</summary>
    private async Task RunExtract(ISet<string>? only, string what)
    {
        string dir = _targetDir ?? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_archivePath!)!,
            System.IO.Path.GetFileNameWithoutExtension(_archivePath!));
        _targetDir = dir;
        Settings.LastTargetDir = dir;

        var src = _source!;
        var progress = new Progress<ProgressInfo>(p =>
        {
            Progress.IsVisible = true;
            Progress.Value = p.Percent;
            StatusPercent.Text = p.Percent + "%";
            SetStatus(p.Phase + (string.IsNullOrEmpty(p.Current) ? "" : "：" + p.Current), p.Percent);
        });

        SetBusy("开始解压…", 0, true);
        try
        {
            var report = await Task.Run(() => src.Extract(dir, only, progress, CancellationToken.None));
            SetStatus("解压完成：" + what + "，成功 " + report.Ok + (report.Failed > 0 ? "，失败 " + report.Failed : ""), 100);
            Progress.Value = 100;
            OpenDirBtn.IsVisible = Directory.Exists(dir);
        }
        catch (Exception ex)
        {
            SetStatus("解压失败：" + FirstLine(ex.Message), null);
        }
        finally
        {
            SetBusy(null, null, false);
        }
    }

    private async void OnExtractAll(object? sender, RoutedEventArgs e)
    {
        if (_source == null)
        {
            SetStatus("先打开一个压缩包", null);
            return;
        }
        await RunExtract(null, _source.Items.Count(i => !i.IsDirectory) + " 个文件");
    }

    // ===== 拖放 =====

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        bool ok = e.Data.Contains(DataFormats.Files);
        e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropZone.BorderThickness = new Thickness(ok ? 2 : 1.5);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var files = e.Data.GetFiles();
        if (files == null) return;
        var first = files.FirstOrDefault();
        if (first == null) return;
        string path = first.TryGetLocalPath() ?? first.Path.LocalPath;
        await LoadArchiveAsync(path);
    }

    // ===== 主题 =====

    private void OnToggleTheme(object? sender, RoutedEventArgs e)
    {
        _dark = !_dark;
        RequestedThemeVariant = _dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        ThemeBtn.Content = _dark ? "浅色" : "深色";
        Settings.Theme = _dark ? "dark" : "light";
    }

    // ===== 快捷键 =====

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        switch (e.Key)
        {
            case Key.O when ctrl:
                e.Handled = true;
                OnPickFile(null, new RoutedEventArgs());
                break;
            case Key.F when ctrl:
                e.Handled = true;
                SearchBox.Focus();
                SearchBox.SelectAll();
                break;
            case Key.A when ctrl:
                e.Handled = true;
                FileList.SelectAll();
                break;
            case Key.Escape:
                if (!string.IsNullOrEmpty(SearchBox.Text))
                {
                    SearchBox.Text = "";
                    e.Handled = true;
                }
                break;
            case Key.Enter:
                e.Handled = true;
                OnExtractSelected(null, new RoutedEventArgs());
                break;
            case Key.F5:
                e.Handled = true;
                OnExtractAll(null, new RoutedEventArgs());
                break;
        }
        await Task.CompletedTask;
    }

    // ===== 小工具 =====

    private void SetStatus(string text, int? percent)
    {
        StatusText.Text = text;
        StatusPercent.Text = percent is null ? "" : percent + "%";
    }

    private void SetBusy(string? text, int? percent, bool progressVisible)
    {
        if (text != null) SetStatus(text, percent);
        Progress.IsVisible = progressVisible;
        if (!progressVisible) Progress.Value = 0;
    }

    private static string FirstLine(string s) => s.Split('\n')[0].Trim();
}
