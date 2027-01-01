using System.IO;
using System.Text;

namespace Quiddre.Core.Formats.Unity;

/// <summary>
/// Unity 的 AssetBundle（UnityFS）。头部之后是块表，块表本身可能是 LZ4 / LZMA 压的；
/// 数据同样按块压。这里打开时把块按序解到一个临时文件，取文件就是按偏移切片，简单但稳。
/// </summary>
public sealed class UnityBundleSource : IArchiveSource
{
    private sealed class Block
    {
        public int Uncompressed;
        public int Compressed;
        public int Flags;
    }

    private sealed class Node
    {
        public string Name = "";
        public long Offset;
        public long Size;
        public bool IsDir;
    }

    private readonly FileStream _data;   // 已解开的连续数据
    private readonly List<Node> _nodes;
    private readonly List<ArchiveItem> _items = new();

    public string FormatName => "Unity 资源包";
    public List<ArchiveItem> Items => _items;

    private UnityBundleSource(FileStream data, List<Node> nodes)
    {
        _data = data;
        _nodes = nodes;
        foreach (var n in nodes)
            _items.Add(new ArchiveItem { Path = n.Name, Size = n.Size, IsDirectory = n.IsDir });
    }

    public static bool LooksLikeBundle(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var head = new byte[8];
            if (fs.Read(head, 0, 8) != 8) return false;
            return head[0] == 'U' && head[1] == 'n' && head[2] == 'i' && head[3] == 't' &&
                   head[4] == 'y' && head[5] == 'F' && head[6] == 'S';
        }
        catch { return false; }
    }

    public static UnityBundleSource Open(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        var head = new byte[8];
        fs.ReadExactly(head, 0, 8);
        if (!(head[0] == 'U' && head[1] == 'n' && head[2] == 'i' && head[3] == 't' &&
              head[4] == 'y' && head[5] == 'F' && head[6] == 'S'))
            throw new InvalidDataException("不是 UnityFS 资源包");

        using var br = new BinaryReader(fs, Encoding.UTF8, true);
        // 头部这几个整数是大端（Unity 自己写的），块表和目录表才是小端
        uint version = ReadU32BE(fs);
        string fmt = ReadCString(br);
        string engine = ReadCString(br);
        long size = ReadI64BE(fs);
        uint blocksInfoCompressed = ReadU32BE(fs);
        uint blocksInfoSize = ReadU32BE(fs);
        uint flags = ReadU32BE(fs);

        long headerEnd = fs.Position;
        bool infoAtEnd = (flags & 0x80) != 0;
        int compType = (int)(flags & 0x3F);

        // 新版 Unity 会把块表按 16 字节对齐（前面垫几个 0），所以起点不能死认紧跟头部，
        // 从头部往后扫一小段，谁能解出合法表就用谁。
        List<Block>? blocks = null;
        List<Node>? nodes = null;
        long dataStart = -1;
        long infoStart = -1;

        var starts = new List<long>();
        if (infoAtEnd)
        {
            starts.Add(fs.Length - blocksInfoCompressed);
        }
        else
        {
            for (long p = headerEnd; p <= headerEnd + 63 && p + blocksInfoCompressed <= fs.Length; p++)
                starts.Add(p);
        }

        foreach (long p in starts)
        {
            if (p < 0 || p + blocksInfoCompressed > fs.Length) continue;
            var raw = new byte[blocksInfoCompressed];
            fs.Seek(p, SeekOrigin.Begin);
            fs.ReadExactly(raw, 0, raw.Length);

            byte[] info;
            try { info = Decompress(raw, (int)blocksInfoSize, compType, true); }
            catch { continue; }
            if (!TryParseInfo(info, out var bl, out var nd)) continue;

            blocks = bl;
            nodes = nd;
            infoStart = p;
            break;
        }

        if (blocks == null || nodes == null || infoStart < 0)
            throw new InvalidDataException("块表读不通，这个资源包可能用了新版本格式或者被加密过");

        // 数据区起点：正常就是头 + 块表长度，但新版会再对齐一次（后面垫几十个字节），
        // 所以往后挪一点试，谁能把第一块解开就用谁。
        long baseStart = infoAtEnd ? 0 : headerEnd + blocksInfoCompressed;
        long sumCompressed = blocks.Sum(x => (long)x.Compressed);
        dataStart = -1;
        long limit = infoAtEnd ? baseStart : baseStart + 64;
        for (long p = baseStart; p <= limit; p++)
        {
            if (p + sumCompressed > fs.Length) continue;
            bool ok = true;
            if (blocks.Count > 0)
            {
                var b0 = blocks[0];
                if ((b0.Flags & 0x3F) != 0)
                {
                    try
                    {
                        var probe = new byte[b0.Compressed];
                        fs.Seek(p, SeekOrigin.Begin);
                        fs.ReadExactly(probe, 0, probe.Length);
                        Decompress(probe, b0.Uncompressed, b0.Flags & 0x3F, false);
                    }
                    catch { ok = false; }
                }
            }
            if (ok) { dataStart = p; break; }
        }
        if (dataStart < 0)
            throw new InvalidDataException("数据区对不上，这个资源包可能被加密过或者是更新的格式");

        // 把数据块按序解开写进临时文件
        string temp = Path.Combine(Path.GetTempPath(), "quiddre-unity-" + Guid.NewGuid().ToString("N") + ".tmp");
        var outFs = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 16,
                                   FileOptions.DeleteOnClose);

        long pos = dataStart;
        foreach (var b in blocks)
        {
            var raw = new byte[b.Compressed];
            fs.Seek(pos, SeekOrigin.Begin);
            fs.ReadExactly(raw, 0, raw.Length);
            pos += b.Compressed;

            int bt = b.Flags & 0x3F;
            byte[] plain = bt == 0 ? raw : Decompress(raw, b.Uncompressed, bt, false);
            outFs.Write(plain, 0, Math.Min(plain.Length, b.Uncompressed));
        }
        outFs.Flush();

        var result = new UnityBundleSource(outFs, nodes);
        return result;
    }

    /// <summary>
    /// UnityFS 的块表和目录表也是大端（整个容器都是大端，只有文件内容是原样）。
    /// 解析失败或数值不合理就返回 false，让上层换个起点再试。
    /// </summary>
    private static bool TryParseInfo(byte[] info, out List<Block>? blocks, out List<Node>? nodes)
    {
        blocks = null;
        nodes = null;
        if (info.Length < 20) return false;

        using var ms = new MemoryStream(info);
        using var br = new BinaryReader(ms);

        int U32() => (br.ReadByte() << 24) | (br.ReadByte() << 16) | (br.ReadByte() << 8) | br.ReadByte();
        long I64()
        {
            long v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | br.ReadByte();
            return v;
        }

        br.ReadBytes(16);                                   // 数据整体哈希
        int blockCount = U32();
        if (blockCount <= 0 || blockCount > 200_000) return false;

        var bl = new List<Block>(blockCount);
        for (int i = 0; i < blockCount; i++)
        {
            if (ms.Position + 10 > ms.Length) return false;
            int u = U32(), c = U32(), f = (br.ReadByte() << 8) | br.ReadByte();
            if (u <= 0 || u > 128 << 20) return false;
            if (c <= 0 || c > u * 2 + 1024) return false;
            bl.Add(new Block { Uncompressed = u, Compressed = c, Flags = f });
        }

        if (ms.Position + 4 > ms.Length) return false;
        int nodeCount = U32();
        if (nodeCount < 0 || nodeCount > 1_000_000) return false;

        var nd = new List<Node>(nodeCount);
        for (int i = 0; i < nodeCount; i++)
        {
            if (ms.Position + 20 > ms.Length) return false;
            long off = I64(), len = I64();
            uint nf = (uint)U32();
            if (off < 0 || len < 0 || len > long.MaxValue / 2) return false;

            var sb = new StringBuilder();
            int c;
            while ((c = br.ReadByte()) != 0)
            {
                if (c < 0x20 && c != 0x09) return false;    // 名字里不该有控制字符，说明表其实没对齐
                sb.Append((char)c);
                if (sb.Length > 1024) return false;
            }
            // 真实文件里名字后面不补齐，条目紧接着排（补过就会错位，实测 2019 与 6000 都不补）

            string nm = sb.ToString().Replace('\\', '/').TrimStart('/');
            nd.Add(new Node
            {
                Name = nm,
                Offset = off,
                Size = len,
                IsDir = nm.EndsWith("/")
            });
        }

        blocks = bl;
        nodes = nd;
        return true;
    }

    private static uint ReadU32BE(Stream s)
    {
        var b = new byte[4];
        s.ReadExactly(b, 0, 4);
        return (uint)((b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]);
    }

    private static long ReadI64BE(Stream s)
    {
        var b = new byte[8];
        s.ReadExactly(b, 0, 8);
        ulong v = 0;
        for (int i = 0; i < 8; i++) v = (v << 8) | b[i];
        return unchecked((long)v);
    }

    private static string ReadCString(BinaryReader br)
    {
        var sb = new StringBuilder();
        while (true)
        {
            int c = br.ReadByte();
            if (c <= 0) break;
            sb.Append((char)c);
        }
        return sb.ToString();
    }

    private static byte[] Decompress(byte[] src, int expected, int type, bool isBlocksInfo)
    {
        switch (type)
        {
            case 1:  // LZMA：前面 5 字节是属性 + 字典大小
                return LzmaUtil.Decode(src, expected);
            case 2:
            case 3:
                return Lz4.DecodeBlock(src, expected);
            case 0:
                return src;
            default:
                throw new InvalidDataException("不认识的块压缩方式：" + type);
        }
    }

    public byte[] ReadEntry(string entryPath)
    {
        var n = _nodes.FirstOrDefault(x => !x.IsDir && x.Name == entryPath.Replace('\\', '/'))
                ?? throw new FileNotFoundException("包里没有这个文件：" + entryPath);
        var buf = new byte[n.Size];
        _data.Seek(n.Offset, SeekOrigin.Begin);
        _data.ReadExactly(buf, 0, buf.Length);
        return buf;
    }

    public ExtractReport Extract(string destDir, ISet<string>? selected,
                                 IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
        var report = new ExtractReport();
        var gate = new ProgressGate(progress);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var buf = new byte[1 << 16];

        long total = _nodes.Where(n => !n.IsDir).Sum(n => Math.Max(0, n.Size));
        long done = 0;
        int i = 0, count = _nodes.Count;

        foreach (var n in _nodes)
        {
            ct.ThrowIfCancellationRequested();
            i++;
            string rel = EntryPath.Sanitize(n.Name);
            if (rel.Length == 0) continue;

            if (n.IsDir)
            {
                Directory.CreateDirectory(EntryPath.Combine(destDir, EntryPath.Unique(used, rel)));
                report.Directories++;
                continue;
            }
            if (selected != null && !selected.Contains(n.Name)) continue;

            try
            {
                string target = EntryPath.Combine(destDir, EntryPath.Unique(used, rel));
                string? parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                _data.Seek(n.Offset, SeekOrigin.Begin);
                long left = n.Size;
                using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
                while (left > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    int got = _data.Read(buf, 0, (int)Math.Min(buf.Length, left));
                    if (got <= 0) throw new EndOfStreamException("包内数据不完整");
                    dst.Write(buf, 0, got);
                    left -= got;
                }
                report.Ok++;
            }
            catch (OperationCanceledException) { report.Cancelled = true; throw; }
            catch (Exception ex) { report.Fail(n.Name, ex.Message); }

            done += Math.Max(0, n.Size);
            gate.Report(new ProgressInfo
            {
                Current = n.Name,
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

    public void Dispose() => _data.Dispose();
}

/// <summary>Unity 的 LZMA 块：5 字节头（1 字节属性 + 4 字节字典大小）+ 裸 LZMA1 流。
/// .NET 自带没有 LZMA，这里补上 13 字节 .lzma 头后交给随包 7-Zip 解。</summary>
public static class LzmaUtil
{
    public static byte[] Decode(byte[] src, int expected)
    {
        if (src.Length < 6) throw new InvalidDataException("LZMA 块太短");
        string? exe = Formats.External.SevenZipSource.FindEngine()
                      ?? throw new InvalidDataException("LZMA 块要用 7-Zip 内核，当前没找到 " +
                                                        Formats.External.SevenZipSource.EngineFileName);

        string tmp = Path.Combine(Path.GetTempPath(), "quiddre-lzma-" + Guid.NewGuid().ToString("N") + ".lzma");
        try
        {
            using (var f = File.Create(tmp))
            {
                f.Write(src, 0, 5);                                  // 属性 + 字典大小
                f.Write(BitConverter.GetBytes((long)expected));       // 原始大小
                f.Write(src, 5, src.Length - 5);
            }

            var psi = new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("e");
            psi.ArgumentList.Add("-so");
            psi.ArgumentList.Add(tmp);

            using var p = System.Diagnostics.Process.Start(psi)
                          ?? throw new InvalidDataException("7z 起不来，LZMA 块解不了");
            var err = p.StandardError.ReadToEndAsync();
            using var ms = new MemoryStream(expected);
            p.StandardOutput.BaseStream.CopyTo(ms);
            p.WaitForExit();

            var bytes = ms.ToArray();
            if (bytes.Length < expected)
                throw new InvalidDataException("LZMA 块解出来不完整：" + (err.IsCompleted ? "" : ""));
            return bytes;
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }
}

/// <summary>LZ4 块解码（UnityFS 用的是裸 LZ4 块，不带帧头）。</summary>
public static class Lz4
{
    public static byte[] DecodeBlock(byte[] src, int expected)
    {
        var dst = new byte[expected];
        int s = 0, d = 0;
        while (s < src.Length)
        {
            int token = src[s++];
            int literals = token >> 4;
            if (literals == 15)
            {
                int b;
                do { b = src[s++]; literals += b; } while (b == 255);
            }
            if (d + literals > dst.Length) throw new InvalidDataException("LZ4 数据越界");
            Array.Copy(src, s, dst, d, literals);
            s += literals; d += literals;
            if (s >= src.Length) break;          // 最后一段只有字面量，没有偏移

            int offset = src[s] | (src[s + 1] << 8);
            s += 2;
            if (offset == 0 || offset > d) throw new InvalidDataException("LZ4 回指偏移不对");
            int match = token & 0xF;
            if (match == 15)
            {
                int b;
                do { b = src[s++]; match += b; } while (b == 255);
            }
            match += 4;
            if (d + match > dst.Length) throw new InvalidDataException("LZ4 解出长度超出预期");
            int from = d - offset;
            for (int k = 0; k < match; k++) dst[d++] = dst[from + k];
        }
        return dst;
    }
}

