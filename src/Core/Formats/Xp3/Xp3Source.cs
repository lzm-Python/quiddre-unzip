using System.IO;
using System.IO.Compression;
using System.Text;

namespace Quiddre.Core.Formats.Xp3;

/// <summary>
/// KiriKiri（吉里吉里）的 .xp3 资源包。
/// 结构：10 字节魔数 → 版本标记 0x17 → 次版本(u32) → 0x80 → 索引偏移(u64) → 索引起点(u64)。
/// 索引本身可整体 zlib 压缩；里面是一串「u32 键 + u64 长度 + 数据」的块，
/// 只有 File 块有用，File 里面再套 info（名字、大小、是否保护）、segm（分段数据）、time（时间戳）。
/// 文件内容被切成若干段，每段可单独 zlib 压缩。
/// </summary>
public sealed class Xp3Source : IArchiveSource
{
    private sealed class Seg
    {
        public bool Compressed;
        public long Start;
        public long Size;        // 解开后大小
        public long ArchiveSize; // 包里实际长度
    }

    private sealed class Entry
    {
        public string Name = "";
        public long Size;
        public bool Protected;
        public List<Seg> Segs = new();
    }

    private readonly FileStream _fs;
    private readonly List<Entry> _entries;
    private readonly List<ArchiveItem> _items = new();

    public string FormatName { get; }
    public List<ArchiveItem> Items => _items;

    private Xp3Source(FileStream fs, List<Entry> entries, string formatName)
    {
        _fs = fs;
        _entries = entries;
        FormatName = formatName;
        foreach (var e in entries)
            _items.Add(new ArchiveItem { Path = e.Name, Size = e.Size, IsDirectory = false });
    }

