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

    public FileRow(ArchiveItem item)
    {
        IsDir = item.IsDirectory;
        Size = item.Size;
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

        VersionText.Text = "1.8.0 · " + (OperatingSystem.IsWindows() ? "Windows 原生" : "Linux 原生");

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
                    bool ok = rep.Failed == 0 && onDisk > 0;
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
    }

    private async void OnExtractAll(object? sender, RoutedEventArgs e)
    {
        if (_source == null)
        {
            SetStatus("先打开一个压缩包", null);
            return;
        }

        string dir = _targetDir ?? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_archivePath!)!,
            System.IO.Path.GetFileNameWithoutExtension(_archivePath!));
        _targetDir = dir;

        var src = _source;
        var pwd = _password;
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
            var report = await Task.Run(() => src.Extract(dir, null, progress, CancellationToken.None));
            SetStatus("解压完成：" + report.Ok + " 个文件" + (report.Failed > 0 ? "，失败 " + report.Failed : ""), 100);
            Progress.Value = 100;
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
