using System.IO;
using System.Linq;
using System.Text;

namespace Quiddre.Core.Formats.Cpk;

/// <summary>
/// CriWare 的 .cpk 资源包（很多日系游戏用它装音频、视频、脚本）。
///
/// 结构是几块连起来的，每块都是「4 字节 ID + 4 字节 + u64 表长度 + UTF 表」：
/// 1. <c>"CPK "</c> 头块：全包参数（TOC 位置、数据区起点、文件数、对齐）。文件头 0x800-6 处写 <c>"(c)CRI"</c> 版权串。
/// 2. <c>"TOC "</c> 块：每个文件一行（目录名、文件名、偏移、包内大小、解开后大小、ID）。
/// 3. 可选 <c>"ITOC"</c>（按 ID 排的文件表）、<c>"ETOC"</c>（时间戳）、<c>"GTOC"</c>（分组）。
///
/// 条目偏移的基准看布局：数据跟在 TOC 后面时，偏移是相对 TOC 的；数据在前时相对数据区（ContentOffset）。
/// 这里按这个先后判定，两种都不成立再退回绝对偏移。
///
/// 有的包根本没存文件名（CRI 打包器里叫「Enable Filename info: False」），这时靠 ITOC 里按 ID 排的
/// 大小表 + 数据区顺序把条目拼出来，名字只能编成 FILE_0001 这种。
///
/// 单个条目若是 CRILAYLA 压缩的（包内大小 != 解开后大小），交给 <see cref="Crilayla"/> 解。
///
/// 注意 UTF 表是**大端**的（CPK 自己的字段是小端），表体也可能被 CRI 的异或流混淆——那只是掩码，不需要密钥。
/// </summary>
public sealed class CpkSource : IArchiveSource
{
    private const ulong None = 0xFFFFFFFFFFFFFFFF;

    private sealed class Entry
    {
        public string Name = "";
        public long Offset;
        public long Size;        // 包里长度
        public long ExtractSize; // 解开后长度

        public bool Compressed => ExtractSize > 0 && Size != ExtractSize;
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

            ulong tocOffset = head.GetU64("TocOffset", None);
            ulong contentOffset = head.GetU64("ContentOffset", None);
            ulong itocOffset = head.GetU64("ItocOffset", None);
            int align = (int)head.GetU64("Align", 0);
            bool headerEncrypted = headTable.Encrypted;   // 只是异或流混淆，不需要密钥

            long length = fs.Length;
            long contentL = contentOffset == None ? -1 : (long)contentOffset;
            var notes = new List<string>();
            if (headerEncrypted) notes.Add("表是混淆的");

            List<Entry> entries;
            bool tocUsable = tocOffset != None && tocOffset < (ulong)length;

            if (!tocUsable)
            {
                entries = BuildFromItoc(fs, br, itocOffset, contentL, align);
                if (entries.Count == 0)
                    throw new InvalidDataException((tocOffset == None
                        ? "这个 CPK 没有 TOC（可能是只有一层的旧包），ITOC 也没读出来"
                        : "CPK 的 TOC 位置不对，文件可能被截断") +
                        (ItocProblem.Length > 0 ? "（ITOC：" + ItocProblem + "）" : ""));
                notes.Add("按 ID 编号（包里没存文件名）");
            }
            else
            {
                fs.Seek((long)tocOffset, SeekOrigin.Begin);
                var tocTable = ReadPacket(br, "TOC ", path);
                bool hasNames = tocTable.Columns.Any(c => c.Name == "FileName" || c.Name == "DirName");

                if (tocTable.Rows.Count == 0)
                {
                    entries = BuildFromItoc(fs, br, itocOffset, contentL, align);
                    if (entries.Count == 0) throw new InvalidDataException("CPK 的 TOC 里没有读到任何文件条目");
                    notes.Add("按 ID 编号（包里没存文件名）");
                }
                else
                {
                    long tocRegionStart = (long)tocOffset;
                    long tocRegionEnd = (long)tocOffset + tocTable.RawLength;
                    entries = FromToc(tocTable, tocRegionStart, tocRegionEnd, contentL, length, hasNames, itocOffset, fs, br);

                    if (entries.Count == 0 && !hasNames)
                    {
                        entries = BuildFromItoc(fs, br, itocOffset, contentL, align);
                        if (entries.Count > 0) notes.Add("按 ID 编号（包里没存文件名）");
                    }
                    if (entries.Count == 0)
                        throw new InvalidDataException("CPK 的文件偏移对不上（相对 TOC、相对数据区、绝对偏移都不成立），包可能被截断或用了别的布局");
                    if (!hasNames && !notes.Contains("按 ID 编号（包里没存文件名）")) notes.Add("按 ID 编号（包里没存文件名）");
                }
            }