    public static Xp3Source Open(string path)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        try
        {
            if (fs.Length < 32) throw new InvalidDataException("文件太短，不是 XP3 资源包");
            var br = new BinaryReader(fs, Encoding.UTF8, true);
            byte[] magic = br.ReadBytes(10);
            byte[] want = { 0x58, 0x50, 0x33, 0x0D, 0x0A, 0x20, 0x0A, 0x1A, 0x8B, 0x67 };
            for (int i = 0; i < 10; i++)
                if (magic[i] != want[i]) throw new InvalidDataException("不是 XP3 资源包（开头没有 XP3 魔数）");

            br.ReadByte();                     // 版本字节，内容不重要
            ulong mark = br.ReadUInt64();
            long indexStart;
            string version;
            if (mark == 0x17)
            {
                uint minor = br.ReadUInt32();
                if (br.ReadByte() != 0x80) throw new InvalidDataException("XP3 头部格式不认识");
                long rel = (long)br.ReadUInt64();   // 相对当前位置的索引偏移
                indexStart = (long)br.ReadUInt64();
                version = "XP3 v" + (minor + 1);
            }
            else
            {
                indexStart = (long)mark;            // 老版本：直接是索引起点
                version = "XP3 旧版";
            }

            if (indexStart <= 0 || indexStart >= fs.Length)
                throw new InvalidDataException("XP3 索引位置不对，文件可能被截断");

            fs.Seek(indexStart, SeekOrigin.Begin);
            bool compressed = br.ReadByte() != 0;
            long size = (long)br.ReadUInt64();
            byte[] blob;
            if (compressed)
            {
                long original = (long)br.ReadUInt64();
                if (size <= 0 || size > fs.Length) throw new InvalidDataException("XP3 索引长度不对");
                var raw = br.ReadBytes((int)size);
                blob = Zlib(raw, (int)original);
            }
            else
            {
                if (size <= 0 || indexStart + size > fs.Length) throw new InvalidDataException("XP3 索引长度不对");
                blob = br.ReadBytes((int)size);
            }

            var entries = new List<Entry>();
            ParseChunks(blob, entries);
            if (entries.Count == 0) throw new InvalidDataException("XP3 里没有读到任何文件条目");
            return new Xp3Source(fs, entries, "KiriKiri XP3 资源包（" + version + "）");
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    private static byte[] Zlib(byte[] data, int expect)
    {
        using var input = new MemoryStream(data);
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream(expect > 0 ? expect : 1 << 16);
        z.CopyTo(output);
        return output.ToArray();
    }

    private static void ParseChunks(byte[] blob, List<Entry> entries)
    {
        int p = 0;
        while (p + 12 <= blob.Length)
        {
            uint key = BitConverter.ToUInt32(blob, p);
            long len = (long)BitConverter.ToUInt64(blob, p + 4);
            p += 12;
            if (len < 0 || p + len > blob.Length) break;
            if (key == 0x656C6946)                    // "File"
                entries.Add(ParseFile(blob, p, (int)len));
            p += (int)len;
        }
    }

    private static Entry ParseFile(byte[] blob, int start, int len)
    {
        var e = new Entry();
        int p = start, end = start + len;
        while (p + 12 <= end)
        {
            uint key = BitConverter.ToUInt32(blob, p);
            long size = (long)BitConverter.ToUInt64(blob, p + 4);
            p += 12;
            if (size < 0 || p + size > end) break;
            int at = p;

            if (key == 0x6F666E69)                    // "info"
            {
                uint flags = BitConverter.ToUInt32(blob, at);
                e.Protected = (flags & 0x80000000u) != 0;
                e.Size = (long)BitConverter.ToUInt64(blob, at + 4);
                if (at + 22 <= p + size)
                {
                    int nameLen = BitConverter.ToUInt16(blob, at + 20);
                    int off = at + 22;
                    if (off + nameLen * 2 <= p + size)
                        e.Name = Encoding.Unicode.GetString(blob, off, nameLen * 2);
                }
            }
            else if (key == 0x6D676573)               // "segm"
            {
                int n = (int)(size / 28);
                for (int i = 0; i < n; i++)
                {
                    int q = at + i * 28;
                    e.Segs.Add(new Seg
                    {
                        Compressed = BitConverter.ToUInt32(blob, q) != 0,
                        Start = (long)BitConverter.ToUInt64(blob, q + 4),
                        Size = (long)BitConverter.ToUInt64(blob, q + 12),
                        ArchiveSize = (long)BitConverter.ToUInt64(blob, q + 20)
                    });
                }
            }
            p += (int)size;
        }
        e.Name = e.Name.Replace('\\', '/');
        return e;
    }

    private Entry Find(string path)
    {
        string key = path.Replace('\\', '/');
        return _entries.FirstOrDefault(e => e.Name == key)
               ?? throw new FileNotFoundException("包里没有这个文件：" + path);
    }

    private byte[] ReadSeg(Seg s)
    {
        var raw = new byte[s.ArchiveSize];
        _fs.Seek(s.Start, SeekOrigin.Begin);
        int read = 0;
        while (read < raw.Length)
        {
            int n = _fs.Read(raw, read, raw.Length - read);
            if (n <= 0) throw new EndOfStreamException("包被截断，读不到完整分段");
            read += n;
        }
        return s.Compressed ? Zlib(raw, (int)s.Size) : raw;
    }

    public byte[] ReadEntry(string entryPath)
    {
        var e = Find(entryPath);
        if (e.Protected) throw new NotSupportedException("这个文件在包里是加密的（保护标记），需要游戏自带的密钥，暂不支持");
        using var ms = new MemoryStream(e.Size > 0 ? (int)e.Size : 1024);
        foreach (var s in e.Segs)
        {
            var part = ReadSeg(s);
            ms.Write(part, 0, part.Length);
        }
        return ms.ToArray();
    }

    public ExtractReport Extract(string destDir, ISet<string>? selected,
                                 IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
        var report = new ExtractReport();
        var gate = new ProgressGate(progress);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        long total = _entries.Sum(e => Math.Max(0, e.Size));
        long done = 0;
        int i = 0, count = _entries.Count;

        foreach (var e in _entries)
        {
            ct.ThrowIfCancellationRequested();
            i++;

            string rel = EntryPath.Sanitize(e.Name);
            if (rel.Length == 0) continue;
            if (selected != null && !selected.Contains(e.Name)) continue;

            try
            {
                string target = EntryPath.Combine(destDir, EntryPath.Unique(used, rel));
                string? parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                if (e.Protected)
                    throw new NotSupportedException("这个文件是加密的（保护标记）");

                using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16,
                                                FileOptions.SequentialScan))
                {
                    foreach (var s in e.Segs)
                    {
                        ct.ThrowIfCancellationRequested();
                        var part = ReadSeg(s);
                        dst.Write(part, 0, part.Length);
                    }
                }
                report.Ok++;
            }
            catch (OperationCanceledException) { report.Cancelled = true; throw; }
            catch (Exception ex) { report.Fail(e.Name, ex.Message); }

            done += Math.Max(0, e.Size);
            gate.Report(new ProgressInfo
            {
                Current = e.Name,
                Phase = "解压",
                Percent = total > 0 ? (int)Math.Min(100, done * 100 / total)
                                    : (count > 0 ? (int)(i * 100L / count) : 100),
                DoneBytes = done,
                TotalBytes = total
            });
        }

        gate.Report(new ProgressInfo { Phase = "解压", Percent = 100, DoneBytes = total, TotalBytes = total }, true);
        return report;
    }

    public void Dispose() => _fs.Dispose();
}

