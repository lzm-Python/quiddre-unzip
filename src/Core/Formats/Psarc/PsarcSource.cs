using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Quiddre.Core.Formats.Psarc;

/// <summary>
/// 索尼 PlayStation 的 .psarc 归档（PS3 / PS4 / PS5 游戏资源包）。
/// 头部 32 字节：PSAR + 主次版本 + 压缩方式 + 数据起点 + 条目长度 + 条目数 + 块大小 + 标志。
/// 之后是条目表（每条 16 字节 MD5 + 块号 + 40 位原始大小 + 40 位偏移），再是每块的压缩长度表（u16）。
/// 0 号条目不是文件，是全包的文件名表（用 \0 或 \n 分隔）；文件名和条目靠「路径字符串的 MD5」对上。
/// 数据按块存，块可以是 zlib、oodle 压缩，或者原样（压缩长度 = 块大小）。
/// </summary>
public sealed class PsarcSource : IArchiveSource
{
    private sealed class Entry
    {
        public string Md5Hex = "";
        public int BlockIndex;
        public long Size;
        public long Offset;
        public string Name = "";
    }

    private readonly FileStream _fs;
    private readonly List<Entry> _entries;
    private readonly List<ArchiveItem> _items = new();
    private readonly ushort[] _zsize;
    private readonly int _blockSize;
    private readonly string _compression;
    private readonly string _path;

    public string FormatName { get; }
    public List<ArchiveItem> Items => _items;

    private PsarcSource(FileStream fs, List<Entry> entries, ushort[] zsize, int blockSize,
                        string compression, string formatName, string path)
    {
        _path = path;
        _fs = fs;
        _entries = entries;
        _zsize = zsize;
        _blockSize = blockSize;
        _compression = compression;
        FormatName = formatName;
        foreach (var e in entries)
            _items.Add(new ArchiveItem { Path = e.Name, Size = e.Size, IsDirectory = false });
    }

