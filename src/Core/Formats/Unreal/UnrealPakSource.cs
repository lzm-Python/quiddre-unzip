using System.IO;
using System.IO.Compression;
using System.Text;

namespace Quiddre.Core.Formats.Unreal;

/// <summary>
/// 虚幻引擎的 .pak。文件尾是 FPakInfo（魔数 5A 6F 12 E1），索引里是挂载点、条目名和每条的位置。
///
/// 这里按引擎源码（Engine/Source/Runtime/PakFile）分两套走：
///   v1~v9  老式：索引里直接是 [名字][偏移][大小][未压缩大小][哈希][方法][标志][块大小][块表]
///   v10~v11 新式：主索引只有"编码过的条目"（12 字节紧凑位域），名字在另一块
///                Full Directory Index 里，位置靠目录索引反查。引擎 4.25 之后就都是这套。
///
/// 另外两点是真实文件教我的：FPakInfo 后面还跟着 4×32 字节的压缩方法名表（v8+），文件尾还可能补零，
/// 所以魔数要往回扫，不能死认"倒数第 44 字节"。
/// </summary>
public sealed class UnrealPakSource : IArchiveSource
{
    private const uint Magic = 0x5A6F12E1;

    private sealed class Entry
    {
        public string Name = "";
        public long Offset;
        public long Size;          // 落盘大小（不含条头）
        public long Uncompressed;
        public int Method;         // 0=不压缩，其它是压缩方法名表的序号
        public bool Encrypted;
        public int BlockCount;
        public long BlockSize;
    }

    private readonly FileStream _fs;
    private readonly List<Entry> _entries;
    private readonly string[] _methods;
    private readonly List<ArchiveItem> _items = new();

    public string FormatName { get; }
    public List<ArchiveItem> Items => _items;

    private readonly int _version;

    private UnrealPakSource(FileStream fs, List<Entry> entries, string[] methods, string name, int version)
    {
        _fs = fs;
        _entries = entries;
        _methods = methods;
        _version = version;
        FormatName = name;
        foreach (var e in entries)
            _items.Add(new ArchiveItem { Path = e.Name, Size = e.Uncompressed, IsDirectory = false });
    }