            int compressed = entries.Count(e => e.Compressed);
            string name2 = "CriWare CPK 资源包（" + entries.Count + " 个文件" +
                           (compressed > 0 ? "，其中 " + compressed + " 个是 CRILAYLA 压的" : "") +
                           (notes.Count > 0 ? "，" + string.Join("，", notes) : "") + "）";
            return new CpkSource(fs, entries, name2);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    /// <summary>按 TOC 的行拼条目；文件名缺失时用 ID 编名字。偏移基准三种候选都试，都不成立返回空表。</summary>
    private static List<Entry> FromToc(UtfTable tocTable, long tocRegionStart, long tocRegionEnd,
                                       long contentL, long length, bool hasNames,
                                       ulong itocOffset, FileStream fs, BinaryReader br)
    {
        var raw = new List<(string name, ulong off, long size, long extract, int id)>();
        int index = 0;
        foreach (var row in tocTable.Rows)
        {
            index++;
            string dir = row.GetString("DirName");
            string name = row.GetString("FileName");
            int id = (int)row.GetU64("ID", 0xFFFFFFFF);
            if (!hasNames)
            {
                name = "FILE_" + (id != -1 ? id.ToString("D4") : index.ToString("D4"));
            }
            else
            {
                if (name.Length == 0 && id != -1) name = "FILE_" + id.ToString("D4");
            }
            string full = (dir.Length > 0 ? dir.TrimEnd('/', '\\') + "/" : "") + name;
            if (full.Length == 0) continue;
            raw.Add((full.Replace('\\', '/'), row.GetU64("FileOffset", 0),
                     (long)row.GetU64("FileSize", 0), (long)row.GetU64("ExtractSize", 0), id));
        }
        if (raw.Count == 0) return new List<Entry>();

        // TOC 里没写大小（只有 ID）的包，大小从 ITOC 里补
        if (!hasNames && raw.All(r => r.size == 0))
        {
            var sizes = ItocSizes(fs, br, itocOffset);
            if (sizes.Count > 0)
            {
                for (int i = 0; i < raw.Count; i++)
                {
                    if (raw[i].id == -1) continue;
                    if (sizes.TryGetValue(raw[i].id, out var s))
                        raw[i] = (raw[i].name, raw[i].off, s.size, s.extract, raw[i].id);
                }
            }
        }

        var bases = new List<long>();
        if (contentL > 0 && tocRegionStart < contentL) { bases.Add(tocRegionStart); bases.Add(contentL); }
        else if (contentL > 0) { bases.Add(contentL); bases.Add(tocRegionStart); }
        else bases.Add(tocRegionStart);
        bases.Add(0);

        long chosenBase = long.MinValue;
        foreach (long candidate in bases)
        {
            if (candidate < 0 || candidate > length) continue;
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
        if (chosenBase == long.MinValue) return new List<Entry>();

        var entries = new List<Entry>(raw.Count);
        foreach (var r in raw)
            entries.Add(new Entry
            {
                Name = r.name,
                Offset = (long)r.off + chosenBase,
                Size = r.size,
                ExtractSize = r.extract > 0 ? r.extract : r.size
            });
        return entries;
    }

    /// <summary>上一次读 ITOC 失败的原因（给报错文案用）。</summary>
    private static string ItocProblem = "";

    /// <summary>一次性读完 ITOC：DataL 放小文件的长度（16 位），DataH 放大文件的长度（32 位）。</summary>
    private static Dictionary<int, (long size, long extract)> ItocSizes(FileStream fs, BinaryReader br, ulong itocOffset)
    {
        var map = new Dictionary<int, (long size, long extract)>();
        ItocProblem = "";
        if (itocOffset == None || itocOffset >= (ulong)fs.Length) { ItocProblem = "头里没写 ITOC 位置"; return map; }

        try
        {
            fs.Seek((long)itocOffset, SeekOrigin.Begin);
            var itoc = ReadPacket(br, "ITOC", "");
            if (itoc.Rows.Count == 0) { ItocProblem = "ITOC 表里没有行"; return map; }

            foreach (var part in new[] { "DataL", "DataH" })
            {
                var blob = itoc.GetData(itoc.Rows[0], part);
                if (blob == null) { ItocProblem = part + " 取不到"; continue; }
                var sub = UtfTable.Parse(blob);
                foreach (var r in sub.Rows)
                {
                    uint raw = r.GetU32("ID", 0xFFFFFFFF);
                    if (raw == 0xFFFFFFFF) continue;
                    int id = (int)raw;
                    long size = (long)r.GetU64("FileSize", 0);
                    long ext = (long)r.GetU64("ExtractSize", 0);
                    if (size == 0 && ext == 0) continue;
                    if (map.TryGetValue(id, out var old))
                    {
                        if (size == 0) size = old.size;
                        if (ext == 0) ext = old.extract;
                    }
                    map[id] = (size, ext);
                }
            }
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is EndOfStreamException || ex is ArgumentException)
        {
            ItocProblem = ex.Message;
            return map;
        }

        return map;
    }

    /// <summary>没有 TOC 的包：按 ID 排序，数据区顺序 + 对齐把偏移算出来。</summary>
    private static List<Entry> BuildFromItoc(FileStream fs, BinaryReader br, ulong itocOffset, long contentOffset, int align)
    {
        var list = new List<Entry>();
        var map = ItocSizes(fs, br, itocOffset);
        if (map.Count == 0) return list;

        long at = contentOffset > 0 ? contentOffset : 0;
        foreach (var id in map.Keys.OrderBy(x => x))
        {
            var (size, ext) = map[id];
            if (size <= 0) continue;
            list.Add(new Entry
            {
                Name = "FILE_" + id.ToString("D4"),
                Offset = at,
                Size = size,
                ExtractSize = ext > 0 ? ext : size
            });
            at += size;
            if (align > 0 && size % align != 0) at += align - (size % align);
        }
        return list;
    }

    /// <summary>读一个 CRI 包块：4 字节 ID + 4 字节 + u64 表长 + UTF 表。</summary>
    private static UtfTable ReadPacket(BinaryReader br, string id, string path)
    {
        long start = br.BaseStream.Position;
        if (start + 16 > br.BaseStream.Length)
            throw new InvalidDataException("CPK 结构不对：这里应该是 " + id.Trim() + " 块，但文件已经到结尾了");
        string magic = Encoding.ASCII.GetString(br.ReadBytes(4));
        if (magic != id)
            throw new InvalidDataException("CPK 结构不对：应该在这里遇到 " + id.Trim() + "，实际是 " + magic);

        br.ReadInt32();                                  // 保留字段
        long len = br.ReadInt64();
        if (len <= 0 || start + 16 + len > br.BaseStream.Length)
            throw new InvalidDataException("CPK 表长度不对，文件可能被截断");

        var blob = br.ReadBytes((int)len);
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

    /// <summary>从包里原样取一段字节。</summary>
    private byte[] ReadRange(Entry e, long count)
    {
        if (count < 0 || count > int.MaxValue)
            throw new InvalidDataException("这个条目太大（" + count + " 字节），单个读取装不下：" + e.Name);
        var buf = new byte[count];
        _fs.Seek(e.Offset, SeekOrigin.Begin);
        int read = 0;
        while (read < buf.Length)
        {
            int n = _fs.Read(buf, read, buf.Length - read);
            if (n <= 0) throw new EndOfStreamException("包被截断，读不到完整内容：" + e.Name);
            read += n;
        }
        return buf;
    }

    private byte[] Unpack(Entry e)
    {
        var raw = ReadRange(e, e.Size);
        if (!e.Compressed) return raw;
        var unpacked = Crilayla.Decompress(raw);
        if (e.ExtractSize > 0 && unpacked.Length != e.ExtractSize)
            throw new InvalidDataException("CRILAYLA 解出来的大小和表里写的不一样（表里 " + e.ExtractSize +
                                           "，实际 " + unpacked.Length + "）：" + e.Name);
        return unpacked;
    }

    public byte[] ReadEntry(string entryPath) => Unpack(Find(entryPath));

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
                string target = EntryPath.Combine(destDir, EntryPath.Unique(used, rel));
                string? parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                if (e.Compressed)
                {
                    var data = Unpack(e);
                    File.WriteAllBytes(target, data);
                }
                else
                {
                    _fs.Seek(e.Offset, SeekOrigin.Begin);
                    long left = e.Size;
                    using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16,
                                                   FileOptions.SequentialScan);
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


/// <summary>
/// CRI 的 UTF 二进制表（很多 CRI 文件共用，CPK 的目录也用它装）。
///
/// 表的写法：<c>"@UTF"</c> + u32 表长（指后面还剩多少字节）+ 表体；表体里的偏移都相对「表头之后 8 字节」：
/// u16 版本、u16 行区偏移、u32 字符串池偏移、u32 数据池偏移、u32 表名、u16 列数、u16 行宽、u32 行数，
/// 然后是从 0x18 起的列定义：标志字节 + u32 列名偏移（常量列再跟一个值），最后是定长行区、字符串池、数据池。
/// 标志字节低 4 位是类型（0/1 一字节、2/3 两字节、4/5 四字节、6/7 八字节、8 float、9 double、0xA 字符串、0xB 数据块），
/// 高 4 位是存储方式（1 恒为零、3 全表一个常量、5 每行都存，只有 5 占行宽）。
///
/// 这种表是**大端**的（行里的数值也是），这和 CPK 自身的字段是两回事——CPK 的文件头字段是小端。
/// 表还可能被 CRI 的异或流混淆（前 4 字节不是 @UTF 但掩一次就是），掩码是 m=0x655F、每字节乘 0x4115，不需要密钥。
/// </summary>
internal sealed class UtfTable
{
    public sealed class Col
    {
        public string Name = "";
        public int Flags;
        public int Size = -1;
        public int RowOffset = -1;
        public object? Constant;
        public int Storage => (Flags & 0xF0) >> 4;
        public bool PerRow => Storage == 5;
        public int Type => Flags & 0x0F;
    }

    public sealed class Row
    {
        public required UtfTable Table;
        public required int Base;

        public object? Get(string column) => Table.GetValue(this, column);

        public string GetString(string column) => Get(column) as string ?? "";

        public ulong GetU64(string column, ulong fallback)
        {
            return Get(column) switch
            {
                null => fallback,
                ulong u => u,
                long l => (ulong)l,
                uint i => i,
                int si => si < 0 ? fallback : (ulong)si,
                ushort us => us,
                byte b => b,
                _ => fallback
            };
        }

        public uint GetU32(string column, uint fallback) => (uint)GetU64(column, fallback);
    }

    /// <summary>表体是否被异或流混淆过。</summary>
    public bool Encrypted;
    /// <summary>这个表块在文件里一共占多少字节（含 16 字节块头），用来判断「哪些字节不是文件数据」。</summary>
    public long RawLength;
    public readonly List<Col> Columns = new();
    public readonly List<Row> Rows = new();
    public int Version;

    private byte[] _blob = Array.Empty<byte>();
    private int _stringsBase;
    private int _dataBase;
    private int _stringsEnd;

    private static int BE16(byte[] b, int at) => (b[at] << 8) | b[at + 1];
    private static uint BE32(byte[] b, int at) => ((uint)b[at] << 24) | ((uint)b[at + 1] << 16) |
                                                  ((uint)b[at + 2] << 8) | b[at + 3];
    private static ulong BE64(byte[] b, int at) => ((ulong)BE32(b, at) << 32) | BE32(b, at + 4);

    /// <summary>CRI 的异或流混淆（和 CriPakTools 的 DecryptUTF 同一个掩码，对称的，掩一次就是明文）。</summary>
    private static byte[] Mask(byte[] src)
    {
        var dst = new byte[src.Length];
        uint m = 0x0000655f, t = 0x00004115;
        for (int i = 0; i < src.Length; i++)
        {
            dst[i] = (byte)(src[i] ^ (byte)(m & 0xff));
            m *= t;
        }
        return dst;
    }

    private static bool IsMagic(byte[] b) =>
        b.Length >= 4 && b[0] == (byte)'@' && b[1] == (byte)'U' && b[2] == (byte)'T' && b[3] == (byte)'F';

    public static UtfTable Parse(byte[] blob)
    {
        if (blob.Length < 0x20) throw new InvalidDataException("UTF 表太短（不到 32 字节）");

        var t = new UtfTable();
        bool encrypted = !IsMagic(blob);
        var b = encrypted ? Mask(blob) : blob;
        if (!IsMagic(b)) throw new InvalidDataException("UTF 表头不对（也不是 CRI 的混淆格式）");

        t.Encrypted = encrypted;
        t._blob = b;

        ulong size = BE32(b, 4);
        if (8 + size > (ulong)b.Length)
            throw new InvalidDataException("UTF 表声明的大小超过了实际长度，表可能被截断");

        const int adj = 8;                       // 表内偏移都以「表头之后 8 字节」为基准
        // 第 8 字节起两种读法：一是 u16 版本 + u16 行区偏移，二是一个 u32 行区偏移（第三方实现在真实游戏包上用的是这个）。
        // 这里先按 u32 读，读出来不合理再退回 u16。
        t.Version = BE16(b, 8);
        int rowsAt = adj + (int)BE32(b, 8);
        if (rowsAt < 0x20 || rowsAt > b.Length) rowsAt = adj + BE16(b, 10);
        t._stringsBase = adj + (int)BE32(b, 12);
        t._dataBase = adj + (int)BE32(b, 16);
        int nameAt = (int)BE32(b, 20);
        int ncols = BE16(b, 24);
        int width = BE16(b, 26);
        int nrows = (int)BE32(b, 28);
        t._stringsEnd = t._dataBase > t._stringsBase && t._dataBase <= b.Length ? t._dataBase : b.Length;

        if (ncols <= 0 || ncols > 256 || nrows < 0 || nrows > 4_000_000 || width < 0)
            throw new InvalidDataException("UTF 表的列数/行数不合常理（列 " + ncols + "，行 " + nrows + "），表可能坏了");
        if (rowsAt < 0x20 || rowsAt > b.Length)
            throw new InvalidDataException("UTF 表的行区位置不对");

        // 列定义从 0x18 之后开始：标志 + 列名偏移（常量列再跟一个值）
        int at = 0x18 + adj;
        for (int i = 0; i < ncols; i++)
        {
            if (at + 5 > b.Length) throw new InvalidDataException("UTF 表的列定义越界");
            var c = new Col { Flags = b[at] };
            uint nameOff = BE32(b, at + 1);
            at += 5;
            c.Name = t.CStr(t._stringsBase + (int)nameOff, t._stringsEnd);
            if (c.Storage == 3)
            {
                c.Size = TypeSize(c.Type);
                c.Constant = ReadRaw(b, at, c.Type);
                if (c.Type == 0x0A && c.Constant is ulong so)
                    c.Constant = t.CStr(t._stringsBase + (int)so, t._stringsEnd);
                if (c.Constant == null && c.Type != 0 && c.Type != 0xB) c.Constant = 0UL;
                at += c.Size;
            }
            t.Columns.Add(c);
        }

        int off = 0;
        foreach (var c in t.Columns)
        {
            if (c.PerRow)
            {
                c.RowOffset = off;
                c.Size = TypeSize(c.Type);
                off += c.Size;
            }
        }
        if (width == 0) width = off;
        if (width > 0 && (long)rowsAt + (long)nrows * width > b.Length)
            throw new InvalidDataException("UTF 表的行区超出了表尾（行 " + nrows + "，行宽 " + width + "），表可能坏了");

        for (int r = 0; r < nrows; r++)
            t.Rows.Add(new Row { Table = t, Base = rowsAt + r * width });

        return t;
    }

    private static int TypeSize(int type) => type switch
    {
        0 or 1 => 1,
        2 or 3 => 2,
        4 or 5 => 4,
        6 or 7 or 9 => 8,
        8 => 4,
        0x0A => 4,     // 字符串：字符串池里的偏移
        0x0B => 4,     // 数据块：数据池里的偏移（池里先是 u32 长度，再是内容）
        _ => 4
    };

    private string CStr(int at, int end)
    {
        if (at < 0 || at >= _blob.Length) return "";
        int stop = Math.Min(end, _blob.Length);
        int i = at;
        while (i < stop && _blob[i] != 0) i++;
        return Encoding.UTF8.GetString(_blob, at, i - at);
    }

    /// <summary>按类型在大端表里读一个值（0xB 数据块返回它在数据池里的偏移）。</summary>
    private static object? ReadRaw(byte[] b, int at, int type)
    {
        int need = TypeSize(type);
        if (at < 0 || at + need > b.Length) return null;
        return type switch
        {
            0 => b[at],
            1 => (ulong)(sbyte)b[at],
            2 => (ulong)BE16(b, at),
            3 => (ulong)(short)BE16(b, at),
            4 => (ulong)BE32(b, at),
            5 => (ulong)(int)BE32(b, at),
            6 => BE64(b, at),
            7 => (ulong)(long)BE64(b, at),
            8 => BitConverter.Int32BitsToSingle((int)BE32(b, at)),
            9 => BitConverter.Int64BitsToDouble((long)BE64(b, at)),
            0x0A => (ulong)BE32(b, at),
            0x0B => (ulong)BE32(b, at),
            _ => null
        };
    }

    internal object? GetValue(Row row, string column)
    {
        var c = Columns.FirstOrDefault(x => x.Name == column);
        if (c == null) return null;
        if (!c.PerRow) return c.Storage == 5 ? null : (c.Storage == 3 ? c.Constant : 0UL);

        int at = row.Base + c.RowOffset;
        var v = ReadRaw(_blob, at, c.Type);
        if (v == null) return null;
        return c.Type == 0x0A ? CStr(_stringsBase + (int)(ulong)v, _stringsEnd) : v;
    }

    /// <summary>取 0xB 那种「数据块」列：数据池里先是 u32 长度，再是内容（往往又嵌着一张 @UTF 表）。</summary>
    public byte[]? GetData(Row row, string column)
    {
        var c = Columns.FirstOrDefault(x => x.Name == column);
        if (c == null || c.Type != 0x0B || !c.PerRow) return null;

        int at = row.Base + c.RowOffset;
        var v = ReadRaw(_blob, at, c.Type);
        if (v == null) return null;
        int p = _dataBase + (int)(ulong)v;
        if (p < 0 || p + 4 > _blob.Length) return null;
        int len = (int)BE32(_blob, p);
        if (len <= 0 || p + 4 + len > _blob.Length) return null;

        var data = new byte[len];
        Buffer.BlockCopy(_blob, p + 4, data, 0, len);
        return data;
    }
}
