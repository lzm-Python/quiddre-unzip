using System.IO;
using System.Text;

namespace Quiddre.Core.Formats.Cpk;

/// <summary>
/// CriWare 的 .cpk 资源包（很多日系游戏用它装音频、视频、脚本）。
///
/// 结构是三段：
/// 1. 文件头：<c>"CPK "</c> + 4 字节 + u64 表长度 + UTF 表（全包参数：TOC 位置、数据区起点、文件数、对齐）。
///    文件头附近 0x800-6 处还会写 <c>"(c)CRI"</c> 版权串，可用来确认。
/// 2. TOC 表：<c>"TOC "</c> + 4 字节 + u64 表长度 + UTF 表（每个文件一行：目录名、文件名、偏移、大小）。
/// 3. 数据区：从 ContentOffset 开始，条目里的偏移是相对数据区（少数包是相对 TOC）的。
///
/// UTF 表是 CRI 自己的二进制表格式：列定义（标志字节 + 列名偏移）+ 定长行 + 字符串池 + 数据池。
/// 存储方式分「每行都存 / 恒为 0 / 常量」三种，只有每行的那些才占行宽。
/// 表本身可能被加密（前 4 字节不是 @UTF），这种情况要游戏密钥，这里只报出来。
/// </summary>
public sealed class CpkSource : IArchiveSource
{
    private sealed class Entry
    {
        public string Name = "";
        public long Offset;
        public long Size;        // 包里长度
        public long ExtractSize; // 解开后长度
    }

    private readonly FileStream _fs;
    private readonly List<Entry> _entries;
    private readonly List<ArchiveItem> _items = new();

    public string FormatName { get; }
    public List<ArchiveItem> Items => _items;

    private CpkSource(FileStream fs, List<Entry> entries, string formatName)
    {
        _fs = fs;
        _entries = entries;
        FormatName = formatName;
        foreach (var e in entries)
            _items.Add(new ArchiveItem { Path = e.Name, Size = e.ExtractSize > 0 ? e.ExtractSize : e.Size, IsDirectory = false });
    }

