using System.IO;
using System.IO.Compression;

namespace Quiddre.Core.Formats.Unity;

/// <summary>
/// Unity WebGL 发布出来的 .unityweb：外壳是 gzip 或 brotli，里面装的不一定是压缩包
/// （可能是 .data 资源包、.wasm 代码、.js 框架）。这里先把外壳剥掉，
/// 剥出来要是 UnityFS 就直接按资源包列目录，不是就给一个文件让你取走。
/// </summary>
public sealed class UnityWebSource : IArchiveSource
{
    private readonly IArchiveSource _inner;
    private readonly string? _temp;

    public string FormatName => _inner.FormatName + "（.unityweb）";
    public List<ArchiveItem> Items => _inner.Items;

    private UnityWebSource(IArchiveSource inner, string? temp)
    {
        _inner = inner;
        _temp = temp;
    }

    public static UnityWebSource Open(string path)
    {
        string temp = Path.Combine(Path.GetTempPath(), "quiddre-web-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            bool gzip;
            using (var probe = File.OpenRead(path))
            {
                int a = probe.ReadByte(), b = probe.ReadByte();
                gzip = a == 0x1F && b == 0x8B;
            }

            using (var src = File.OpenRead(path))
            using (Stream dec = gzip
                       ? new GZipStream(src, CompressionMode.Decompress)
                       : new BrotliStream(src, CompressionMode.Decompress))
            using (var dst = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                dec.CopyTo(dst);
            }

            // 剥完是 UnityFS 就当资源包打开
            if (UnityBundleSource.LooksLikeBundle(temp))
            {
                var bundle = UnityBundleSource.Open(temp);
                return new UnityWebSource(bundle, temp);
            }

            // 不是资源包：当成一个单文件交出去，名字就是去掉 .unityweb 的原名
            string name = Path.GetFileName(path);
            if (name.EndsWith(".unityweb", StringComparison.OrdinalIgnoreCase)) name = name[..^9];
            if (name.Length == 0) name = "解包结果";
            return new UnityWebSource(new SingleFileSource(temp, name), temp);
        }
        catch
        {
            try { File.Delete(temp); } catch { }
            throw;
        }
    }

    public byte[] ReadEntry(string entryPath) => _inner.ReadEntry(entryPath);

    public ExtractReport Extract(string destDir, ISet<string>? selected,
                                 IProgress<ProgressInfo>? progress, CancellationToken ct)
        => _inner.Extract(destDir, selected, progress, ct);

    public void Dispose()
    {
        _inner.Dispose();
        if (_temp != null)
        {
            try { File.Delete(_temp); } catch { }
        }
    }

    /// <summary>单文件外壳：只是把临时文件当一条记录交出去。</summary>
    private sealed class SingleFileSource : IArchiveSource
    {
        private readonly string _path;
        private readonly string _name;
        private readonly long _size;

        public string FormatName => "Unity WebGL 数据";
        public List<ArchiveItem> Items { get; } = new();

        public SingleFileSource(string path, string name)
        {
            _path = path;
            _name = name;
            _size = new FileInfo(path).Length;
            Items.Add(new ArchiveItem { Path = name, Size = _size });
        }

        public byte[] ReadEntry(string entryPath)
        {
            if (!entryPath.Replace('\\', '/').Equals(_name, StringComparison.Ordinal))
                throw new FileNotFoundException("这里没有这个文件：" + entryPath);
            if (_size > int.MaxValue) throw new InvalidOperationException("文件太大，用解压功能取");
            return File.ReadAllBytes(_path);
        }

        public ExtractReport Extract(string destDir, ISet<string>? selected,
                                     IProgress<ProgressInfo>? progress, CancellationToken ct)
        {
            Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
            var report = new ExtractReport();
            if (selected != null && !selected.Contains(_name)) return report;

            try
            {
                string target = EntryPath.Combine(destDir, EntryPath.Sanitize(_name));
                string? parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.Copy(_path, target, true);
                report.Ok++;
            }
            catch (Exception ex) { report.Fail(_name, ex.Message); }

            progress?.Report(new ProgressInfo { Phase = "解压", Percent = 100, DoneBytes = _size, TotalBytes = _size });
            return report;
        }

        public void Dispose() { }
    }
}
