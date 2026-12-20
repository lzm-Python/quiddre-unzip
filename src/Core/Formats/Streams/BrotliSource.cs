using System.IO;
using System.IO.Compression;

namespace Quiddre.Core.Formats.Streams;

/// <summary>
/// .br（Brotli）单文件压缩流的读取入口。
/// .NET 自带 BrotliStream，所以不需要外部工具；打开时流式解到临时文件拿长度，
/// 之后按条目读、按条目取，内存占用只跟缓冲区有关，跟文件多大无关。
/// </summary>
public sealed class BrotliSource : IArchiveSource
{
    private readonly string _temp;
    private readonly string _name;
    private readonly long _size;

    public string FormatName => "BROTLI 压缩";
    public List<ArchiveItem> Items { get; } = new();

    private BrotliSource(string temp, string name, long size)
    {
        _temp = temp;
        _name = name;
        _size = size;
        Items.Add(new ArchiveItem { Path = name, Size = size, IsDirectory = false, Modified = null });
    }

    public static BrotliSource Open(string path, IProgress<ProgressInfo>? progress = null)
    {
        string temp = Path.Combine(Path.GetTempPath(), "quiddre-br-" + Guid.NewGuid().ToString("n") + ".tmp");
        long size;
        try
        {
            using (var src = File.OpenRead(path))
            using (var br = new BrotliStream(src, CompressionMode.Decompress))
            using (var dst = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                var buf = new byte[1 << 16];
                long done = 0, total = src.Length;
                int n;
                while ((n = br.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n);
                    done += n;
                    if (total > 0)
                        progress?.Report(new ProgressInfo
                        {
                            Current = Path.GetFileName(path),
                            Phase = "解压",
                            Percent = (int)Math.Min(99, done * 100 / Math.Max(1, total)),
                            DoneBytes = done,
                            TotalBytes = total
                        });
                }
                size = done;
            }
        }
        catch
        {
            try { File.Delete(temp); } catch { }
            throw;
        }

        string name = Path.GetFileName(path);
        if (name.EndsWith(".br", StringComparison.OrdinalIgnoreCase)) name = name[..^3];
        if (name.Length == 0) name = "解压结果";
        return new BrotliSource(temp, name, size);
    }

    public byte[] ReadEntry(string entryPath)
    {
        if (!entryPath.Replace('\\', '/').Equals(_name, StringComparison.Ordinal)) 
            throw new FileNotFoundException("包里没有这个文件：" + entryPath);
        if (_size > int.MaxValue) throw new InvalidOperationException("这个文件太大，用解压功能取，别一次读进内存");
        return File.ReadAllBytes(_temp);
    }

    public ExtractReport Extract(string destDir, ISet<string>? selected,
                                 IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
        var report = new ExtractReport();
        if (selected != null && !selected.Contains(_name)) return report;

        try
        {
            string target = EntryPath.Combine(destDir, EntryPath.Sanitize(_name));
            string? parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

            using (var src = File.OpenRead(_temp))
            using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                var buf = new byte[1 << 16];
                long done = 0;
                int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    dst.Write(buf, 0, n);
                    done += n;
                    progress?.Report(new ProgressInfo
                    {
                        Current = _name,
                        Phase = "解压",
                        Percent = _size > 0 ? (int)Math.Min(100, done * 100 / _size) : 100,
                        DoneBytes = done,
                        TotalBytes = _size
                    });
                }
            }
            report.Ok++;
        }
        catch (OperationCanceledException) { report.Cancelled = true; throw; }
        catch (Exception ex) { report.Fail(_name, ex.Message); }

        progress?.Report(new ProgressInfo { Phase = "解压", Percent = 100, DoneBytes = _size, TotalBytes = _size });
        return report;
    }

    public void Dispose()
    {
        try { if (File.Exists(_temp)) File.Delete(_temp); } catch { }
    }
}
