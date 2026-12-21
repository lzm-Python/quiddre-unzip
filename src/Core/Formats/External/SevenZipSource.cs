using System.Diagnostics;
using System.IO;
using System.Text;

namespace Quiddre.Core.Formats.External;

/// <summary>
/// 调用随包的 7z.exe，覆盖 7Z、XZ、ISO、CAB、WIM、MSI 等格式。
///
/// 为什么 7z 也走这里：SharpCompress 对 LZMA2 字典有 64 MB 上限，
/// 而"极限"压缩（md=128m/256m）的 7z 包一解就报字典超限，
/// 随包的 7z.exe 没有这个限制，深压的大包也能解。
/// </summary>
public sealed class SevenZipSource : IArchiveSource
{
    private readonly string _exe;
    private readonly string _archive;
    private readonly List<ArchiveItem> _items = new();

    public string FormatName { get; private set; } = "7-Zip 内核";
    public List<ArchiveItem> Items => _items;

    private SevenZipSource(string exe, string archive, string formatName)
    {
        _exe = exe;
        _archive = archive;
        FormatName = formatName;
    }

    public static string? FindEngine()
    {
        string local = Path.Combine(AppContext.BaseDirectory, "7z.exe");
        if (File.Exists(local)) return local;
        local = Path.Combine(AppContext.BaseDirectory, "7za.exe");
        if (File.Exists(local)) return local;
        local = Path.Combine(AppContext.BaseDirectory, "tools", "7z.exe");
        if (File.Exists(local)) return local;
        local = Path.Combine(AppContext.BaseDirectory, "tools", "7za.exe");
        if (File.Exists(local)) return local;

        string localApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quiddre", "tools");
        foreach (var name in new[] { "7z.exe", "7za.exe" })
        {
            string p = Path.Combine(localApp, name);
            if (File.Exists(p)) return p;
        }

        foreach (var p in new[]
                 {
                     @"C:\Program Files\7-Zip\7z.exe",
                     @"C:\Program Files (x86)\7-Zip\7z.exe"
                 })
            if (File.Exists(p)) return p;

        return null;
    }

    public static SevenZipSource Open(string path)
    {
        string? exe = FindEngine();
        if (exe == null)
            throw new InvalidOperationException("这个格式需要 7-Zip 内核（7z.exe），当前没有找到。");

        var fmt = FormatDb.ByExt(path);
        var src = new SevenZipSource(exe, path, fmt?.Name ?? "压缩包");
        src.List();
        return src;
    }

    private void List()
    {
        var output = Run(new[] { "l", "-slt", "-sccUTF-8", "-ba", _archive });
        var blocks = output.Split(new[] { "\r\n\r\n", "\n\n" }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var block in blocks)
        {
            string? name = null, size = null, modified = null, folder = null, attr = null;
            foreach (var line in block.Split('\n'))
            {
                string t = line.Trim();
                if (t.StartsWith("Path = ")) name = t[7..];
                else if (t.StartsWith("Size = ")) size = t[7..];
                else if (t.StartsWith("Modified = ")) modified = t[11..];
                else if (t.StartsWith("Folder = ")) folder = t[9..];
                else if (t.StartsWith("Attributes = ")) attr = t[13..];
            }
            if (name == null || name.Length == 0) continue;
            if (name == _archive) continue;

            // -ba 模式下 7z 不输出 Folder 行，目录只能靠 Attributes 首位 D 判断
            bool isDir = folder?.StartsWith("+") == true ||
                         (attr != null && attr.Length > 0 && (attr[0] == 'D' || attr[0] == 'd'));
            _items.Add(new ArchiveItem
            {
                Path = name.Replace('\\', '/'),
                Size = long.TryParse(size, out var s) ? s : 0,
                IsDirectory = isDir,
                Modified = modified != null && DateTime.TryParse(modified, out var m) ? m : null
            });
        }

        // 单流格式（.Z 这类）7z 只报一条"整包"，条目名就是压缩包自己，会被过滤掉，
        // 结果列表是空的但又能解压。这里补一条占位条目，界面上才不会显示成空包。
        if (_items.Count == 0)
        {
            string stem = Path.GetFileNameWithoutExtension(_archive);
            if (stem.Length == 0) stem = "解压结果";
            _items.Add(new ArchiveItem { Path = stem, Size = 0 });
        }
    }

