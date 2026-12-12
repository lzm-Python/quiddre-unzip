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
            Items.Add(new ArchiveItem { Path = e.Name.Replace('\\', '/'), Size = e.Size, IsDirectory = false, Modified = null });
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
            if (selected != null && !selected.Contains(e.Name)) continue;

            byte[] data = _reader.Read(e);
            string target = Safety.Resolve(destDir, e.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, data);

            done += data.Length;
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

    public void Dispose() { }
}
