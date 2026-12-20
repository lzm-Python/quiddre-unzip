using System.IO;
using System.IO.Compression;
using System.Text;

namespace Quiddre.Core.Formats.Unreal;

/// <summary>
/// 虚幻引擎的 .pak。文件尾 44/61 字节是 FPakInfo（魔数 5A 6F 12 E1），索引里有挂载点、条目名和每条的位置。
/// 不同引擎版本条目字段有出入，这里按“哪种排法正好把索引读完”来判断，不吃版本号。
/// </summary>
public sealed class UnrealPakSource : IArchiveSource
{
    private const uint Magic = 0x5A6F12E1;

    private sealed class Entry
    {
        public string Name = "";
        public long Offset;
        public long Size;         // 落盘大小（压缩后）
        public long Uncompressed;
        public int Method;        // 0=不压缩 1=Zlib 2=Gzip
        public bool Encrypted;
    }

    private readonly FileStream _fs;
    private readonly List<Entry> _entries;
    private readonly List<ArchiveItem> _items = new();

    public string FormatName { get; }
    public List<ArchiveItem> Items => _items;

    private UnrealPakSource(FileStream fs, List<Entry> entries, string name)
    {
        _fs = fs;
        _entries = entries;
        FormatName = name;
        foreach (var e in entries)
            _items.Add(new ArchiveItem { Path = e.Name, Size = e.Uncompressed, IsDirectory = false });
    }

