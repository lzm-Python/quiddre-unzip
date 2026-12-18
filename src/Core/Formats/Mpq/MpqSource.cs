using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Quiddre.Core.Formats.Mpq;

public sealed class MpqSource : IArchiveSource
{
    private readonly FileStream _fs;
    private readonly List<BlockEntry> _blocks = new();
    private readonly Dictionary<int, string> _names = new();
    private readonly Dictionary<string, int> _byPath = new(StringComparer.OrdinalIgnoreCase);

    private sealed class BlockEntry
    {
        public long Pos;
        public uint CompressedSize;
        public uint FileSize;
        public uint Flags;
    }

    public string FormatName => "MPQ 暴雪归档";
    public List<ArchiveItem> Items { get; } = new();

    private MpqSource(FileStream fs)
    {
        _fs = fs;
    }

    public static MpqSource Open(string path)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var src = new MpqSource(fs);
            src.Parse();
            return src;
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    private static uint[]? _crypt;

    private void Parse()
    {
        var head = new byte[64];
        _fs.Read(head, 0, 64);
        if (head[0] != (byte)'M' || head[1] != (byte)'P' || head[2] != (byte)'Q' || head[3] != 0x1A)
            throw new InvalidOperationException("不是 MPQ 文件");

        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4));
        int version = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(12));
        int blockShift = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(14));
        uint hashPos = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(16));
        uint blockPos = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(20));
        uint hashCount = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(24));
        uint blockCount = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(28));

        long hashPos64 = hashPos;
        long blockPos64 = blockPos;
        if (version >= 1 && headerSize >= 44)
        {
            long hiBlock = BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(32));
            uint hashHi = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(40));
            uint blockHi = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(44));
            hashPos64 |= (long)hashHi << 32;
            blockPos64 |= (long)blockHi << 32;
            if (hiBlock != 0) _ = hiBlock;
        }
        _sectorSize = 512u << blockShift;

        if (hashCount > 4_000_000 || blockCount > 4_000_000) throw new InvalidOperationException("MPQ 表异常");

        var hashTable = ReadTable(hashPos64, (int)hashCount, "(hash table)");
        var blockTable = ReadTable(blockPos64, (int)blockCount, "(block table)");

        for (int i = 0; i < blockCount; i++)
        {
            int o = i * 16;
            if (o + 16 > blockTable.Length) break;
            _blocks.Add(new BlockEntry
            {
                Pos = BinaryPrimitives.ReadUInt32LittleEndian(blockTable.AsSpan(o)),
                CompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(blockTable.AsSpan(o + 4)),
                FileSize = BinaryPrimitives.ReadUInt32LittleEndian(blockTable.AsSpan(o + 8)),
                Flags = BinaryPrimitives.ReadUInt32LittleEndian(blockTable.AsSpan(o + 12))
            });
        }

        // 名字表：先看内嵌 (listfile)
        LoadInternalListfile(hashTable, (int)hashCount);

        // 用名字表匹配哈希，找不到名字的直接按 block 序号显示
        for (int i = 0; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
            if ((b.Flags & 0x80000000) == 0) continue;
            string name = _names.TryGetValue(i, out var n) ? n.Replace('\\', '/') : $"block_{i:D5}.bin";
            if (_byPath.ContainsKey(name)) name = $"block_{i:D5}.bin";
            _byPath[name] = i;
            Items.Add(new ArchiveItem
            {
                Path = name,
                Size = b.FileSize,
                IsDirectory = false,
                Encrypted = (b.Flags & 0x00010000) != 0
            });
        }
    }

    private uint _sectorSize;

    private byte[] ReadTable(long pos, int count, string keyName)
    {
        var buf = new byte[count * 16L];
        _fs.Seek(pos, SeekOrigin.Begin);
        _fs.ReadExactly(buf);
        uint key = Hash(keyName, 0x300);
        Decrypt(buf, key);
        return buf;
    }

    private void LoadInternalListfile(byte[] hashTable, int hashCount)
    {
        string[] candidates = { "(listfile)", "(LISTFILE)" };
        foreach (var c in candidates)
        {
            int blockIndex = FindBlock(hashTable, hashCount, c);
            if (blockIndex < 0 || blockIndex >= _blocks.Count) continue;

            try
            {
                var data = ReadBlockData(blockIndex);
                var text = Encoding.UTF8.GetString(data);
                foreach (var line in text.Split('\n'))
                {
                    string name = line.Trim();
                    if (name.Length == 0) continue;
                    int idx = FindBlock(hashTable, hashCount, name);
                    if (idx >= 0) _names[idx] = name;
                }
            }
            catch { }
        }
    }

    private int FindBlock(byte[] hashTable, int count, string name)
    {
        uint a = Hash(name, 0x100);
        uint b = Hash(name, 0x200);
        for (int i = 0; i < count; i++)
        {
            int o = i * 16;
            uint ha = BinaryPrimitives.ReadUInt32LittleEndian(hashTable.AsSpan(o));
            uint hb = BinaryPrimitives.ReadUInt32LittleEndian(hashTable.AsSpan(o + 4));
            if (ha == a && hb == b) return (int)BinaryPrimitives.ReadUInt32LittleEndian(hashTable.AsSpan(o + 12));
        }
        return -1;
    }

    private byte[] ReadBlockData(int index)
    {
        var b = _blocks[index];
        if ((b.Flags & 0x00010000) != 0)
            throw new InvalidOperationException("加密的 MPQ 条目暂不支持");

        bool single = (b.Flags & 0x00100000) != 0;
        bool compressed = (b.Flags & 0x00000200) != 0;

        _fs.Seek(b.Pos, SeekOrigin.Begin);
        var packed = new byte[b.CompressedSize];
        _fs.ReadExactly(packed);

        if (!compressed) return packed;

        if (single || b.FileSize <= _sectorSize)
        {
            return Decompress(packed, (int)b.FileSize);
        }

        // 多扇区：先读扇区偏移表
        int sectors = (int)((b.FileSize + _sectorSize - 1) / _sectorSize);
        var offsets = new uint[sectors + 1];
        _fs.Seek(b.Pos, SeekOrigin.Begin);
        var offBytes = new byte[(sectors + 1) * 4];
        _fs.ReadExactly(offBytes);
        for (int i = 0; i <= sectors; i++)
            offsets[i] = BinaryPrimitives.ReadUInt32LittleEndian(offBytes.AsSpan(i * 4));

        using var outStream = new MemoryStream((int)b.FileSize);
        for (int i = 0; i < sectors; i++)
        {
            int len = (int)(offsets[i + 1] - offsets[i]);
            if (len <= 0) continue;
            var sector = new byte[len];
            _fs.Seek(b.Pos + offsets[i], SeekOrigin.Begin);
            _fs.ReadExactly(sector);
            int want = (int)Math.Min(_sectorSize, b.FileSize - (long)i * _sectorSize);
            outStream.Write(Decompress(sector, want));
        }
        return outStream.ToArray();
    }

    private static byte[] Decompress(byte[] data, int expected)
    {
        if (data.Length <= 1) return data;
        byte mask = data[0];
        if (mask == 0) return data.AsSpan(1).ToArray();
        if ((mask & 0x02) != 0)
        {
            using var z = new DeflateStream(new MemoryStream(data, 1, data.Length - 1), CompressionMode.Decompress);
            using var ms = new MemoryStream(expected > 0 ? expected : data.Length * 4);
            z.CopyTo(ms);
            return ms.ToArray();
        }
        throw new InvalidOperationException($"MPQ 压缩方式 0x{mask:X2} 暂不支持（需要 bzip2/pkware 支持）");
    }

    public ExtractReport Extract(string destDir, ISet<string>? selected, IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
        var report = new ExtractReport();
        var gate = new ProgressGate(progress);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int done = 0;
        int total = Items.Count(i => selected == null || selected.Contains(i.Path));

        foreach (var item in Items)
        {
            ct.ThrowIfCancellationRequested();
            if (selected != null && !selected.Contains(item.Path)) continue;

            string rel = EntryPath.Sanitize(item.Path);
            if (rel.Length > 0)
            {
                try
                {
                    int index = _byPath[item.Path];
                    string target = EntryPath.Combine(destDir, EntryPath.Unique(used, rel));
                    string? parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    File.WriteAllBytes(target, ReadBlockData(index));
                    report.Ok++;
                }
                catch (OperationCanceledException) { report.Cancelled = true; throw; }
                catch (Exception ex) { report.Fail(item.Path, ex.Message); }
            }

            done++;
            gate.Report(new ProgressInfo
            {
                Current = item.Path,
                Phase = "解压",
                Percent = total == 0 ? 100 : done * 100 / total,
                DoneBytes = done,
                TotalBytes = total
            });
        }
        return report;
    }

    public byte[] ReadEntry(string entryPath)
    {
        if (_byPath.TryGetValue(entryPath, out int idx)) return ReadBlockData(idx);
        throw new FileNotFoundException(entryPath);
    }

    public void Dispose() => _fs.Dispose();

    // ===== MPQ 哈希与解密 =====

    private static uint[] CryptTable()
    {
        if (_crypt != null) return _crypt;
        var t = new uint[0x500];
        uint seed = 0x00100001;
        for (int i = 0; i < 0x100; i++)
        {
            int idx = i;
            for (int j = 0; j < 5; j++)
            {
                seed = (seed * 0x5 + 0x2C1B3C6D) & 0xFFFFFFFF;
                t[idx] = seed;
                idx += 0x100;
            }
        }
        seed = 0xEEEEEEEE;
        for (int i = 0; i < 0x100; i++)
        {
            seed = (seed * 0x5 + 0x2C1B3C6D) & 0xFFFFFFFF;
            t[i + 0x400] = seed;
            t[i + 0x400] ^= (uint)i;
        }
        _crypt = t;
        return t;
    }

    private static uint Hash(string s, uint type)
    {
        var t = CryptTable();
        uint seed1 = 0x7FED7FED, seed2 = 0xEEEEEEEE;
        foreach (char ch in s.ToUpperInvariant())
        {
            uint c = (byte)ch;
            seed1 = t[(type * 0x100) + c] ^ (seed1 + seed2);
            seed2 = c + seed1 + seed2 + (seed2 << 5) + 3;
        }
        return seed1;
    }

    private static void Decrypt(byte[] data, uint key)
    {
        var t = CryptTable();
        uint seed = 0xEEEEEEEE;
        for (int i = 0; i + 4 <= data.Length; i += 4)
        {
            seed += t[0x400 + (key & 0xFF)];
            uint ch = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i));
            ch ^= key + seed;
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i), ch);
            key = ((~key << 0x15) + 0x11111111) | (key >> 0x0B);
            seed = ch + seed + (seed << 5) + 3;
        }
    }
}
