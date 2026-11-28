using System.IO;
using System.Text;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace Quiddre.Core;

public sealed class ArchiveSession : IArchiveSource
{
    private readonly IArchive _archive;
    private string? _tempPath;

    public string FilePath { get; }
    public FormatInfo Format { get; }
    public string FormatName => Format.Name;
    public List<ArchiveItem> Items { get; } = new();
    public bool NeedsPassword { get; private set; }
    public string? Note { get; set; }

    private ArchiveSession(string path, IArchive archive, FormatInfo fmt)
    {
        FilePath = path;
        _archive = archive;
        Format = fmt;
        foreach (var e in archive.Entries)
        {
            Items.Add(new ArchiveItem
            {
                Path = (e.Key ?? "").Replace('\\', '/'),
                IsDirectory = e.IsDirectory,
                Size = e.Size,
                Modified = e.LastModifiedTime,
                Encrypted = e.IsEncrypted
            });
        }
    }

    public static ArchiveSession Open(string path, string? password = null, Encoding? legacy = null)
    {
        var fmt = FormatDb.Resolve(path);
        var opts = new ReaderOptions
        {
            Password = password,
            LeaveStreamOpen = false
        };
        if (legacy != null)
            opts.ArchiveEncoding = new ArchiveEncoding { Default = legacy, CustomDecoder = null };

        try
        {
            // tar.gz / tar.bz2 / tar.xz：先剥掉外层压缩，再按 tar 打开
            string? unwrapped = UnwrapCompressedTar(path);
            if (unwrapped != null)
            {
                var innerArchive = ArchiveFactory.OpenArchive(unwrapped, opts);
                return new ArchiveSession(path, innerArchive, fmt) { _tempPath = unwrapped };
            }

            var archive = ArchiveFactory.OpenArchive(path, opts);
            var session = new ArchiveSession(path, archive, fmt);

            // tar.gz / tar.bz2 / tar.xz 这层包装：里面只有一个 .tar，自动进去
            if (session.Items.Count == 1 &&
                !session.Items[0].IsDirectory &&
                session.Items[0].Path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
            {
                string temp = Path.Combine(Path.GetTempPath(), "Quiddre", Guid.NewGuid().ToString("N") + ".tar");
                Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
                using (var es = archive.Entries.First().OpenEntryStream())
                using (var fs = File.Create(temp))
                    es.CopyTo(fs);
                archive.Dispose();
                var inner = ArchiveFactory.OpenArchive(temp, opts);
                return new ArchiveSession(path, inner, fmt) { _tempPath = temp };
            }
            return session;
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("PASSWORD");
        }
    }

    private static string? UnwrapCompressedTar(string path)
    {
        string lower = path.ToLowerInvariant();
        bool gz = lower.EndsWith(".tar.gz") || lower.EndsWith(".tgz");
        bool bz = lower.EndsWith(".tar.bz2") || lower.EndsWith(".tbz") || lower.EndsWith(".tbz2");
        bool xz = lower.EndsWith(".tar.xz") || lower.EndsWith(".txz");
        if (!gz && !bz && !xz) return null;

        string temp = Path.Combine(Path.GetTempPath(), "Quiddre", Guid.NewGuid().ToString("N") + ".tar");
        Directory.CreateDirectory(Path.GetDirectoryName(temp)!);

        try
        {
            if (gz)
            {
                using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var gzip = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress);
                using var output = File.Create(temp);
                gzip.CopyTo(output);
            }
            else
            {
                string? exe = Formats.External.SevenZipSource.FindEngine();
                if (exe == null) return null;
                var psi = new System.Diagnostics.ProcessStartInfo(exe)
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                foreach (var a in new[] { "e", "-so", path }) psi.ArgumentList.Add(a);
                using var p = System.Diagnostics.Process.Start(psi)!;
                using (var output = File.Create(temp))
                    p.StandardOutput.BaseStream.CopyTo(output);
                p.WaitForExit();
            }

            using var fs = new FileStream(temp, FileMode.Open, FileAccess.Read);
            var head = new byte[512];
            fs.Read(head, 0, 512);
            if (head.Length < 262 || head[257] != 'u' || head[258] != 's' || head[259] != 't')
            {
                File.Delete(temp);
                return null;
            }
            return temp;
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            return null;
        }
    }

    public long TotalSelectedBytes(ISet<string>? selected)
    {
        long total = 0;
        foreach (var i in Items)
        {
            if (i.IsDirectory) continue;
            if (selected != null && !selected.Contains(i.Path)) continue;
            total += Math.Max(i.Size, 0);
        }
        return total;
    }

    public void Extract(string destDir, ISet<string>? selected,
                        IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);
        long total = TotalSelectedBytes(selected);
        long done = 0;
        int count = 0;
        int totalCount = Items.Count(i => !i.IsDirectory && (selected == null || selected.Contains(i.Path)));

        foreach (var entry in _archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.IsDirectory) continue;

            string key = (entry.Key ?? "").Replace('\\', '/');
            if (selected != null && !selected.Contains(key)) continue;

            string target = Safety.Resolve(destDir, key);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            long written = 0;
            using (var input = entry.OpenEntryStream())
            using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                var buf = new byte[1 << 16];
                int n;
                while ((n = input.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    output.Write(buf, 0, n);
                    written += n;
                    done += n;

                    if (written > Safety.MaxSingleFileBytes || done > Safety.MaxTotalBytes)
                        throw new InvalidOperationException("解压量超过安全上限，已中止");

                    if (progress != null && (written & 0xFFFFF) == 0)
                        progress.Report(new ProgressInfo
                        {
                            Current = key,
                            Percent = total > 0 ? (int)Math.Min(99, done * 100 / total) : 0,
                            DoneBytes = done,
                            TotalBytes = total
                        });
                }
            }

            count++;
            progress?.Report(new ProgressInfo
            {
                Current = key,
                Percent = totalCount == 0 ? 100 : (int)Math.Min(100, count * 100L / totalCount),
                DoneBytes = done,
                TotalBytes = total
            });

            if (entry.LastModifiedTime.HasValue)
                try { File.SetLastWriteTime(target, entry.LastModifiedTime.Value); } catch { }
        }
    }

    public byte[] ReadEntry(string entryPath)
    {
        var entry = _archive.Entries.FirstOrDefault(
            e => (e.Key ?? "").Replace('\\', '/') == entryPath && !e.IsDirectory);
        if (entry == null) throw new FileNotFoundException(entryPath);
        using var s = entry.OpenEntryStream();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public void Dispose()
    {
        _archive.Dispose();
        if (_tempPath != null)
        {
            try { File.Delete(_tempPath); } catch { }
        }
    }
}
