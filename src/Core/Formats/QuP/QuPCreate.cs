using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Quiddre.Core.Formats.QuP;

public sealed class QuPItem
{
    public string Name = "";
    public string DiskPath = "";
    public long Size;
    public bool IsDir;

    public static QuPItem File(string name, string diskPath, long size) =>
        new() { Name = name.Replace('\\', '/'), DiskPath = diskPath, Size = size };

    public static QuPItem Dir(string name) =>
        new() { Name = name.Replace('\\', '/').TrimEnd('/') + "/", IsDir = true, Size = 0 };
}

/// <summary>
/// 流式打包：边读、边压、边写盘，内存里始终只有一块 4 MB 的数据，
/// 压多大文件只看磁盘剩多少，不看内存。
///
/// 块数在开工前由总字节数算出，所以块表可以先占位写出，
/// 每压完一块再回头把手里的 16 字节描述补进去；文件表最后一次性追加。
/// </summary>
public static class QuPCreate
{
    public static void Create(string outPath, IReadOnlyList<QuPItem> items,
                              IProgress<ProgressInfo>? progress, CancellationToken ct, int level = 2)
    {
        var compression = level switch
        {
            0 => CompressionLevel.NoCompression,
            1 => CompressionLevel.Fastest,
            3 => CompressionLevel.SmallestSize,
            _ => CompressionLevel.Optimal
        };
        bool skipCompress = level == 0;
        long total = 0;
        foreach (var it in items) if (!it.IsDir) total += it.Size;
        if (total > QuPFormat.MaxTotal) throw new InvalidOperationException("包太大，单包上限 4 TB");
        if (items.Count > int.MaxValue) throw new InvalidOperationException("文件太多");

        int nBlocks = (int)Math.Max(1L, (total + QuPFormat.BlockSize - 1) / QuPFormat.BlockSize);
        long need = total + (long)nBlocks * QuPFormat.BlockDescSize + 64L * 1024 * 1024;
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(outPath)) ?? "";
            if (root.Length > 0)
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady && drive.AvailableFreeSpace < need)
                    throw new InvalidOperationException(
                        $"盘上空间不够：大约要 {need / 1024 / 1024} MB，现在只剩 {drive.AvailableFreeSpace / 1024 / 1024} MB");
            }
        }
        catch (ArgumentException) { }

        string tmp = outPath + ".qpart";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20))
            {

            var head = new byte[QuPFormat.HeaderSize];
            QuPFormat.Magic.CopyTo(head, 0);
            head[4] = QuPFormat.Version;
            head[5] = 0;
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(8), (uint)nBlocks);
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), (uint)items.Count);
            fs.Write(head, 0, head.Length);

            long tableStart = QuPFormat.HeaderSize;
            long dataStart = QuPFormat.HeaderSize + (long)nBlocks * QuPFormat.BlockDescSize;
            fs.Write(new byte[(int)((long)nBlocks * QuPFormat.BlockDescSize)]);   // 块表占位

            var buf = new byte[QuPFormat.BlockSize];
            int bufLen = 0;
            int blockIdx = 0;
            long globalPos = 0;
            long done = 0;
            var recs = new List<(string Name, long Start, long Size, uint Crc, bool IsDir)>(items.Count);

            void FlushBlock()
            {
                int rawLen = bufLen;
                uint crc = Crc32.Compute(buf.AsSpan(0, rawLen));
                byte[] comp = skipCompress ? Array.Empty<byte>() : Deflate(buf, rawLen, compression);
                bool store = skipCompress || comp.Length >= rawLen || rawLen == 0;
                byte[] payload = store ? buf.AsSpan(0, rawLen).ToArray() : comp;
                byte method = store ? QuPFormat.MethodStore : QuPFormat.MethodDeflate;

                long dataPos = fs.Position;
                fs.Write(payload, 0, payload.Length);

                long save = fs.Position;
                fs.Position = tableStart + (long)blockIdx * QuPFormat.BlockDescSize;
                var d = new byte[QuPFormat.BlockDescSize];
                BinaryPrimitives.WriteUInt32LittleEndian(d, (uint)rawLen);
                BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(4), (uint)payload.Length);
                d[8] = method;
                BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(12), crc);
                fs.Write(d, 0, d.Length);
                fs.Position = save;

                blockIdx++;
                bufLen = 0;
                _ = dataPos;
            }

            foreach (var it in items)
            {
                ct.ThrowIfCancellationRequested();

                if (it.IsDir)
                {
                    recs.Add((it.Name, 0, 0, 0, true));
                    continue;
                }

                long start = globalPos;
                uint crcState = 0xFFFFFFFFu;
                long read = 0;

                using (var src = new FileStream(it.DiskPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16))
                {
                    int n;
                    while ((n = src.Read(buf, bufLen, buf.Length - bufLen)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        crcState = Crc32.Update(crcState, buf.AsSpan(bufLen, n));
                        bufLen += n;
                        globalPos += n;
                        done += n;
                        read += n;

                        if (bufLen == buf.Length) FlushBlock();

                        if (progress != null && (done & 0xFFFFFF) < n)
                            progress.Report(new ProgressInfo
                            {
                                Current = it.Name,
                                Phase = "压缩",
                                Percent = total > 0 ? (int)Math.Min(99, done * 100 / total) : 99,
                                DoneBytes = done,
                                TotalBytes = total
                            });
                    }
                }

                if (read != it.Size)
                    throw new InvalidOperationException(
                        $"文件大小变了，打包中止：{it.Name}（记录的 {it.Size} 字节，实际读到 {read} 字节）");

                recs.Add((it.Name, start, it.Size, crcState ^ 0xFFFFFFFFu, false));
            }

            if (bufLen > 0 || blockIdx == 0) FlushBlock();

            if (blockIdx != nBlocks)
                throw new InvalidOperationException($"块数算错了：预期 {nBlocks}，实际 {blockIdx}");

            foreach (var r in recs)
            {
                byte[] nb = Encoding.UTF8.GetBytes(r.Name);
                if (nb.Length > 0xFFFF) throw new InvalidOperationException("文件名太长：" + r.Name);

                var w2 = new byte[2];
                BinaryPrimitives.WriteUInt16LittleEndian(w2, (ushort)nb.Length);
                fs.Write(w2, 0, 2);
                fs.Write(nb, 0, nb.Length);

                var w4 = new byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(w4, (uint)(r.Start / QuPFormat.BlockSize));
                fs.Write(w4, 0, 4);
                BinaryPrimitives.WriteUInt32LittleEndian(w4, (uint)(r.Start % QuPFormat.BlockSize));
                fs.Write(w4, 0, 4);

                var w8 = new byte[8];
                BinaryPrimitives.WriteUInt64LittleEndian(w8, (ulong)r.Size);
                fs.Write(w8, 0, 8);

                BinaryPrimitives.WriteUInt32LittleEndian(w4, r.Crc);
                fs.Write(w4, 0, 4);
            }

            if (progress != null)
                progress.Report(new ProgressInfo { Phase = "压缩", Percent = 100, DoneBytes = total, TotalBytes = total });

            }   // using: 关文件，才能改名
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }

        if (File.Exists(outPath)) File.Delete(outPath);
        File.Move(tmp, outPath);
    }

    private static void TryDelete(string p) { try { File.Delete(p); } catch { } }

    private static byte[] Deflate(byte[] raw, int len, CompressionLevel level)
    {
        using var ms = new MemoryStream();
        using (var ds = new DeflateStream(ms, level, leaveOpen: true))
            ds.Write(raw, 0, len);
        return ms.ToArray();
    }
}