    public static CpkSource Open(string path)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        try
        {
            if (fs.Length < 0x30) throw new InvalidDataException("文件太短，不是 CPK");
            var br = new BinaryReader(fs, Encoding.UTF8, true);

            var headTable = ReadPacket(br, "CPK ", path);
            if (headTable.Rows.Count == 0) throw new InvalidDataException("CPK 头部表是空的");
            var head = headTable.Rows[0];
            ulong tocOffset = head.GetU64("TocOffset", 0xFFFFFFFFFFFFFFFF);
            ulong contentOffset = head.GetU64("ContentOffset", 0xFFFFFFFFFFFFFFFF);
            bool headerEncrypted = headTable.Encrypted;

            if (tocOffset == 0xFFFFFFFFFFFFFFFF)
                throw new InvalidDataException("这个 CPK 没有 TOC（可能是只有一层的旧包），暂不支持");
            if (tocOffset >= (ulong)fs.Length)
                throw new InvalidDataException("CPK 的 TOC 位置不对，文件可能被截断");

            fs.Seek((long)tocOffset, SeekOrigin.Begin);
            var tocTable = ReadPacket(br, "TOC ", path);
            var toc = tocTable;

            // 条目里的偏移是相对的：有的包相对数据区，有的相对 TOC，有的干脆是绝对偏移。
            // 三种都试，哪种能让所有条目都落在文件里就用哪种（拿真实文件核过再收紧）。
            var raw = new List<(string name, ulong off, long size, long extract)>();
            foreach (var row in tocTable.Rows)
            {
                string dir = row.GetString("DirName");
                string name = row.GetString("FileName");
                string full = (dir.Length > 0 ? dir.TrimEnd('/', '\\') + "/" : "") + name;
                if (full.Length == 0) continue;
                raw.Add((full.Replace('\\', '/'), row.GetU64("FileOffset", 0),
                         (long)row.GetU64("FileSize", 0), (long)row.GetU64("ExtractSize", 0)));
            }
            if (raw.Count == 0) throw new InvalidDataException("CPK 的 TOC 里没有读到任何文件条目");

            long length = fs.Length;
            long tocRegionStart = (long)tocOffset;
            long tocRegionEnd = (long)tocOffset + 16 + tocTable.RawLength;

            // 条目偏移的基准：按规格是数据区（ContentOffset），有些包写成相对 TOC 或绝对偏移。
            // 按这个顺序试，第一个让所有条目都落在文件里、且不压在 TOC 上的就采用。
            var bases = new List<long>();
            if (contentOffset != 0xFFFFFFFFFFFFFFFF && contentOffset < (ulong)length)
                bases.Add((long)contentOffset);
            if ((long)tocOffset < length) bases.Add((long)tocOffset);
            bases.Add(0);

            long chosenBase = long.MinValue;
            foreach (long candidate in bases)
            {
                bool all = true;
                foreach (var r in raw)
                {
                    long at = (long)r.off + candidate;
                    long sz = r.size > 0 ? r.size : r.extract;
                    if (at < 0 || sz < 0 || at + sz > length) { all = false; break; }
                    if (at < tocRegionEnd && at + Math.Max(1, sz) > tocRegionStart) { all = false; break; }
                }
                if (all) { chosenBase = candidate; break; }
            }
            if (chosenBase == long.MinValue)
                throw new InvalidDataException("CPK 的文件偏移对不上（三种基准都不成立），可能这个包用了别的布局或表是加密的");

            var entries = new List<Entry>(raw.Count);
            foreach (var r in raw)
                entries.Add(new Entry
                {
                    Name = r.name,
                    Offset = (long)r.off + chosenBase,
                    Size = r.size,
                    ExtractSize = r.extract > 0 ? r.extract : r.size
                });

            string name2 = "CriWare CPK 资源包（" + entries.Count + " 个文件" +
                           (headerEncrypted ? "，表已加密" : "") + "）";
            return new CpkSource(fs, entries, name2);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    /// <summary>读一个 CRI 包块：4 字节 ID + 4 字节 + u64 表长 + UTF 表。</summary>
    private static UtfTable ReadPacket(BinaryReader br, string id, string path)
    {
        long start = br.BaseStream.Position;
        string magic = Encoding.ASCII.GetString(br.ReadBytes(4));
        if (magic != id)
            throw new InvalidDataException("CPK 结构不对：应该在这里遇到 " + id.Trim() + "，实际是 " + magic);

        br.ReadInt32();                                  // 保留字段
        long len = br.ReadInt64();
        if (len <= 0 || start + 16 + len > br.BaseStream.Length)
            throw new InvalidDataException("CPK 表长度不对，文件可能被截断");

        var blob = br.ReadBytes((int)len);
        bool encrypted = !(blob.Length >= 4 && blob[0] == (byte)'@' && blob[1] == (byte)'U' &&
                           blob[2] == (byte)'T' && blob[3] == (byte)'F');
        if (encrypted)
            throw new NotSupportedException("这个 CPK 的表是加密的（要游戏自带的密钥），这个版本只支持未加密的表：" + path);
        var table = UtfTable.Parse(blob);
        table.RawLength = 16 + len;
        return table;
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
        if (e.Size != e.ExtractSize)
            throw new NotSupportedException("这个文件在 CPK 里是 CRILAYLA 压缩的，这个版本还没做它的解压（需要先有真实样本核对格式）");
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

        long total = _entries.Sum(e => Math.Max(0, e.ExtractSize));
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
                if (e.Size != e.ExtractSize)
                    throw new NotSupportedException("CRILAYLA 压缩，暂不支持");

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

            done += Math.Max(0, e.ExtractSize);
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

/// <summary>CRI 的 UTF 二进制表。列标志的低 4 位是类型，高 4 位是存储方式。</summary>
internal sealed class UtfTable
{
    public sealed class Col
    {
        public string Name = "";
        public int Flags;
        public int Size = -1;    // 每行占多少字节，-1 待算
        public int RowOffset = -1;
        public object? Constant;   // 常量列（存储方式 3/7）的值
        /// <summary>高 4 位：0x5 = 每行都存，0x3/0x7 = 全表一个常量，0x1 = 恒为零。</summary>
        public int Storage => (Flags & 0xF0) >> 4;
        public bool PerRow => Storage == 5 || Storage == 0;
        public int Type => Flags & 0x0F;
    }

    public sealed class Row
    {
        public required UtfTable Table;
        public required byte[] Blob;
        public required int Base;

        public object? Get(string column)
        {
            return Table.GetValue(this, column);
        }

        public string GetString(string column) => Get(column) as string ?? "";

        public ulong GetU64(string column, ulong fallback)
        {
            var v = Get(column);
            return v switch
            {
                null => fallback,
                ulong u => u,
                long l => (ulong)l,
                uint i => i,
                int si => (ulong)Math.Max(0, si),
                ushort us => us,
                byte b => b,
                _ => fallback
            };
        }

        public uint GetU32(string column, uint fallback) => (uint)GetU64(column, fallback);
    }

    public bool Encrypted;
    /// <summary>这个表块在文件里一共占多少字节（含 16 字节块头）。</summary>
    public long RawLength;
    public readonly List<Col> Columns = new();
    public readonly List<Row> Rows = new();
    private byte[] _blob = Array.Empty<byte>();
    private int _stringsBase;
    private int _dataBase;

    public static UtfTable Parse(byte[] blob)
    {
        var t = new UtfTable { _blob = blob };
        int p = 0;
        if (Encoding.ASCII.GetString(blob, 0, 4) != "@UTF") throw new InvalidDataException("UTF 表头不对");
        p = 4;
        int tableSize = BitConverter.ToInt32(blob, p);
        int rowsOff = BitConverter.ToInt32(blob, p + 4);
        int stringsOff = BitConverter.ToInt32(blob, p + 8);
        int dataOff = BitConverter.ToInt32(blob, p + 12);
        p += 16;
        // 表内偏移都是相对「魔数之后第 8 字节」
        int adj = 8;
        int rowsBase = rowsOff + adj;
        t._stringsBase = stringsOff + adj;
        t._dataBase = dataOff + adj;
        int tableName = BitConverter.ToInt32(blob, p); p += 4;
        int numCols = BitConverter.ToInt16(blob, p); p += 2;
        int rowLen = BitConverter.ToInt16(blob, p); p += 2;
        int numRows = BitConverter.ToInt32(blob, p); p += 4;

        for (int i = 0; i < numCols; i++)
        {
            var c = new Col { Flags = blob[p++] };
            if (c.Flags == 0)
            {
                p += 3;
                c.Flags = blob[p++];
            }
            int nameOff = BitConverter.ToInt32(blob, p); p += 4;
            c.Name = CStr(blob, t._stringsBase + nameOff);
            t.Columns.Add(c);
        }

        // 先按类型算每列行宽（只有「每行都存」的列占行宽），再读常量列的值
        int off = 0;
        foreach (var c in t.Columns)
        {
            if (c.PerRow)
            {
                c.RowOffset = off;
                c.Size = TypeSize(t, c.Type);
                off += c.Size;
            }
        }
        int constantAt = p;
        foreach (var c in t.Columns)
        {
            if (c.PerRow) continue;
            int size = TypeSize(t, c.Type);
            c.Size = size;
            if (c.Storage == 1) { c.Constant = 0UL; continue; }
            if (constantAt + size <= blob.Length)
                c.Constant = t.ReadAt(blob, constantAt, c.Type);
            constantAt += size;
        }

        for (int r = 0; r < numRows; r++)
            t.Rows.Add(new Row { Table = t, Blob = blob, Base = rowsBase + r * rowLen });

        return t;
    }

    private static int TypeSize(UtfTable t, int type)
    {
        return type switch
        {
            0 or 1 => 1,
            2 or 3 => 2,
            4 or 5 => 4,
            6 or 7 => 8,
            8 => 4,
            0x0A => 4,     // 字符串：字符串池里的偏移
            0x0B => 4,     // 数据块：数据池里的偏移
            _ => 4
        };
    }

    private static string CStr(byte[] blob, int at)
    {
        if (at < 0 || at >= blob.Length) return "";
        int end = at;
        while (end < blob.Length && blob[end] != 0) end++;
        return Encoding.UTF8.GetString(blob, at, end - at);
    }

    internal object? GetValue(Row row, string column)
    {
        var c = Columns.FirstOrDefault(x => x.Name == column);
        if (c == null) return null;
        if (!c.PerRow) return c.Storage == 1 ? 0UL : c.Constant;

        int at = row.Base + c.RowOffset;
        if (at < 0 || at + c.Size > _blob.Length) return null;
        return ReadAt(_blob, at, c.Type);
    }

    /// <summary>按列类型从指定位置读一个值。</summary>
    internal object? ReadAt(byte[] blob, int at, int type)
    {
        if (at < 0 || at >= blob.Length) return null;
        return type switch
        {
            0 => (ulong)blob[at],
            1 => (ulong)(sbyte)blob[at],
            2 => (ulong)BitConverter.ToUInt16(blob, at),
            3 => (ulong)BitConverter.ToInt16(blob, at),
            4 => (ulong)BitConverter.ToUInt32(blob, at),
            5 => (ulong)BitConverter.ToInt32(blob, at),
            6 => BitConverter.ToUInt64(blob, at),
            7 => (ulong)BitConverter.ToInt64(blob, at),
            8 => BitConverter.ToSingle(blob, at),
            0x0A => CStr(blob, _stringsBase + BitConverter.ToInt32(blob, at)),
            _ => null
        };
    }
}




