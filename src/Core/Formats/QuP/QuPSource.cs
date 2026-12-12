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

    public void Extract(string destDir, ISet<string>? selected, IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);
        long total = _reader.Entries.Sum(e => e.Size);
        long done = 0;
        int i = 0, count = _reader.Entries.Count;
        foreach (var e in _reader.Entries)
        {
            ct.ThrowIfCancellationRequested();
            i++;
            if (e.Name.EndsWith("/"))            // 空目录：建个目录就完事
            {
                try { Directory.CreateDirectory(Safety.Resolve(destDir, e.Name)); } catch (InvalidOperationException) { }
                continue;
            }
            if (selected != null && !selected.Contains(e.Name)) continue;

            string target = Safety.Resolve(destDir, e.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var dst = new FileStream(target + ".qpart", FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                _reader.ExtractTo(e, dst, ct);
            File.Move(target + ".qpart", target, true);

            done += e.Size;
            progress?.Report(new ProgressInfo
            {
                Current = e.Name,
                Phase = "解压",
                Percent = total > 0 ? (int)Math.Min(100, done * 100 / total) : (int)(i * 100L / count),
                DoneBytes = done,
                TotalBytes = total
            });
        }
    }

    public void Dispose() => _reader.Dispose();
}