    public ExtractReport Extract(string destDir, ISet<string>? selected,
                                 IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
        var report = new ExtractReport();

        // -bsp1：把百分比写到 stderr，能实时反映进度
        var args = new List<string> { "x", "-y", "-bsp1", "-bso0", "-sccUTF-8", "-o" + destDir, _archive };
        if (selected != null)
            foreach (var s in selected) args.Add(s);

        progress?.Report(new ProgressInfo { Current = "正在解压…", Phase = "解压", Percent = 0 });

        int last = 0;
        var log = new StringBuilder();
        Run(args.ToArray(), ct, line =>
        {
            log.AppendLine(line);
            int pct = ParsePercent(line);
            if (pct >= 0 && pct != last)
            {
                last = pct;
                progress?.Report(new ProgressInfo
                {
                    Current = TrimProgressLine(line),
                    Phase = "解压",
                    Percent = Math.Clamp(pct, 0, 99)
                });
            }
        });

        string text = log.ToString();
        if (text.Contains("ERROR:", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Cannot open", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Can not open", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("解压失败：" + FirstError(text));

        report.Ok = Items.Count(i => !i.IsDirectory && (selected == null || selected.Contains(i.Path)));
        report.Directories = Items.Count(i => i.IsDirectory);
        progress?.Report(new ProgressInfo { Current = "完成", Phase = "解压", Percent = 100 });
        return report;
    }

    private static int ParsePercent(string line)
    {
        int i = line.IndexOf('%');
        if (i <= 0) return -1;
        int start = i - 1;
        while (start >= 0 && char.IsDigit(line[start])) start--;
        if (start == i - 1) return -1;
        return int.TryParse(line.AsSpan(start + 1, i - start - 1), out var v) ? v : -1;
    }

    private static string TrimProgressLine(string line)
    {
        string t = line.Replace("\b", "").Trim();
        int i = t.IndexOf('%');
        if (i >= 0) t = t[Math.Min(t.Length, i + 1)..].Trim();
        return t.Length > 120 ? t[..120] : t;
    }

    public byte[] ReadEntry(string entryPath)
    {
        var ms = new MemoryStream();
        var psi = new ProcessStartInfo(_exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in new[] { "e", "-so", "-sccUTF-8", _archive, entryPath }) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi)!;
        p.StandardOutput.BaseStream.CopyTo(ms);
        p.WaitForExit();
        return ms.ToArray();
    }

    /// <summary>跑 7z。stdout / stderr 都用异步读，避免大输出把管道堵死。</summary>
    private string Run(string[] args, CancellationToken? ct = null, Action<string>? onErrorLine = null)
    {
        var psi = new ProcessStartInfo(_exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) { lock (stdout) stdout.AppendLine(e.Data); } };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (stderr) stderr.AppendLine(e.Data);
            onErrorLine?.Invoke(e.Data);
        };

        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        while (!p.WaitForExit(200))
        {
            if (ct?.IsCancellationRequested == true)
            {
                try { p.Kill(true); } catch { }
                throw new OperationCanceledException();
            }
        }
        p.WaitForExit();   // 等异步读取把剩余缓冲读完
        return stdout + "\n" + stderr;
    }

    private static string FirstError(string text)
    {
        foreach (var line in text.Split('\n'))
            if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || line.Contains("Cannot", StringComparison.OrdinalIgnoreCase))
                return line.Trim();
        return "未知错误";
    }

    public void Dispose() { }
}
