using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Quiddre.Core.Formats.QuP;

// QUP1 —— Quiddre 自建压缩包格式
//
// 布局：
//   [0,4)   "QUP1"
//   [4]     版本 = 1
//   [5]     标志 = 0
//   [6,8)   保留
//   [8,12)  块数 u32
//   [12,16) 文件数 u32
//   块描述 × 块数，每 16 字节：rawSize u32 | compSize u32 | method u8 | pad3 | crc32 u32
//   块数据，紧密排列
//   文件表：nameLen u16 | name(UTF-8) | blockIndex u32 | offsetInBlock u32 | size u64 | crc32 u32
//
// 压缩算法用标准 DEFLATE（method 1），压不小就退化成原样存（method 0）。
// 容器自建、算法标准 —— 任何带 zlib 的平台都能读，换算法只需加一个 method 号。

public static class QuPFormat
{
    public static readonly byte[] Magic = { (byte)'Q', (byte)'U', (byte)'P', (byte)'1' };
    public const byte Version = 1;
    public const int BlockSize = 4 << 20;   // 每块 4 MB 原始数据
    public const int HeaderSize = 16;
    public const int BlockDescSize = 16;
    public const long MaxTotal = 512L * 1024 * 1024;

    public const byte MethodStore = 0;
    public const byte MethodDeflate = 1;

    public static string VersionText => "1";
}

public sealed class QuPWriter : IDisposable
{
    private readonly List<(string Name, byte[] Data)> _files = new();
    private long _total;
    private bool _disposed;

    public void Add(string name, byte[] data)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("文件名不能为空", nameof(name));
        _total += data.Length;
        if (_total > QuPFormat.MaxTotal) throw new InvalidOperationException("一次打包别超过 512 MB");
        _files.Add((name, data));
    }

    public void AddFile(string diskPath, string entryName)
    {
        Add(entryName, File.ReadAllBytes(diskPath));
    }

    /// <summary>把目录树按相对路径加入包。</summary>
    public void AddDirectory(string dir, string prefix = "")
    {
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(dir, f).Replace('\\', '/');
            Add(prefix.Length > 0 ? prefix.TrimEnd('/') + "/" + rel : rel, File.ReadAllBytes(f));
        }
    }

    public long Count => _files.Count;
    public long TotalBytes => _total;

    public byte[] Build()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_files.Count == 0) throw new InvalidOperationException("包里没东西");

        // 1. 全部拼成一条连续流，再按 4 MB 切块（跨文件共享块，省空间）
        var all = new byte[_total];
        var recs = new (string Name, long Start, long Size, uint Crc)[_files.Count];
        long off = 0;
        for (int i = 0; i < _files.Count; i++)
        {
            var f = _files[i];
            recs[i] = (f.Name, off, f.Data.Length, Crc32.Compute(f.Data));
            Buffer.BlockCopy(f.Data, 0, all, (int)off, f.Data.Length);
            off += f.Data.Length;
        }

        int nBlocks = (int)Math.Max(1, (all.Length + QuPFormat.BlockSize - 1) / QuPFormat.BlockSize);
        var blocks = new (int RawSize, byte[] Payload, byte Method, uint Crc)[nBlocks];
        for (int i = 0; i < nBlocks; i++)
        {
            int start = i * QuPFormat.BlockSize;
            int rawLen = Math.Min(QuPFormat.BlockSize, all.Length - start);
            var raw = new ReadOnlySpan<byte>(all, start, rawLen);
            uint crc = Crc32.Compute(raw);

            byte[] comp = Deflate(rawLen == 0 ? Array.Empty<byte>() : raw.ToArray());
            bool store = comp.Length >= rawLen;
            blocks[i] = (rawLen, store ? raw.ToArray() : comp, store ? QuPFormat.MethodStore : QuPFormat.MethodDeflate, crc);
        }

        long compTotal = 0;
        foreach (var b in blocks) compTotal += b.Payload.Length;

        long tableSize = 0;
        foreach (var r in recs) tableSize += 2 + Encoding.UTF8.GetByteCount(r.Name) + 22;

        long size = QuPFormat.HeaderSize + (long)nBlocks * QuPFormat.BlockDescSize + compTotal + tableSize;
        var outBuf = new byte[size];
        var span = outBuf.AsSpan();

        QuPFormat.Magic.CopyTo(outBuf, 0);
        outBuf[4] = QuPFormat.Version;
        outBuf[5] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8), (uint)nBlocks);
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(12), (uint)recs.Length);

        int p = QuPFormat.HeaderSize;
        foreach (var b in blocks)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p), (uint)b.RawSize);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p + 4), (uint)b.Payload.Length);
            outBuf[p + 8] = b.Method;
            outBuf[p + 9] = 0; outBuf[p + 10] = 0; outBuf[p + 11] = 0;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p + 12), b.Crc);
            p += QuPFormat.BlockDescSize;
        }
        foreach (var b in blocks)
        {
            Buffer.BlockCopy(b.Payload, 0, outBuf, p, b.Payload.Length);
            p += b.Payload.Length;
        }
        foreach (var r in recs)
        {
            byte[] nb = Encoding.UTF8.GetBytes(r.Name);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(p), (ushort)nb.Length);
            p += 2;
            nb.CopyTo(outBuf, p);
            p += nb.Length;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p), (uint)(r.Start / QuPFormat.BlockSize)); p += 4;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p), (uint)(r.Start % QuPFormat.BlockSize)); p += 4;
            BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(p), (ulong)r.Size); p += 8;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p), r.Crc); p += 4;
        }
        return outBuf;
    }

    public void BuildTo(string path) => File.WriteAllBytes(path, Build());

    private static byte[] Deflate(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var ds = new DeflateStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            ds.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    public void Dispose() => _disposed = true;
}

