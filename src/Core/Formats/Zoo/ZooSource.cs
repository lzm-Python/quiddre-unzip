using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Quiddre.Core.Formats.Zoo;

public sealed class ZooSource : IArchiveSource
{
    private readonly FileStream _fs;
    private readonly List<Entry> _entries = new();

    private sealed class Entry
    {
        public string Name = "";
        public byte Method;
        public long Pos;
        public int CompressedSize;
        public int OriginalSize;
    }

    public string FormatName => "ZOO 归档";
    public List<ArchiveItem> Items { get; } = new();

    private ZooSource(FileStream fs) { _fs = fs; }

    public static ZooSource Open(string path)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var src = new ZooSource(fs);
        try
        {
            src.Parse();
            return src;
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    private void Parse()
    {
        var head = new byte[64];
        int n = _fs.Read(head, 0, head.Length);
        string magic = Encoding.ASCII.GetString(head, 0, Math.Min(n, 20));
        if (!magic.StartsWith("ZOO")) throw new InvalidOperationException("不是 ZOO 文件");

        // 头部以 0x1A 结束
        int pos = 0;
        for (; pos < n; pos++) if (head[pos] == 0x1A) { pos++; break; }
        if (pos >= n) pos = 32;

        while (true)
        {
            _fs.Seek(pos, SeekOrigin.Begin);
            var de = new byte[23];
            if (_fs.Read(de, 0, 23) != 23) break;

            byte type = de[0];
            if (type == 0 || type > 2) break;

            var e = new Entry
            {
                Method = de[1],
                Pos = BinaryPrimitives.ReadUInt32LittleEndian(de.AsSpan(8)),
                CompressedSize = BinaryPrimitives.ReadInt32LittleEndian(de.AsSpan(12)),
                OriginalSize = BinaryPrimitives.ReadInt32LittleEndian(de.AsSpan(16))
            };

            int nameLen = de[22];
            if (nameLen <= 0 || nameLen > 512) break;

            var nameBytes = new byte[nameLen];
            _fs.ReadExactly(nameBytes);
            e.Name = Encoding.UTF8.GetString(nameBytes).Replace('\\', '/');

            // 注释长度 + 注释
            int commentLen = _fs.ReadByte();
            long next = pos + 23 + nameLen + 1 + Math.Max(0, commentLen);
            if ((next & 1) == 1) next++;

            _entries.Add(e);
            Items.Add(new ArchiveItem { Path = e.Name, Size = e.OriginalSize });
            pos = (int)next;
        }
    }

    public ExtractReport Extract(string destDir, ISet<string>? selected, IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
        var report = new ExtractReport();
        var gate = new ProgressGate(progress);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int done = 0;
        int total = _entries.Count(e => selected == null || selected.Contains(e.Name));

        foreach (var e in _entries)
        {
            ct.ThrowIfCancellationRequested();
            if (selected != null && !selected.Contains(e.Name)) continue;

            string rel = EntryPath.Sanitize(e.Name);
            if (rel.Length == 0) continue;
            try
            {
                string target = EntryPath.Combine(destDir, EntryPath.Unique(used, rel));
                string? parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.WriteAllBytes(target, ReadData(e));
                report.Ok++;
            }
            catch (OperationCanceledException) { report.Cancelled = true; throw; }
            catch (Exception ex) { report.Fail(e.Name, ex.Message); }

            done++;
            gate.Report(new ProgressInfo { Current = e.Name, Phase = "解压", Percent = total == 0 ? 100 : done * 100 / total });
        }
        return report;
    }

    public byte[] ReadEntry(string entryPath)
    {
        var e = _entries.FirstOrDefault(x => x.Name.Equals(entryPath, StringComparison.OrdinalIgnoreCase));
        if (e == null) throw new FileNotFoundException(entryPath);
        return ReadData(e);
    }

    private byte[] ReadData(Entry e)
    {
        var packed = new byte[Math.Max(0, e.CompressedSize)];
        _fs.Seek(e.Pos, SeekOrigin.Begin);
        _fs.ReadExactly(packed);

        if (e.Method == 0) return packed;
        if (e.Method != 1)
            throw new InvalidOperationException($"ZOO 压缩方式 {e.Method} 暂不支持");

        return Lzw(packed, e.OriginalSize);
    }

    /// <summary>ZOO 的 crushed 压缩使用 9~13 位 LZW，低位优先打包。</summary>
    private static byte[] Lzw(byte[] data, int expected)
    {
        const int Clear = 256;
        int maxBits = 13;
        int bits = 9;
        var dict = new List<byte[]>(4096);

        void ResetDict()
        {
            dict.Clear();
            for (int i = 0; i < 256; i++) dict.Add(new[] { (byte)i });
            dict.Add(Array.Empty<byte>()); // 256 = clear 占位
            dict.Add(Array.Empty<byte>()); // 257 = 保留
            bits = 9;
        }

        ResetDict();
        var output = new MemoryStream(expected > 0 ? expected : data.Length * 4);
        long bitPos = 0;

        int ReadCode(int width)
        {
            long p = bitPos;
            int value = 0;
            for (int i = 0; i < width; i++)
            {
                long byteIndex = (p + i) >> 3;
                if (byteIndex >= data.Length) return -1;
                int bit = (data[byteIndex] >> (int)((p + i) & 7)) & 1;
                value |= bit << i;
            }
            bitPos += width;
            return value;
        }

        byte[]? prev = null;
        while (true)
        {
            int code = ReadCode(bits);
            if (code < 0) break;
            if (code == Clear) { ResetDict(); prev = null; continue; }

            byte[] entry;
            if (code < dict.Count) entry = dict[code];
            else if (prev != null) entry = prev.Concat(new[] { prev[0] }).ToArray();
            else break;

            output.Write(entry, 0, entry.Length);

            if (prev != null)
            {
                var add = prev.Concat(new[] { entry[0] }).ToArray();
                if (dict.Count < 4096) dict.Add(add);
            }
            prev = entry;

            int count = dict.Count;
            if (count >= 4096) bits = maxBits;
            else if (count >= (1 << bits) && bits < maxBits) bits++;
        }

        var result = output.ToArray();
        if (expected > 0 && result.Length > expected) return result.AsSpan(0, expected).ToArray();
        return result;
    }

    public void Dispose() => _fs.Dispose();
}
