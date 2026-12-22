using System.IO;
using System.IO.Compression;
using System.Text;

namespace Quiddre.Core;

public enum OutFormat { Zip, QuP, Tar, TarGz, Gz, SevenZip }

/// <summary>
/// 写包时的附加要求。默认全是"不加密、不分卷"，所以老调用处的行为一点没变。
/// </summary>
public sealed class CreateOptions
{
    /// <summary>null 表示不加密。</summary>
    public string? Password { get; init; }

    /// <summary>0 表示不分卷。>0 时按这个字节数切卷，产出 .001/.002…</summary>
    public long VolumeBytes { get; init; }

    /// <summary>7z 专用：连文件名一起加密（不给密码连里面有什么都看不到）。</summary>
    public bool EncryptNames { get; init; }
}

public static class Creator
{
    /// <summary>
    /// 写一个压缩包。返回真正生成的文件名：分卷时是 .001 那一卷，其余情况就是 outFile。
    /// </summary>
    public static string Create(IEnumerable<string> sourcePaths, string outFile, OutFormat fmt,
                              int level, IProgress<ProgressInfo>? progress, CancellationToken ct,
                              CreateOptions? options = null)
    {
        var files = Collect(sourcePaths);
        var real = files.Where(f => !f.IsDir).ToList();   // ZIP/TAR/GZ 现有的都不带目录条目
        long total = real.Sum(f => f.Length);
        long done = 0;
        string tmp = outFile + ".qpart";
        outFile = Path.GetFullPath(outFile);

        try
        {
            if (fmt == OutFormat.QuP)
            {
                // 自己一套流式写入，不占内存，直接落到 outFile
                var items = files.Select(f => f.IsDir
                    ? Formats.QuP.QuPItem.Dir(f.Relative)
                    : Formats.QuP.QuPItem.File(f.Relative, f.FullPath, f.Length)).ToList();
                Formats.QuP.QuPCreate.Create(outFile, items, progress, ct, level);
                return outFile;
            }

            // 要加密或者要分卷，或者干脆要 7z：这三种内置引擎都做不了，交给 7z 内核
            bool needEngine = fmt == OutFormat.SevenZip ||
                              options?.Password != null ||
                              (options?.VolumeBytes ?? 0) > 0;

            if (needEngine)
            {
                if (fmt != OutFormat.Zip && fmt != OutFormat.SevenZip)
                    throw new InvalidOperationException("密码和分卷现在只支持 ZIP 和 7Z 两种格式。");

                string type = fmt == OutFormat.SevenZip ? "7z" : "zip";
                var list = files.Select(f => (f.FullPath, f.Relative, f.IsDir)).ToList();
                progress?.Report(new ProgressInfo { Current = "压缩中", Phase = "压缩", Percent = 0 });
                return Formats.External.SevenZipCreate.Create(list, outFile, type, level,
                    options?.Password, options?.EncryptNames ?? false, options?.VolumeBytes ?? 0, progress, ct);
            }

            if (fmt == OutFormat.Zip)
            {
                using var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None);
                using var zip = new ZipArchive(fs, ZipArchiveMode.Create, true, Encoding.UTF8);
                int i = 0;
                foreach (var f in files)
                {
                    ct.ThrowIfCancellationRequested();
                    i++;
                    if (f.IsDir)
                    {
                        var de = zip.CreateEntry(f.Relative + "/", CompressionLevel.NoCompression);
                        de.LastWriteTime = Directory.GetLastWriteTime(f.FullPath);
                        continue;
                    }
                    var entry = zip.CreateEntry(f.Relative, LevelOf(level));
                    entry.LastWriteTime = File.GetLastWriteTime(f.FullPath);
                    using (var dst = entry.Open())
                    using (var src = File.OpenRead(f.FullPath))
                        Copy(src, dst, total, ref done, f.Relative, progress, ct, i, files.Count);
                }
            }
            else if (fmt == OutFormat.Gz)
            {
                if (real.Count != 1) throw new InvalidOperationException("GZ 只能压单个文件");
                var f = real[0];
                using var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None);
                using var gz = new GZipStream(fs, CompressionLevel.Optimal, true);
                using var src = File.OpenRead(f.FullPath);
                Copy(src, gz, f.Length, ref done, f.Relative, progress, ct, 1, 1);
            }
            else
            {
                if (fmt == OutFormat.TarGz) progress?.Report(new ProgressInfo { Current = "打包中", Phase = "压缩", Percent = 0 });
                using var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None);
                Stream sink = fmt == OutFormat.TarGz ? new GZipStream(fs, CompressionLevel.Optimal, true) : fs;
                try { WriteTar(sink, real, total, ref done, progress, ct); }
                finally { if (sink != fs) sink.Dispose(); }
            }

            if (File.Exists(outFile)) File.Delete(outFile);
            File.Move(tmp, outFile);
            return outFile;
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    private sealed record FItem(string FullPath, string Relative, long Length, bool IsDir = false);

    private static List<FItem> Collect(IEnumerable<string> paths)
    {
        var list = new List<FItem>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                string root = Path.GetDirectoryName(Path.GetFullPath(p)) ?? "";
                foreach (var file in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories))
                    list.Add(new FItem(file, Path.GetRelativePath(root, file).Replace('\\', '/'), new FileInfo(file).Length));

                // 空目录也记下来，不然解出来少一层
                foreach (var dir in Directory.EnumerateDirectories(p, "*", SearchOption.AllDirectories))
                {
                    if (!Directory.EnumerateFileSystemEntries(dir).Any())
                        list.Add(new FItem(dir, Path.GetRelativePath(root, dir).Replace('\\', '/'), 0, true));
                }
            }
            else if (File.Exists(p))
                list.Add(new FItem(p, Path.GetFileName(p), new FileInfo(p).Length));
        }
        return list;
    }

    private static CompressionLevel LevelOf(int level) =>
        level switch { 0 => CompressionLevel.NoCompression, 1 => CompressionLevel.Fastest, 2 => CompressionLevel.Optimal, _ => CompressionLevel.SmallestSize };

    private static void Copy(Stream src, Stream dst, long total, ref long done, string name,
                             IProgress<ProgressInfo>? progress, CancellationToken ct, int index, int count)
    {
        var buf = new byte[1 << 16];
        int n;
        while ((n = src.Read(buf, 0, buf.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            dst.Write(buf, 0, n);
            done += n;
            if (progress != null && (done & 0xFFFFF) == 0)
                progress.Report(new ProgressInfo
                {
                    Current = name,
                    Phase = "压缩",
                    Percent = total > 0 ? (int)Math.Min(99, done * 100 / total) : 0,
                    DoneBytes = done,
                    TotalBytes = total
                });
        }
        progress?.Report(new ProgressInfo
        {
            Current = name,
            Phase = "压缩",
            Percent = count == 0 ? 100 : (int)Math.Min(100, index * 100L / count),
            DoneBytes = done,
            TotalBytes = total
        });
    }

    private static void WriteTar(Stream sink, List<FItem> files, long total, ref long done,
                                 IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        int i = 0;
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            i++;
            byte[] nameBytes = Encoding.UTF8.GetBytes(f.Relative);
            if (nameBytes.Length <= 100)
            {
                WriteHeader(sink, nameBytes, f.Length, File.GetLastWriteTime(f.FullPath), '0');
            }
            else
            {
                var longName = Encoding.UTF8.GetBytes("././@LongLink");
                WriteHeader(sink, longName, nameBytes.Length, DateTime.Now, 'L', nameBytes);
                WriteHeader(sink, nameBytes[..Math.Min(100, nameBytes.Length)], f.Length, File.GetLastWriteTime(f.FullPath), '0');
            }

            using (var src = File.OpenRead(f.FullPath))
            {
                int n;
                var buf = new byte[1 << 16];
                long written = 0;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sink.Write(buf, 0, n);
                    written += n;
                    done += n;
                    if (progress != null && (done & 0xFFFFF) == 0)
                        progress.Report(new ProgressInfo
                        {
                            Current = f.Relative,
                            Phase = "压缩",
                            Percent = total > 0 ? (int)Math.Min(99, done * 100 / total) : 0,
                            DoneBytes = done,
                            TotalBytes = total
                        });
                }
                long pad = (512 - written % 512) % 512;
                if (pad > 0) sink.Write(new byte[pad], 0, (int)pad);
            }

            progress?.Report(new ProgressInfo
            {
                Current = f.Relative,
                Phase = "压缩",
                Percent = files.Count == 0 ? 100 : (int)Math.Min(100, i * 100L / files.Count),
                DoneBytes = done,
                TotalBytes = total
            });
        }
        sink.Write(new byte[1024], 0, 1024);
    }

    private static void WriteHeader(Stream s, byte[] name, long size, DateTime mtime, char flag, byte[]? data = null)
    {
        var h = new byte[512];
        Array.Copy(name, 0, h, 0, Math.Min(name.Length, 100));
        PutOctal(h, 100, 8, 0b111_111_111);
        PutOctal(h, 108, 8, 0);
        PutOctal(h, 116, 8, 0);
        PutOctal(h, 124, 12, Math.Max(0, size));
        PutOctal(h, 136, 12, new DateTimeOffset(mtime).ToUnixTimeSeconds());
        h[156] = (byte)flag;
        Encoding.ASCII.GetBytes("ustar\0").CopyTo(h, 257);
        Encoding.ASCII.GetBytes("00").CopyTo(h, 263);
        Encoding.ASCII.GetBytes("root").CopyTo(h, 265);
        Encoding.ASCII.GetBytes("root").CopyTo(h, 297);

        for (int i = 148; i < 156; i++) h[i] = (byte)' ';
        long sum = 0;
        foreach (var b in h) sum += b;
        PutOctal(h, 148, 7, sum, 6);
        h[154] = (byte)' ';
        h[155] = 0;

        s.Write(h, 0, 512);
        if (data != null) s.Write(data, 0, data.Length);
        if (size > 0 && data == null) return;
        if (data != null)
        {
            long pad = (512 - data.Length % 512) % 512;
            if (pad > 0) s.Write(new byte[pad], 0, (int)pad);
        }
    }

    private static void PutOctal(byte[] h, int offset, int len, long value, int digits = -1)
    {
        int n = digits < 0 ? len - 1 : digits;
        string s = Convert.ToString(value, 8).PadLeft(n, '0');
        if (s.Length > n) s = s[^n..];
        for (int i = 0; i < n; i++) h[offset + i] = (byte)s[i];
        for (int i = n; i < len; i++) h[offset + i] = 0;
        if (digits < 0) h[offset + len - 1] = 0;
    }
}