    /// <summary>只看尾巴有没有 UE 的魔数，界面判断格式用。</summary>
    public static int? Probe(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            if (fs.Length < 44) return null;
            var tail = new byte[61];
            int want = (int)Math.Min(61, fs.Length);
            fs.Seek(fs.Length - want, SeekOrigin.Begin);
            int n = fs.Read(tail, 0, want);
            if (n >= 44 && BitConverter.ToUInt32(tail, n - 44) == Magic)
                return BitConverter.ToInt32(tail, n - 40);
            if (n >= 61 && BitConverter.ToUInt32(tail, n - 44) == Magic)
                return BitConverter.ToInt32(tail, n - 40);
        }
        catch { }
        return null;
    }

    public static UnrealPakSource Open(string path)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        try
        {
            if (fs.Length < 44) throw new InvalidDataException("文件太短，不是 UE Pak");
            long footerPos = fs.Length - 44;
            var f = new byte[44];
            fs.Seek(footerPos, SeekOrigin.Begin);
            fs.ReadExactly(f, 0, 44);
            uint magic = BitConverter.ToUInt32(f, 0);
            if (magic != Magic) throw new InvalidDataException("不是 UE Pak（尾巴没有 5A 6F 12 E1 魔数）");

            int version = BitConverter.ToInt32(f, 4);
            long indexOffset = BitConverter.ToInt64(f, 8);
            long indexSize = BitConverter.ToInt64(f, 16);
            // 61 字节的尾巴前面还有一个“索引是否加密”的字节（16 字节密钥 GUID + 1 字节标志）
            if (version >= 7 && fs.Length >= 61)
            {
                var g = new byte[61];
                fs.Seek(fs.Length - 61, SeekOrigin.Begin);
                fs.ReadExactly(g, 0, 61);
                if (g[16] != 0 && BitConverter.ToUInt32(g, 17) == Magic)
                    throw new InvalidDataException("这个 Pak 的索引是加密的（要游戏自己的密钥），暂不支持");
            }

            if (indexOffset < 0 || indexSize <= 0 || indexOffset + indexSize > fs.Length)
                throw new InvalidDataException("Pak 索引位置不对，文件可能被截断");

            var index = new byte[indexSize];
            fs.Seek(indexOffset, SeekOrigin.Begin);
            fs.ReadExactly(index, 0, index.Length);

            List<Entry>? entries = null;
            foreach (bool blocks in new[] { true, false })
            foreach (bool enc in new[] { true, false })
            foreach (bool ts in new[] { false, true })
            {
                entries = TryParse(index, indexOffset, version, ts, enc, blocks);
                if (entries != null) goto parsed;
            }
        parsed:
            if (entries == null) throw new InvalidDataException("Pak 索引读不通（可能是特殊定制版本）");

            return new UnrealPakSource(fs, entries, $"UE Pak 资源包（v{version}）");
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    private static string? ReadFString(byte[] b, ref int p)
    {
        if (p + 4 > b.Length) return null;
        int len = BitConverter.ToInt32(b, p);
        p += 4;
        if (len == 0) return "";
        if (len > 0)
        {
            if (p + len > b.Length) return null;
            int z = Array.IndexOf(b, (byte)0, p, len);
            int n = z >= 0 ? z - p : len;
            string s = Encoding.UTF8.GetString(b, p, n);
            p += len;
            return s.Any(c => c < 32) ? null : s;
        }
        int chars = -len;
        if (p + chars * 2 > b.Length) return null;
        string u = Encoding.Unicode.GetString(b, p, chars * 2);
        p += chars * 2;
        int zz = u.IndexOf('\0');
        u = zz >= 0 ? u[..zz] : u;
        return u.Any(c => c < 32) ? null : u;
    }

    private static List<Entry>? TryParse(byte[] b, long indexOffset, int version,
                                         bool hasTimestamp, bool hasEncrypted, bool hasBlocks)
    {
        try
        {
            int p = 0;
            string? mount = ReadFString(b, ref p);
            if (mount == null || p + 4 > b.Length) return null;
            int count = BitConverter.ToInt32(b, p);
            p += 4;
            if (count < 0 || count > 5_000_000) return null;

            var list = new List<Entry>(Math.Min(count, 100000));
            for (int i = 0; i < count; i++)
            {
                string? name = ReadFString(b, ref p);
                if (name == null) return null;

                if (p + 8 * 3 + 4 + 20 > b.Length) return null;
                long offset = BitConverter.ToInt64(b, p); p += 8;
                long size = BitConverter.ToInt64(b, p); p += 8;
                long uncompressed = BitConverter.ToInt64(b, p); p += 8;
                if (hasTimestamp) { if (p + 8 > b.Length) return null; p += 8; }
                int method = BitConverter.ToInt32(b, p); p += 4;
                p += 20; // Hash
                if (hasBlocks)
                {
                    if (p + 4 > b.Length) return null;
                    int bc = BitConverter.ToInt32(b, p); p += 4;
                    if (bc < 0 || bc > 100000) return null;
                    if (p + bc * 16 > b.Length) return null;
                    p += bc * 16;
                }
                if (hasEncrypted) { if (p + 1 > b.Length) return null; if (b[p] != 0) return null; p += 1; }

                if (offset < 0 || size < 0 || uncompressed < 0) return null;
                if (offset + size > indexOffset) return null;
                if (method < 0 || method > 8) return null;

                string full = (mount ?? "") + (name ?? "");
                full = full.TrimStart('/').Replace('\\', '/');
                // 挂载点常写成 ../../../项目名/Content/，前面这几段对用户没意义
                while (full.StartsWith("../", StringComparison.Ordinal)) full = full[3..];
                if (full.Length == 0) return null;
                list.Add(new Entry
                {
                    Name = full, Offset = offset, Size = size,
                    Uncompressed = uncompressed, Method = method
                });
            }

            // 索引必须被正好读完，差一个字节都说明这套排法不对
            if (p != b.Length) return null;
            return list.Count > 0 ? list : null;
        }
        catch { return null; }
    }

    private byte[] RawOf(Entry e)
    {
        var buf = new byte[e.Size];
        _fs.Seek(e.Offset, SeekOrigin.Begin);
        _fs.ReadExactly(buf, 0, buf.Length);
        return buf;
    }

    public byte[] ReadEntry(string entryPath)
    {
        var e = _entries.FirstOrDefault(x => x.Name == entryPath.Replace('\\', '/'))
                ?? throw new FileNotFoundException("包里没有这个文件：" + entryPath);

        if (e.Method == 0) return RawOf(e);

        var raw = RawOf(e);
        using var src = new MemoryStream(raw);
        Stream dec = e.Method == 2
            ? new GZipStream(src, CompressionMode.Decompress)
            : new ZLibStream(src, CompressionMode.Decompress);
        using (dec)
        {
            var outBuf = new MemoryStream((int)e.Uncompressed);
            dec.CopyTo(outBuf);
            return outBuf.ToArray();
        }
    }

    public ExtractReport Extract(string destDir, ISet<string>? selected,
                                 IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
        var report = new ExtractReport();
        var gate = new ProgressGate(progress);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        long total = _entries.Sum(e => Math.Max(0, e.Uncompressed));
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

                if (e.Method == 0)
                {
                    _fs.Seek(e.Offset, SeekOrigin.Begin);
                    long left = e.Size;
                    var buf = new byte[1 << 16];
                    using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
                    while (left > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        int n = _fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                        if (n <= 0) throw new EndOfStreamException("Pak 被截断");
                        dst.Write(buf, 0, n);
                        left -= n;
                    }
                }
                else
                {
                    var raw = RawOf(e);
                    using var src = new MemoryStream(raw);
                    Stream dec = e.Method == 2
                        ? new GZipStream(src, CompressionMode.Decompress)
                        : new ZLibStream(src, CompressionMode.Decompress);
                    using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
                    using (dec) dec.CopyTo(dst);
                }
                report.Ok++;
            }
            catch (OperationCanceledException) { report.Cancelled = true; throw; }
            catch (Exception ex) { report.Fail(e.Name, ex.Message); }

            done += Math.Max(0, e.Uncompressed);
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