public sealed class QuPEntry
{
    public string Name = "";
    public int BlockIndex;
    public long OffsetInBlock;
    public long Size;
    public uint Crc;
    public byte Method;
    public override string ToString() => Name;
}

/// <summary>QUP 包读取器。整包读进内存（QUP 上限 512 MB，够用且简单）。</summary>
public sealed class QuPReader
{
    private readonly byte[] _buf;
    private readonly Dictionary<int, byte[]> _cache = new();

    public List<QuPEntry> Entries { get; } = new();
    public int BlockCount { get; private set; }
    public byte Version => _buf.Length > 4 ? _buf[4] : (byte)0;

    private readonly List<(int RawSize, int CompSize, byte Method, uint Crc, int Offset)> _blocks = new();

    public QuPReader(byte[] buffer) => _buf = buffer;

    public static QuPReader Open(string path) => new QuPReader(File.ReadAllBytes(path)).Parse();

    public static bool LooksLikeQuP(byte[] head, int len)
    {
        if (len < 4) return false;
        return head[0] == QuPFormat.Magic[0] && head[1] == QuPFormat.Magic[1]
            && head[2] == QuPFormat.Magic[2] && head[3] == QuPFormat.Magic[3];
    }

    public QuPReader Parse()
    {
        if (_buf.Length < QuPFormat.HeaderSize) throw new InvalidDataException("文件太小，不是 QUP 包");
        if (!LooksLikeQuP(_buf, 4)) throw new InvalidDataException("不是 QUP 包");
        if (_buf[4] != QuPFormat.Version) throw new InvalidDataException($"QUP 版本 {_buf[4]} 读不了");

        BlockCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(_buf.AsSpan(8));
        int fileCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(_buf.AsSpan(12));
        if (BlockCount <= 0) throw new InvalidDataException("包是空的");

        int dataOff = QuPFormat.HeaderSize + BlockCount * QuPFormat.BlockDescSize;
        if (dataOff > _buf.Length) throw new InvalidDataException("块表超出文件长度");

        for (int i = 0; i < BlockCount; i++)
        {
            int p = QuPFormat.HeaderSize + i * QuPFormat.BlockDescSize;
            var span = _buf.AsSpan(p);
            int rawSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(span);
            int compSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(4));
            byte method = _buf[p + 8];
            uint crc = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(12));
            _blocks.Add((rawSize, compSize, method, crc, dataOff));
            dataOff += compSize;
            if (dataOff > _buf.Length) throw new InvalidDataException("块数据超出文件长度");
        }

        int tp = dataOff;
        for (int i = 0; i < fileCount; i++)
        {
            if (tp + 2 > _buf.Length) throw new InvalidDataException("文件表被截断");
            int nlen = BinaryPrimitives.ReadUInt16LittleEndian(_buf.AsSpan(tp));
            tp += 2;
            if (tp + nlen + 22 > _buf.Length) throw new InvalidDataException("文件表被截断");
            string name = Encoding.UTF8.GetString(_buf, tp, nlen);
            tp += nlen;
            int bi = (int)BinaryPrimitives.ReadUInt32LittleEndian(_buf.AsSpan(tp)); tp += 4;
            int inBlock = (int)BinaryPrimitives.ReadUInt32LittleEndian(_buf.AsSpan(tp)); tp += 4;
            long size = (long)BinaryPrimitives.ReadUInt64LittleEndian(_buf.AsSpan(tp)); tp += 8;
            uint crc = BinaryPrimitives.ReadUInt32LittleEndian(_buf.AsSpan(tp)); tp += 4;
            if (bi < 0 || bi >= _blocks.Count) throw new InvalidDataException($"文件 {name} 指向不存在的块");
            Entries.Add(new QuPEntry
            {
                Name = name,
                BlockIndex = bi,
                OffsetInBlock = inBlock,
                Size = size,
                Crc = crc,
                Method = _blocks[bi].Method
            });
        }
        if (Entries.Count == 0) throw new InvalidDataException("包里没有文件");
        return this;
    }

    /// <summary>取出某块的原始数据，顺便校验块 CRC。</summary>
    public byte[] RawBlock(int i)
    {
        if (_cache.TryGetValue(i, out var hit)) return hit;
        var (rawSize, compSize, method, crc, offset) = _blocks[i];
        byte[] plain = method switch
        {
            QuPFormat.MethodStore => _buf.AsSpan(offset, compSize).ToArray(),
            QuPFormat.MethodDeflate => Inflate(offset, compSize, rawSize),
            _ => throw new InvalidDataException($"未知压缩方式 {method}")
        };
        if (plain.Length != rawSize) throw new InvalidDataException($"第 {i + 1} 块解出 {plain.Length} 字节，应为 {rawSize}");
        if (crc != 0 && Crc32.Compute(plain) != crc) throw new InvalidDataException($"第 {i + 1} 块校验失败，文件可能损坏");
        _cache[i] = plain;
        return plain;
    }

    private byte[] Inflate(int offset, int compSize, int rawSize)
    {
        using var ms = new MemoryStream(_buf, offset, compSize, writable: false);
        using var ds = new DeflateStream(ms, CompressionMode.Decompress);
        var outBuf = new byte[rawSize];
        int read = 0;
        while (read < rawSize)
        {
            int n = ds.Read(outBuf, read, rawSize - read);
            if (n <= 0) break;
            read += n;
        }
        return outBuf;
    }

    public byte[] Read(QuPEntry e)
    {
        if (e.Size == 0) return Array.Empty<byte>();
        var outBuf = new byte[e.Size];
        int bi = e.BlockIndex;
        long pos = e.OffsetInBlock;
        int writ = 0;
        while (writ < e.Size)
        {
            byte[] blk = RawBlock(bi);
            int take = (int)Math.Min(e.Size - writ, blk.Length - pos);
            if (take <= 0) throw new InvalidDataException($"文件 {e.Name} 数据不完整");
            Buffer.BlockCopy(blk, (int)pos, outBuf, writ, take);
            writ += take;
            pos = 0;
            bi++;
        }
        if (e.Crc != 0 && Crc32.Compute(outBuf) != e.Crc)
            throw new InvalidDataException($"文件 {e.Name} 校验失败");
        return outBuf;
    }

    public bool Verify(QuPEntry e, byte[] data) => e.Crc == 0 || Crc32.Compute(data) == e.Crc;
}

public static class Crc32
{
    private static readonly uint[] Table = Build();

    private static uint[] Build()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    public static uint Compute(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
