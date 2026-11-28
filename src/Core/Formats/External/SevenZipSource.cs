using System.Diagnostics;
using System.IO;
using System.Text;

namespace Quiddre.Core.Formats.External;

/// <summary>调用随包的 7z.exe / 7za.exe，覆盖 ISO、CAB、WIM、MSI 等格式。</summary>
public sealed class SevenZipSource : ICompareResolution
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
            string? name = null, size = null, modified = null, folder = null;
            foreach (var line in block.Split('\n'))
            {
                string t = line.Trim();
                if (t.StartsWith("Path = ")) name = t[7..];
                else if (t.StartsWith("Size = ")) size = t[7..];
                else if (t.StartsWith("Modified = ")) modified = t[11..];
                else if (t.StartsWith("Folder = ")) folder = t[9..];
            }
            if (name == null || name.Length == 0) continue;
            if (name == _archive) continue;

            bool isDir = folder?.StartsWith("+") == true;
            _items.Add(new ArchiveItem
            {
                Path = name.Replace('\\', '/'),
                Size = long.TryParse(size, out var s) ? s : 0,
                IsDirectory = isDir,
                Modified = modified != null && DateTime.TryParse(modified, out var m) ? m : null
            });
            if (isDir) continue;
        }
    }

    public void Extract(string destDir, ISet<string>? selected, IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);
        var args = new List<string> { "x", "-y", "-sccUTF-8", "-o" + destDir, _archive };
        if (selected != null)
            foreach (var s in selected) args.Add(s);

        progress?.Report(new ProgressInfo { Current = "正在解压…", Percent = 0 });
        var result = Run(args.ToArray(), ct);
        progress?.Report(new ProgressInfo { Current = "完成", Percent = 100 });

        // 7-Zip 报错时抛出
        if (result.Contains("ERROR:", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("Cannot open", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("解压失败：" + FirstError(result));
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

    private string Run(string[] args, CancellationToken? ct = null)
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

        using var p = Process.Start(psi)!;
        string stdout = p.StandardOutput.ReadToEnd();
        string err = p.StandardError.ReadToEnd();
        while (!p.WaitForExit(300))
        {
            if (ct?.IsCancellationRequested == true)
            {
                try { p.Kill(); } catch { }
                throw new OperationCanceledException();
            }
        }
        return stdout + "\n" + err;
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