    public static PsarcSource Open(string path)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        try
        {
            if (fs.Length < 32) throw new InvalidDataException("文件太短，不是 PSARC");
            var br = new BinaryReader(fs, Encoding.ASCII, true);
            string magic = Encoding.ASCII.GetString(br.ReadBytes(4));
            if (magic == "DSAR")
                throw new NotSupportedException("这是被 DirectStorage 再包了一层的 PSARC（DSAR），这一层暂不支持，请先用支持 DSAR 的工具还原成 PSAR");
            if (magic != "PSAR") throw new InvalidDataException("不是 PSARC（开头没有 PSAR 标记）");

            int major = (br.ReadByte() << 8) | br.ReadByte();
            int minor = (br.ReadByte() << 8) | br.ReadByte();
            string comp = Encoding.ASCII.GetString(br.ReadBytes(4));
            long startOfData = ReadU32(br);
            int entrySize = (int)ReadU32(br);
            int count = (int)ReadU32(br);
            int blockSize = (int)ReadU32(br);
            ReadU32(br);                                  // 标志位，用不到

            if (entrySize < 30 || count <= 0 || count > 5_000_000)
                throw new InvalidDataException("PSARC 条目表读不通（可能已损坏）");
            if (startOfData <= 32 + (long)entrySize * count || startOfData > fs.Length)
                throw new InvalidDataException("PSARC 数据起点不对，文件可能被截断");
            if (blockSize <= 0) blockSize = 65536;

            bool oodle = comp.Equals("oodl", StringComparison.OrdinalIgnoreCase);
            bool zlib = comp.Equals("zlib", StringComparison.OrdinalIgnoreCase);
            if (!oodle && !zlib && !comp.Equals("lzma", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("这个 PSARC 的压缩方式不认识：" + comp);

            var entries = new List<Entry>(count);
            for (int i = 0; i < count; i++)
            {
                var md5 = br.ReadBytes(16);
                int blockIndex = (int)ReadU32(br);
                long size = ((long)br.ReadByte() << 32) | ReadU32(br);
                long offset = ((long)br.ReadByte() << 32) | ReadU32(br);
                if (entrySize > 30) br.ReadBytes(entrySize - 30);
                entries.Add(new Entry { Md5Hex = Convert.ToHexString(md5), BlockIndex = blockIndex, Size = size, Offset = offset });
            }

            int blockCount = (int)((startOfData - 32 - (long)entrySize * count) / 2);
            var zsize = new ushort[Math.Max(0, blockCount)];
            for (int i = 0; i < zsize.Length; i++)
                zsize[i] = (ushort)((br.ReadByte() << 8) | br.ReadByte());

            var src = new PsarcSource(fs, entries, zsize, blockSize, oodle ? "oodl" : comp.ToLowerInvariant(),
                                      "PSARC 归档（PS" + major + "." + minor + "，" + (oodle ? "Oodle" : comp.ToLowerInvariant()) + "）", path);
            src.LoadNames();
            return src;
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    private static long ReadU32(BinaryReader br)
    {
        return ((long)br.ReadByte() << 24) | ((long)br.ReadByte() << 16) | ((long)br.ReadByte() << 8) | br.ReadByte();
    }

    /// <summary>0 号条目是文件名表，按 MD5 对回每个条目。</summary>
    private void LoadNames()
    {
        var byHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>();
        try
        {
            var file0 = _entries[0];
            if (file0.Size > 0 && file0.Offset > 0)
            {
                var raw = ReadEntryData(file0);
                string text = Encoding.UTF8.GetString(raw);
                foreach (var n in text.Split(new[] { '\0', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string clean = n.Replace('\\', '/').TrimStart('/');
                    if (clean.Length == 0) continue;
                    names.Add(clean);
                    foreach (var variant in new[] { clean, clean.ToUpperInvariant(), clean.ToLowerInvariant() })
                    {
                        string h = Md5Hex(variant);
                        if (!byHash.ContainsKey(h)) byHash[h] = clean;
                    }
                }
            }
        }
        catch { /* 文件名表坏了就当没有，下面用哈希兜底 */ }

        for (int i = 1; i < _entries.Count; i++)
        {
            var e = _entries[i];
            if (byHash.TryGetValue(e.Md5Hex, out var name))
                e.Name = name;
            else
                e.Name = "_未知文件名/" + e.Md5Hex.ToLowerInvariant() + ".bin";
        }

        // 0 号条目本身是名字表，不作为文件列出
        _entries.RemoveAt(0);
        _items.Clear();
        foreach (var e in _entries)
            _items.Add(new ArchiveItem { Path = e.Name, Size = e.Size, IsDirectory = false });
    }

    private static string Md5Hex(string s)
    {
        return Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(s)));
    }

    /// <summary>读一个块。raw=true 表示这块在包里是原样存的（表里长度为 0）。</summary>
    private byte[] ReadBlock(long offset, long size, int storedLen, bool raw)
    {
        if (raw)
        {
            var plain = new byte[size];
            _fs.Seek(offset, SeekOrigin.Begin);
            int r = 0;
            while (r < plain.Length)
            {
                int n = _fs.Read(plain, r, plain.Length - r);
                if (n <= 0) throw new EndOfStreamException("归档被截断");
                r += n;
            }
            return plain;
        }

        var packed = new byte[storedLen];
        _fs.Seek(offset, SeekOrigin.Begin);
        int read = 0;
        while (read < packed.Length)
        {
            int n = _fs.Read(packed, read, packed.Length - read);
            if (n <= 0) throw new EndOfStreamException("归档被截断");
            read += n;
        }

        if (_compression == "oodl")
        {
            var plain = new byte[size];
            int got = Formats.Unreal.OodleDecoder.Decompress(packed, packed.Length, plain, plain.Length, _path);
            if (got <= 0) throw new NotSupportedException(Formats.Unreal.OodleDecoder.HelpText(_path));
            return got == plain.Length ? plain : plain[..got];
        }

        using var input = new MemoryStream(packed);
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream((int)size);
        z.CopyTo(output);
        return output.ToArray();
    }

    private byte[] ReadEntryData(Entry e)
    {
        var result = new MemoryStream(e.Size > 0 && e.Size < int.MaxValue ? (int)e.Size : 1 << 16);
        long left = e.Size;
        long offset = e.Offset;
        int zi = e.BlockIndex;
        while (left > 0)
        {
            int csize = zi < _zsize.Length ? _zsize[zi++] : 0;
            bool raw = csize == 0;
            int stored = raw ? _blockSize : csize;
            if (!raw && csize == e.Size)
            {
                // 整个文件就一块，而且块大小正好等于文件大小
                var all = ReadBlock(offset, e.Size, stored, false);
                result.Write(all, 0, all.Length);
                break;
            }
            long want = Math.Min(_blockSize, left);
            var part = ReadBlock(offset, want, stored, raw);
            int take = (int)Math.Min(part.Length, left);   // 最后一块末尾的补零要砍掉
            result.Write(part, 0, take);
            offset += stored;
            left -= want;
        }
        return result.ToArray();
    }

    private Entry Find(string path)
    {
        string key = path.Replace('\\', '/');
        return _entries.FirstOrDefault(e => e.Name == key)
               ?? throw new FileNotFoundException("包里没有这个文件：" + path);
    }

    public byte[] ReadEntry(string entryPath) => ReadEntryData(Find(entryPath));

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

                var data = ReadEntryData(e);
                File.WriteAllBytes(target, data);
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

