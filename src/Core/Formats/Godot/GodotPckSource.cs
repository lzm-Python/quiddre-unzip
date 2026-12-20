using System.IO;
using System.Text;

namespace Quiddre.Core.Formats.Godot;

/// <summary>
/// Godot 的 .pck 资源包（GDPC）。v1 是 Godot 3，v2 是 Godot 4，头部多一个 flags 和 64 位数据基址。
/// 表里每条是「路径 + 偏移 + 大小 + MD5(+flags)」，路径按 4 字节对齐。
/// </summary>
public sealed class GodotPckSource : IArchiveSource
{
    private sealed class Entry
    {
        public string Name = "";
        public long Offset;
        public long Size;
    }

    private readonly FileStream _fs;
    private readonly List<Entry> _entries;
    private readonly List<ArchiveItem> _items = new();

    public string FormatName { get; }
    public List<ArchiveItem> Items => _items;

    private GodotPckSource(FileStream fs, List<Entry> entries, string formatName)
    {
        _fs = fs;
        _entries = entries;
        FormatName = formatName;
        foreach (var e in entries)
            _items.Add(new ArchiveItem { Path = e.Name, Size = e.Size, IsDirectory = false });
    }

    public static GodotPckSource Open(string path)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        try
        {
            var br = new BinaryReader(fs, Encoding.UTF8, true);
            if (fs.Length < 88) throw new InvalidDataException("文件太短，不是 Godot .pck");
            if (!(br.ReadByte() == 'G' && br.ReadByte() == 'D' && br.ReadByte() == 'P' && br.ReadByte() == 'C'))
                throw new InvalidDataException("不是 Godot .pck（开头没有 GDPC 标记）");

            uint packVersion = br.ReadUInt32();
            if (packVersion != 1 && packVersion != 2)
                throw new InvalidDataException("暂不认识这个 Godot 包版本：" + packVersion);

            uint major = br.ReadUInt32();
            uint minor = br.ReadUInt32();
            uint patch = br.ReadUInt32();

            uint flags = 0;
            long fileBase = 0;
            if (packVersion == 2)
            {
                flags = br.ReadUInt32();
                fileBase = (long)br.ReadUInt64();
                if ((flags & 1) != 0)
                    throw new InvalidDataException("这个 Godot 包是加密的（要用作者给的密钥），暂不支持");
            }

            // v1 头：4+4+12+64 = 84；v2 头：再加 flags(4) 和 file_base(8) = 96
            long tableStart = packVersion == 2 ? 96 : 84;
            bool rel = packVersion == 2 && (flags & 2) != 0;
            bool hasEntryFlags = packVersion == 2;

            // 路径补齐方式各家写法略有差异，两种都试，能对上偏移的那种才算数
            List<Entry>? entries = TryParse(br, tableStart, fs.Length, rel, fileBase, hasEntryFlags, true)
                                   ?? TryParse(br, tableStart, fs.Length, rel, fileBase, hasEntryFlags, false);
            if (entries == null) throw new InvalidDataException("Godot 包的文件表读不通（可能已损坏）");

            string name = $"Godot 资源包（{major}.{minor}.{patch}）";
            return new GodotPckSource(fs, entries, name);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    private static List<Entry>? TryParse(BinaryReader br, long tableStart, long len, bool rel,
                                         long fileBase, bool hasEntryFlags, bool padFromPlen)
    {
        try
        {
            br.BaseStream.Seek(tableStart, SeekOrigin.Begin);
            uint count = br.ReadUInt32();
            if (count == 0 || count > 2_000_000) return null;

            var list = new List<Entry>((int)count);
            for (uint i = 0; i < count; i++)
            {
                uint plen = br.ReadUInt32();
                if (plen == 0 || plen > 4096) return null;
                var raw = br.ReadBytes((int)plen);
                if (raw.Length != plen) return null;

                int z = Array.IndexOf(raw, (byte)0);
                string name = Encoding.UTF8.GetString(raw, 0, z >= 0 ? z : raw.Length);
                if (name.Length == 0) return null;
                if (name.Any(c => c < 32)) return null;

                if (plen % 4 != 0) br.ReadBytes((int)(4 - plen % 4));

                ulong ofs = br.ReadUInt64();
                ulong size = br.ReadUInt64();
                br.ReadBytes(16);                       // MD5
                if (hasEntryFlags) br.ReadUInt32();     // v2 每条还带 flags

                long abs = rel ? fileBase + (long)ofs : (long)ofs;
                if (abs < 0 || abs + (long)size > len) return null;
                // Godot 的路径都带 res:// 前缀，解出来没必要留着
                string clean = name.StartsWith("res://", StringComparison.Ordinal) ? name[6..] : name;
                list.Add(new Entry { Name = clean.Replace('\\', '/'), Offset = abs, Size = (long)size });
            }
            return list;
        }
        catch { return null; }
    }

    private Entry Find(string path)
    {
        string key = path.Replace('\\', '/');
        return _entries.FirstOrDefault(e => e.Name == key)
               ?? throw new FileNotFoundException("包里没有这个文件：" + path);
    }

    public byte[] ReadEntry(string entryPath)
    {
        var e = Find(entryPath);
        var buf = new byte[e.Size];
        _fs.Seek(e.Offset, SeekOrigin.Begin);
        int read = 0;
        while (read < buf.Length)
        {
            int n = _fs.Read(buf, read, buf.Length - read);
            if (n <= 0) throw new EndOfStreamException("包被截断，读不到完整内容：" + entryPath);
            read += n;
        }
        return buf;
    }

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
        var buf = new byte[1 << 16];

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

                _fs.Seek(e.Offset, SeekOrigin.Begin);
                long left = e.Size;
                using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16,
                                                FileOptions.SequentialScan))
                {
                    while (left > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        int want = (int)Math.Min(buf.Length, left);
                        int n = _fs.Read(buf, 0, want);
                        if (n <= 0) throw new EndOfStreamException("包被截断");
                        dst.Write(buf, 0, n);
                        left -= n;
                    }
                }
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
