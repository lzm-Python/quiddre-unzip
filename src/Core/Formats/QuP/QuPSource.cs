using System.IO;
using System.Text;

namespace Quiddre.Core.Formats.QuP;

/// <summary>QUP 包在桌面版里的读取入口，接口与 ZIP 那套一致。</summary>
public sealed class QuPSource : IArchiveSource
{
    private readonly QuPReader _reader;

    public string FormatName => "QUP 压缩包";
    public List<ArchiveItem> Items { get; } = new();

    private QuPSource(QuPReader reader)
    {
        _reader = reader;
        foreach (var e in reader.Entries)
        {
            bool isDir = e.Name.EndsWith("/") || e.Name.EndsWith("\\");
            Items.Add(new ArchiveItem
            {
                Path = e.Name.Replace('\\', '/'),
                Size = e.Size,
                IsDirectory = isDir,
                Modified = null
            });
        }
    }

    public static QuPSource Open(string path)
    {
        var r = QuPReader.Open(path);
        return new QuPSource(r);
    }

    public byte[] ReadEntry(string entryPath)
    {
        string key = entryPath.Replace('\\', '/');
        var e = _reader.Entries.FirstOrDefault(x => x.Name.Replace('\\', '/') == key)
                ?? throw new FileNotFoundException("包里没有这个文件：" + entryPath);
        return _reader.Read(e);
    }

    public ExtractReport Extract(string destDir, ISet<string>? selected,
                                 IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
        var report = new ExtractReport();
        var gate = new ProgressGate(progress);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        long total = _reader.Entries.Sum(e => Math.Max(0, e.Size));
        long done = 0;
        int i = 0, count = _reader.Entries.Count;
        var buf = new byte[1 << 16];

        foreach (var e in _reader.Entries)
        {
            ct.ThrowIfCancellationRequested();
            i++;

            bool isDir = e.Name.EndsWith("/") || e.Name.EndsWith("\\");
            string rel = EntryPath.Sanitize(e.Name);
            if (rel.Length == 0) continue;

            try
            {
                if (isDir)
                {
                    string d = EntryPath.Combine(destDir, EntryPath.Unique(used, rel));
                    Directory.CreateDirectory(d);
                    report.Directories++;
                    continue;
                }

                if (selected != null && !selected.Contains(e.Name)) continue;

                string target = EntryPath.Combine(destDir, EntryPath.Unique(used, rel));
                string? parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                // 直接写目标文件：不落临时文件，大文件不会占双份空间
                using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16,
                                                FileOptions.SequentialScan))
                {
                    _reader.ExtractTo(e, dst, ct, buf);
                }
                report.Ok++;
            }
            catch (OperationCanceledException) { report.Cancelled = true; throw; }
            catch (Exception ex)
            {
                // 一个文件写不进去（名字怪、被占用、没权限）不该拖垮整包
                report.Fail(e.Name, ex.Message);
            }

            done += Math.Max(0, e.Size);
            gate.Report(new ProgressInfo
            {
                Current = e.Name,
                Phase = "解压",
                Percent = total > 0
                    ? (int)Math.Min(100, done * 100 / total)
                    : (count > 0 ? (int)(i * 100L / count) : 100),
                DoneBytes = done,
                TotalBytes = total
            });
        }

        gate.Report(new ProgressInfo { Phase = "解压", Percent = 100, DoneBytes = total, TotalBytes = total }, true);
        return report;
    }

    public void Dispose() => _reader.Dispose();
}