    /// <summary>回头扫一段找魔数，找到就返回版本号；界面判断格式用。</summary>
    public static int? Probe(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            if (fs.Length < 44) return null;
            long magic = FindMagic(fs);
            if (magic < 0) return null;
            var b8 = new byte[8];
            fs.Seek(magic + 4, SeekOrigin.Begin);
            fs.ReadExactly(b8, 0, 4);
            int ver = BitConverter.ToInt32(b8, 0);
            if (ver < 1 || ver > 12) return null;
            fs.Seek(magic + 8, SeekOrigin.Begin);
            fs.ReadExactly(b8, 0, 8);
            long idxOff = BitConverter.ToInt64(b8, 0);
            fs.Seek(magic + 16, SeekOrigin.Begin);
            fs.ReadExactly(b8, 0, 8);
            long idxSize = BitConverter.ToInt64(b8, 0);
            if (idxOff <= 0 || idxSize <= 0 || idxOff + idxSize > fs.Length) return null;
            return ver;
        }
        catch { return null; }
    }

    /// <summary>从文件尾往回找 FPakInfo 的魔数位置。魔数前面有多少字节随版本变，所以先只认魔数。</summary>
    private static long FindMagic(FileStream fs)
    {
        int window = (int)Math.Min(4096, fs.Length);
        var buf = new byte[window];
        fs.Seek(fs.Length - window, SeekOrigin.Begin);
        fs.ReadExactly(buf, 0, window);
        for (int i = window - 44; i >= 0; i--)
        {
            if (BitConverter.ToUInt32(buf, i) != Magic) continue;
            int ver = BitConverter.ToInt32(buf, i + 4);
            if (ver < 1 || ver > 12) continue;
            long off = BitConverter.ToInt64(buf, i + 8);
            long size = BitConverter.ToInt64(buf, i + 16);
            if (off <= 0 || size <= 0 || off + size > fs.Length) continue;
            return fs.Length - window + i;
        }
        return -1;
    }

    public static UnrealPakSource Open(string path)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        try
        {
            if (fs.Length < 44) throw new InvalidDataException("文件太短，不是 UE Pak");
            long magic = FindMagic(fs);
            if (magic < 0) throw new InvalidDataException("不是 UE Pak（文件尾找不到 5A 6F 12 E1）");

            fs.Seek(magic, SeekOrigin.Begin);
            var head = new byte[Math.Min(44 + 128, fs.Length - magic)];
            fs.ReadExactly(head, 0, head.Length);

            int version = BitConverter.ToInt32(head, 4);
            long indexOffset = BitConverter.ToInt64(head, 8);
            long indexSize = BitConverter.ToInt64(head, 16);

            // 魔数前面随版本变长：v7 起 16 字节密钥 GUID，v4 起 1 字节"索引是否加密"
            long flagPos = magic - 1 - (version >= 7 ? 16 : 0);
            bool encryptedIndex = false;
            if (version >= 4 && flagPos >= 0)
            {
                fs.Seek(flagPos, SeekOrigin.Begin);
                encryptedIndex = fs.ReadByte() != 0;
            }
            if (encryptedIndex) throw new InvalidDataException("这个 Pak 的索引是加密的（要游戏自己的密钥），暂不支持");
            if (indexOffset < 0 || indexSize <= 0 || indexOffset + indexSize > fs.Length)
                throw new InvalidDataException("Pak 索引位置不对，文件可能被截断");

            // v8 起，FPakInfo 后面跟 4×32 字节的压缩方法名表
            var methods = new string[4];
            for (int i = 0; i < 4; i++)
            {
                int at = 44 + i * 32;
                if (at + 32 > head.Length) { methods[i] = ""; continue; }
                int z = Array.IndexOf(head, (byte)0, at, 32);
                int n = z >= 0 ? z - at : 32;
                methods[i] = Encoding.ASCII.GetString(head, at, n).Trim();
            }
            if (version >= 10) methods[0] = "";

            var index = new byte[indexSize];
            fs.Seek(indexOffset, SeekOrigin.Begin);
            fs.ReadExactly(index, 0, index.Length);

            List<Entry> entries = version >= 10
                ? ParseModern(fs, index, indexOffset, version)
                : ParseLegacy(index, indexOffset, version);

            if (entries.Count == 0) throw new InvalidDataException("Pak 索引里没有条目");
            return new UnrealPakSource(fs, entries, methods, $"UE Pak 资源包（v{version}）", version);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    // ---------- 索引 ----------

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

    /// <summary>v10 以上：主索引 + 目录索引反查文件名。</summary>
    private static List<Entry> ParseModern(FileStream fs, byte[] b, long indexOffset, int version)
    {
        int p = 0;
        string? mount = ReadFString(b, ref p) ?? throw new InvalidDataException("Pak 索引读不通（挂载点）");
        if (p + 4 > b.Length) throw new InvalidDataException("Pak 索引读不通（条目数）");
        int numEntries = BitConverter.ToInt32(b, p); p += 4;
        if (numEntries < 0 || numEntries > 5_000_000) throw new InvalidDataException("Pak 条目数异常");
        p += 8;   // PathHashSeed

        long dirOffset = -1, dirSize = 0;
        for (int k = 0; k < 2; k++)
        {
            if (p + 4 > b.Length) throw new InvalidDataException("Pak 索引读不通（二级索引标志）");
            int has = BitConverter.ToInt32(b, p); p += 4;
            if (has == 0) continue;
            if (p + 36 > b.Length) throw new InvalidDataException("Pak 索引读不通（二级索引头）");
            long off = BitConverter.ToInt64(b, p);
            long size = BitConverter.ToInt64(b, p + 8);
            p += 36;
            if (k == 1) { dirOffset = off; dirSize = size; }
        }

        if (p + 4 > b.Length) throw new InvalidDataException("Pak 索引读不通（编码条目数）");
        int encLen = BitConverter.ToInt32(b, p); p += 4;
        if (encLen < 0 || p + encLen > b.Length) throw new InvalidDataException("Pak 编码条目长度异常");
        int encStart = p;
        p += encLen;

        if (p + 4 > b.Length) throw new InvalidDataException("Pak 索引读不通（列表条目数）");
        int filesNum = BitConverter.ToInt32(b, p); p += 4;
        if (filesNum < 0 || filesNum > 5_000_000) throw new InvalidDataException("Pak 列表条目数异常");

        var listed = new List<Entry>(filesNum);
        for (int i = 0; i < filesNum; i++)
        {
            var e = ReadEntryFields(b, ref p, version, indexOffset);
            if (e == null) throw new InvalidDataException("Pak 列表条目读不通");
            listed.Add(e);
        }

        if (dirOffset <= 0 || dirSize <= 0) throw new InvalidDataException("这个 Pak 没有目录索引，读不出文件名");
        if (dirOffset + dirSize > fs.Length) throw new InvalidDataException("Pak 目录索引越界");

        var dirBlob = new byte[dirSize];
        fs.Seek(dirOffset, SeekOrigin.Begin);
        fs.ReadExactly(dirBlob, 0, dirBlob.Length);

        int q = 0;
        if (q + 4 > dirBlob.Length) throw new InvalidDataException("Pak 目录索引读不通");
        int dirCount = BitConverter.ToInt32(dirBlob, q); q += 4;
        if (dirCount < 0 || dirCount > 1_000_000) throw new InvalidDataException("Pak 目录数异常");

        var result = new List<Entry>(numEntries > 0 ? numEntries : 16);
        string mountClean = (mount ?? "").Replace('\\', '/');
        for (int d = 0; d < dirCount; d++)
        {
            string? dir = ReadFString(dirBlob, ref q);
            if (dir == null) throw new InvalidDataException("Pak 目录名读不通");
            if (q + 4 > dirBlob.Length) throw new InvalidDataException("Pak 目录索引读不通（文件数）");
            int fileCount = BitConverter.ToInt32(dirBlob, q); q += 4;
            if (fileCount < 0 || fileCount > 5_000_000) throw new InvalidDataException("Pak 目录里的文件数异常");

            for (int i = 0; i < fileCount; i++)
            {
                string? name = ReadFString(dirBlob, ref q);
                if (name == null) throw new InvalidDataException("Pak 文件名读不通");
                if (q + 4 > dirBlob.Length) throw new InvalidDataException("Pak 文件位置读不通");
                int loc = BitConverter.ToInt32(dirBlob, q); q += 4;

                Entry e;
                if (loc >= 0)
                {
                    // 指向编码条目区
                    if (encStart + loc + 4 > b.Length) throw new InvalidDataException("Pak 编码条目越界");
                    int ep = encStart + loc;
                    e = DecodeEncoded(b, ref ep, version) ?? throw new InvalidDataException("Pak 编码条目解不开");
                }
                else
                {
                    int idx = -(loc + 1);
                    if (idx < 0 || idx >= listed.Count) throw new InvalidDataException("Pak 列表序号越界");
                    e = listed[idx];
                }

                if (e.Offset + e.Size > indexOffset) throw new InvalidDataException("Pak 条目位置越界，文件可能被改过");
                e.Name = JoinPath(mountClean, dir, name);
                if (e.Name.Length == 0) continue;
                result.Add(e);
            }
        }
        return result;
    }

    /// <summary>v9 以下：索引里直接写全字段，名字也在其中。</summary>
    private static List<Entry> ParseLegacy(byte[] b, long indexOffset, int version)
    {
        // 挂载点按规范是"字符数+1"（含结尾空字符）。有些老工具会把结尾多算两字节，
        // 所以不盲信这个长度：±4 内找一个能让后面的条目数、条目名、条目字段都说得通的位置。
        int declared = b.Length >= 4 ? BitConverter.ToInt32(b, 0) : -1;
        int countPos = -1;
        foreach (int delta in new[] { 0, -1, -2, -3, 1, 2, -4, 3, 4 })
        {
            int q = 4 + declared + delta;
            if (declared <= 0 || q < 4 || q + 8 > b.Length) continue;
            int c = BitConverter.ToInt32(b, q);
            if (c < 1 || c > 5_000_000) continue;
            int q2 = q + 4;
            string? first = ReadFString(b, ref q2);
            if (first == null || first.Length == 0) continue;
            if (ReadEntryFields(b, ref q2, version, indexOffset) == null) continue;
            countPos = q;
            break;
        }
        if (countPos < 0) throw new InvalidDataException("Pak 索引读不通（挂载点或条目名）");

        int mp = 4;
        string mount = ReadFString(b, ref mp) ?? "";
        int count = BitConverter.ToInt32(b, countPos);
        int p = countPos + 4;

        var list = new List<Entry>(Math.Min(count, 100000));
        for (int i = 0; i < count; i++)
        {
            string? name = ReadFString(b, ref p);
            if (name == null) throw new InvalidDataException("Pak 条目名读不通");
            var e = ReadEntryFields(b, ref p, version, indexOffset);
            if (e == null) throw new InvalidDataException("Pak 条目读不通");
            e.Name = JoinPath(mount.Replace('\\', '/'), "", name);
            list.Add(e);
        }
        return list;
    }

    /// <summary>读一个完整的 FPakEntry（老式索引里的那种排法）。</summary>
    private static Entry? ReadEntryFields(byte[] b, ref int p, int version, long indexOffset)
    {
        if (p + 8 * 3 + 4 + 20 > b.Length) return null;
        var e = new Entry { Offset = BitConverter.ToInt64(b, p) };
        p += 8;
        e.Size = BitConverter.ToInt64(b, p);
        p += 8;
        e.Uncompressed = BitConverter.ToInt64(b, p);
        p += 8;
        p += 20;                                            // 哈希
        e.Method = BitConverter.ToInt32(b, p); p += 4;       // v8 前是"压缩方法"，v8 起是方法表序号
        if (version >= 3)
        {
            if (p + 5 > b.Length) return null;
            p += 1;                                          // 标志
            e.BlockSize = BitConverter.ToUInt32(b, p); p += 4;
            if (version >= 8 && e.Method != 0)
            {
                if (p + 4 > b.Length) return null;
                int bc = BitConverter.ToInt32(b, p); p += 4;
                if (bc < 0 || bc > 100000 || p + bc * 16 > b.Length) return null;
                e.BlockCount = bc;
                p += bc * 16;
            }
        }
        if (version < 2) { if (p + 8 > b.Length) return null; p += 8; }   // 老版本时间戳
        if (e.Offset < 0 || e.Size < 0 || e.Uncompressed < 0) return null;
        if (e.Offset + e.Size > indexOffset) return null;
        return e;
    }

    /// <summary>v10 的紧凑条目：4 字节位域 + 按需的 32/64 位字段。</summary>
    private static Entry? DecodeEncoded(byte[] b, ref int p, int version)
    {
        if (p + 4 > b.Length) return null;
        uint bits = BitConverter.ToUInt32(b, p); p += 4;
        var e = new Entry
        {
            Method = (int)((bits >> 23) & 0x3F),
            Encrypted = (bits & (1u << 22)) != 0,
            BlockCount = (int)((bits >> 6) & 0xFFFF),
            BlockSize = 1L << (int)(bits & 0x3F)
        };

        bool off32 = (bits & (1u << 31)) != 0;
        bool unc32 = (bits & (1u << 30)) != 0;
        bool size32 = (bits & (1u << 29)) != 0;

        if (off32) { if (p + 4 > b.Length) return null; e.Offset = BitConverter.ToUInt32(b, p); p += 4; }
        else { if (p + 8 > b.Length) return null; e.Offset = BitConverter.ToInt64(b, p); p += 8; }

        if (unc32) { if (p + 4 > b.Length) return null; e.Uncompressed = BitConverter.ToUInt32(b, p); p += 4; }
        else { if (p + 8 > b.Length) return null; e.Uncompressed = BitConverter.ToInt64(b, p); p += 8; }

        if (e.Method != 0)
        {
            if (size32) { if (p + 4 > b.Length) return null; e.Size = BitConverter.ToUInt32(b, p); p += 4; }
            else { if (p + 8 > b.Length) return null; e.Size = BitConverter.ToInt64(b, p); p += 8; }
            if (e.BlockCount > 1 || (e.BlockCount == 1 && e.Encrypted))
            {
                if (p + 4L * e.BlockCount > b.Length) return null;
                p += 4 * e.BlockCount;   // 每块长度
            }
        }
        else e.Size = e.Uncompressed;

        return e;
    }

    private static string JoinPath(string mount, string dir, string name)
    {
        string full = (mount + "/" + dir + "/" + name).Replace('\\', '/');
        while (full.Contains("//")) full = full.Replace("//", "/");
        full = full.TrimStart('/');
        while (full.StartsWith("../", StringComparison.Ordinal)) full = full[3..];
        while (full.StartsWith("./", StringComparison.Ordinal)) full = full[2..];
        return full;
    }

    // ---------- 取数据 ----------
    // ---------- 取数据 ----------

    /// <summary>
    /// 条目头长度。这是拿官方 UnrealPak 4.25 造的包逐字节数出来的：偏移、大小、未压缩大小、
    /// 方法号、20 字节哈希；压缩的条目紧接一个块表（块数 + 每块 16 字节）；最后是标志和块大小。
    /// 不压缩的条目没有块表那一截，所以是 53 字节。
    /// </summary>
    private static int HeaderSize(int version, int blockCount, int method, bool encrypted)
    {
        int n = 8 + 8 + 8 + 4 + 20;
        if (method != 0)
        {
            n += 4;
            if (blockCount > 1 || encrypted) n += blockCount * 16;
        }
        n += 5;
        if (version < 2) n += 8;
        return n;
    }

    private byte[] DataOf(Entry e, int version)
    {
        int header = HeaderSize(version, Math.Max(1, e.BlockCount), e.Method, e.Encrypted);
        if (e.Method == 0)
        {
            if (e.Size > int.MaxValue) throw new InvalidOperationException("这个文件太大，用解压功能取，别一次读进内存");
            var buf = new byte[e.Size];
            _fs.Seek(e.Offset + header, SeekOrigin.Begin);
            _fs.ReadExactly(buf, 0, buf.Length);
            return buf;
        }
        return Decompress(e, version, null, default);
    }

    private byte[] Decompress(Entry e, int version, Stream? sink, CancellationToken ct)
    {
        string method = e.Method > 0 && e.Method < _methods.Length ? _methods[e.Method] : "";
        if (method.Length == 0 || method == "None") method = "Zlib";
        if (method.StartsWith("Oodle", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("这个 Pak 用 Oodle 压缩，Oodle 是商业库，暂时解不了");
        if (!method.Equals("Zlib", StringComparison.OrdinalIgnoreCase)
            && !method.Equals("Gzip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("这个 Pak 用的压缩方法（" + method + "）暂不支持");

        int blocks = Math.Max(1, e.BlockCount);
        bool hasTable = blocks > 1 || e.Encrypted;
        int header = HeaderSize(version, blocks, e.Method, e.Encrypted);
        var lens = new long[blocks];
        long dataStart = e.Offset + header;

        if (hasTable)
        {
            // 块表就在方法号 + 哈希后面，每块一对 64 位起止
            var tbl = new byte[4 + blocks * 16];
            _fs.Seek(e.Offset + 48, SeekOrigin.Begin);
            _fs.ReadExactly(tbl, 0, tbl.Length);
            int declared = BitConverter.ToInt32(tbl, 0);
            if (declared != blocks) throw new InvalidDataException("Pak 压缩块数对不上，文件可能被改过");
            for (int i = 0; i < blocks; i++)
            {
                long start = BitConverter.ToInt64(tbl, 4 + i * 16);
                long end = BitConverter.ToInt64(tbl, 4 + i * 16 + 8);
                lens[i] = end - start;
                if (lens[i] <= 0 || lens[i] > (1L << 28)) throw new InvalidDataException("Pak 压缩块长度异常");
            }
        }
        else lens[0] = e.Size;

        var outBuf = sink == null && e.Uncompressed <= int.MaxValue ? new byte[e.Uncompressed] : null;
        var ms = outBuf == null ? new MemoryStream() : null;
        long written = 0;
        _fs.Seek(dataStart, SeekOrigin.Begin);
        var buf = new byte[1 << 16];
        for (int i = 0; i < blocks; i++)
        {
            ct.ThrowIfCancellationRequested();
            var raw = new byte[lens[i]];
            _fs.ReadExactly(raw, 0, raw.Length);
            using var src = new MemoryStream(raw);
            Stream dec = method.Equals("Gzip", StringComparison.OrdinalIgnoreCase)
                ? new GZipStream(src, CompressionMode.Decompress)
                : new ZLibStream(src, CompressionMode.Decompress);
            using (dec)
            {
                if (outBuf != null)
                {
                    long left = outBuf.Length - written;
                    int read;
                    while (left > 0 && (read = dec.Read(outBuf, (int)written, (int)Math.Min(buf.Length, left))) > 0)
                    { written += read; left -= read; }
                    // 单块直接解完，避免多余分配
                    while ((read = dec.Read(buf, 0, buf.Length)) > 0) { /* 丢弃超出部分 */ }
                }
                else
                {
                    var target = (Stream?)sink ?? ms!;
                    dec.CopyTo(target);
                }
            }
        }

        if (outBuf != null) return outBuf;
        if (sink != null) return Array.Empty<byte>();
        return ms!.ToArray();
    }

    public byte[] ReadEntry(string entryPath)
    {
        string key = entryPath.Replace('\\', '/');
        var e = _entries.FirstOrDefault(x => x.Name == key)
                ?? throw new FileNotFoundException("包里没有这个文件：" + entryPath);
        return DataOf(e, _version);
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

                using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    if (e.Method == 0)
                    {
                        int header = HeaderSize(_version, Math.Max(1, e.BlockCount), e.Method, e.Encrypted);
                        _fs.Seek(e.Offset + header, SeekOrigin.Begin);
                        long left = e.Size;
                        var buf = new byte[1 << 16];
                        while (left > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            int n = _fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                            if (n <= 0) throw new EndOfStreamException("Pak 被截断");
                            dst.Write(buf, 0, n);
                            left -= n;
                        }
                    }
                    else Decompress(e, _version, dst, ct);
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



