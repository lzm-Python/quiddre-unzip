using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Quiddre.Core.Formats.Streams;

/// <summary>
/// .lzo / .lzop（lzop）读取入口。7-Zip 不认这个格式，所以容器和解压都自己来：
/// 头部按 lzop 1.04 的规范读（大端），数据块用 <see cref="Lzo1x"/> 解。
/// 一个文件里可以有多个成员（lzop 的多文件归档就是把多个成员首尾接起来）。
/// 打开时按块解到临时文件，之后按条目读；解压比 7z 那条路快，也不占双份内存。
/// </summary>
public sealed class LzopSource : IArchiveSource
{
    private static readonly byte[] Magic = { 0x89, 0x4C, 0x5A, 0x4F, 0x00, 0x0D, 0x0A, 0x1A, 0x0A };

    private const uint F_ADLER32_D = 0x00000001;
    private const uint F_ADLER32_C = 0x00000002;
    private const uint F_H_EXTRA_FIELD = 0x00000040;
    private const uint F_CRC32_D = 0x00000100;
    private const uint F_CRC32_C = 0x00000200;
    private const uint F_H_FILTER = 0x00000800;
    private const uint F_H_CRC32 = 0x00001000;

    private sealed class Member
    {
        public string Name = "";
        public string Temp = "";
        public long Size;
        public DateTime? Modified;
    }

    private readonly List<Member> _members = new();

    public string FormatName { get; private set; } = "LZOP 压缩";
    public List<ArchiveItem> Items { get; } = new();

    private LzopSource(long total)
    {
        _total = total;
    }

    private readonly long _total;

    public static LzopSource Open(string path, IProgress<ProgressInfo>? progress = null)
    {
        long total = new FileInfo(path).Length;
        var self = new LzopSource(total);
        try
        {
            self.ReadAll(path, progress);
        }
        catch
        {
            self.Dispose();
            throw;
        }
        return self;
    }

    private void ReadAll(string path, IProgress<ProgressInfo>? progress)
    {
        int method = 0;
        var reader = new BlockReader(path, progress);
        try
        {
            while (true)
            {
                var m = reader.ReadMember(ref method);
                if (m == null) break;
                _members.Add(m);
            }
        }
        finally
        {
            reader.Dispose();
        }

        if (_members.Count == 0) throw new InvalidDataException("这个文件里没有 lzop 成员");

        string stem = Path.GetFileNameWithoutExtension(path);
        if (stem.Length == 0) stem = "解压结果";
        for (int i = 0; i < _members.Count; i++)
        {
            var m = _members[i];
            if (string.IsNullOrWhiteSpace(m.Name)) m.Name = _members.Count == 1 ? stem : stem + "." + (i + 1);
            Items.Add(new ArchiveItem
            {
                Path = m.Name.Replace('\\', '/'),
                Size = m.Size,
                IsDirectory = false,
                Modified = m.Modified
            });
        }

        string how = method switch
        {
            1 => "LZO1X-1",
            2 => "LZO1X-1(15)",
            3 => "LZO1X-999",
            _ => "LZO1X"
        };
        FormatName = "LZOP 压缩（" + how + "）";
    }

    public byte[] ReadEntry(string entryPath)
    {
        string key = entryPath.Replace('\\', '/');
        var m = _members.FirstOrDefault(x => x.Name.Replace('\\', '/') == key)
                ?? throw new FileNotFoundException("包里没有这个文件：" + entryPath);
        if (m.Size > int.MaxValue) throw new InvalidOperationException("这个文件太大，用解压功能取，别一次读进内存");
        return File.ReadAllBytes(m.Temp);
    }

    public ExtractReport Extract(string destDir, ISet<string>? selected,
                                 IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
        var report = new ExtractReport();
        var gate = new ProgressGate(progress);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        long total = _members.Sum(m => Math.Max(0, m.Size));
        long done = 0;
        var buf = new byte[1 << 16];

        foreach (var m in _members)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (selected != null && !selected.Contains(m.Name)) continue;

                string target = EntryPath.Combine(destDir, EntryPath.Unique(used, EntryPath.Sanitize(m.Name)));
                string? parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                using (var src = File.OpenRead(m.Temp))
                using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        dst.Write(buf, 0, n);
                    }
                }
                report.Ok++;
            }
            catch (OperationCanceledException) { report.Cancelled = true; throw; }
            catch (Exception ex) { report.Fail(m.Name, ex.Message); }

            done += Math.Max(0, m.Size);
            gate.Report(new ProgressInfo
            {
                Current = m.Name,
                Phase = "解压",
                Percent = total > 0 ? (int)Math.Min(100, done * 100 / total) : 100,
                DoneBytes = done,
                TotalBytes = total
            });
        }

        gate.Report(new ProgressInfo { Phase = "解压", Percent = 100, DoneBytes = total, TotalBytes = total }, true);
        return report;
    }

    public void Dispose()
    {
        foreach (var m in _members)
        {
            try { if (File.Exists(m.Temp)) File.Delete(m.Temp); } catch { }
        }
    }

    /// <summary>顺序读 lzop 文件：成员头 + 数据块。</summary>
    private sealed class BlockReader : IDisposable
    {
        private readonly FileStream _fs;
        private readonly IProgress<ProgressInfo>? _progress;
        private readonly byte[] _num = new byte[8];
        private byte[] _src = new byte[1 << 16];
        private byte[] _dst = new byte[1 << 16];

        public BlockReader(string path, IProgress<ProgressInfo>? progress)
        {
            _fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
            _progress = progress;
        }

        public void Dispose() => _fs.Dispose();

        private bool ReadExact(byte[] buf, int count)
        {
            int got = 0;
            while (got < count)
            {
                int n = _fs.Read(buf, got, count - got);
                if (n <= 0) return false;
                got += n;
            }
            return true;
        }

        private uint ReadU32()
        {
            if (!ReadExact(_num, 4)) throw new EndOfStreamException("文件在头部/块头处就断了");
            return (uint)(_num[0] << 24 | _num[1] << 16 | _num[2] << 8 | _num[3]);
        }

        private ushort ReadU16()
        {
            if (!ReadExact(_num, 2)) throw new EndOfStreamException("文件在头部就断了");
            return (ushort)(_num[0] << 8 | _num[1]);
        }

        private int ReadByteOrThrow()
        {
            if (!ReadExact(_num, 1)) throw new EndOfStreamException("文件在头部就断了");
            return _num[0];
        }

        /// <summary>读一个成员（头部 + 全部数据块）。到文件尾返回 null。</summary>
        public Member? ReadMember(ref int methodOut)
        {
            var magic = new byte[Magic.Length];
            int got = _fs.Read(magic, 0, magic.Length);
            if (got == 0) return null;
            if (got != magic.Length)
            {
                // 尾部可能有对齐补的 0
                if (magic.Take(got).All(b => b == 0)) return null;
                throw new InvalidDataException("文件尾部残缺，不像是 lzop");
            }
            for (int i = 0; i < magic.Length; i++)
                if (magic[i] != Magic[i])
                {
                    if (_membersSeen == 0) throw new InvalidDataException("这不是 lzop 文件（魔数不对）");
                    return null;   // 多成员之后遇到别的东西，就当结束了
                }
            _membersSeen++;

            var headerBytes = new List<byte>(64);
            uint adler = 1, crc = 0;

            ushort version = ReadU16();
            headerBytes.Add((byte)(version >> 8)); headerBytes.Add((byte)version);
            if (version < 0x0900) throw new InvalidDataException("lzop 版本太低，不支持");
            ushort libVersion = ReadU16();
            headerBytes.Add((byte)(libVersion >> 8)); headerBytes.Add((byte)libVersion);
            ushort needed = 0;
            if (version >= 0x0940)
            {
                needed = ReadU16();
                headerBytes.Add((byte)(needed >> 8)); headerBytes.Add((byte)needed);
                if (needed > 0x1040) throw new InvalidDataException("这个 lzop 用了更新版本的特性，暂不支持");
            }
            int method = ReadByteOrThrow(); headerBytes.Add((byte)method);
            if (version >= 0x0940) headerBytes.Add((byte)ReadByteOrThrow());
            if (method <= 0) throw new InvalidDataException("lzop 里的压缩方法号不对");
            methodOut = method;

            uint flags = ReadU32();
            headerBytes.AddRange(new[] { (byte)(flags >> 24), (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags });
            if ((flags & F_H_FILTER) != 0)
            {
                uint filter = ReadU32();
                headerBytes.AddRange(new[] { (byte)(filter >> 24), (byte)(filter >> 16), (byte)(filter >> 8), (byte)filter });
                throw new InvalidDataException("这个 lzop 带过滤器，暂不支持");
            }
            uint mode = ReadU32();
            headerBytes.AddRange(new[] { (byte)(mode >> 24), (byte)(mode >> 16), (byte)(mode >> 8), (byte)mode });
            uint mtimeLow = ReadU32();
            headerBytes.AddRange(new[] { (byte)(mtimeLow >> 24), (byte)(mtimeLow >> 16), (byte)(mtimeLow >> 8), (byte)mtimeLow });
            if (version >= 0x0940)
            {
                uint mtimeHigh = ReadU32();
                headerBytes.AddRange(new[] { (byte)(mtimeHigh >> 24), (byte)(mtimeHigh >> 16), (byte)(mtimeHigh >> 8), (byte)mtimeHigh });
            }

            int nameLen = ReadByteOrThrow();
            headerBytes.Add((byte)nameLen);
            string name = "";
            if (nameLen > 0)
            {
                var nb = new byte[nameLen];
                if (!ReadExact(nb, nameLen)) throw new EndOfStreamException("文件名读不全");
                headerBytes.AddRange(nb);
                name = System.Text.Encoding.UTF8.GetString(nb);
            }

            bool useCrc = (flags & F_H_CRC32) != 0;
            uint want = ReadU32();
            if (useCrc) crc = Crc32.Update(0, headerBytes.ToArray());
            else adler = Adler32(headerBytes.ToArray());
            uint got2 = useCrc ? crc : adler;
            if (want != got2) throw new InvalidDataException("lzop 头部校验不过，文件可能坏了");

            if ((flags & F_H_EXTRA_FIELD) != 0)
            {
                uint extraLen = ReadU32();
                var skip = new byte[extraLen];
                if (!ReadExact(skip, (int)extraLen)) throw new EndOfStreamException("extra 字段读不全");
                ReadU32();   // extra 校验和，跳过
            }

            string temp = Path.Combine(Path.GetTempPath(), "quiddre-lzo-" + Guid.NewGuid().ToString("n") + ".tmp");
            long size = 0;
            try
            {
                using (var dst = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    while (true)
                    {
                        uint dstLen = ReadU32();
                        if (dstLen == 0) break;
                        if (dstLen == 0xFFFFFFFF) throw new InvalidDataException("这是分片的 lzop，暂不支持");
                        if (dstLen > 64L * 1024 * 1024) throw new InvalidDataException("块长度异常，文件可能坏了");
                        uint srcLen = ReadU32();
                        if (srcLen == 0 || srcLen > dstLen) throw new InvalidDataException("块长度异常，文件可能坏了");

                        uint dAdler = 0, dCrc = 0;
                        if ((flags & F_ADLER32_D) != 0) dAdler = ReadU32();
                        if ((flags & F_CRC32_D) != 0) dCrc = ReadU32();
                        uint cAdler = 0, cCrc = 0;
                        bool hasC = srcLen < dstLen;
                        if ((flags & F_ADLER32_C) != 0 && hasC) cAdler = ReadU32();
                        if ((flags & F_CRC32_C) != 0 && hasC) cCrc = ReadU32();

                        if (_src.Length < srcLen) _src = new byte[srcLen];
                        if (_dst.Length < dstLen) _dst = new byte[dstLen];
                        if (!ReadExact(_src, (int)srcLen)) throw new EndOfStreamException("数据块读不全");

                        int produced;
                        if (!hasC)
                        {
                            Buffer.BlockCopy(_src, 0, _dst, 0, (int)srcLen);
                            produced = (int)srcLen;
                        }
                        else
                        {
                            if ((flags & F_ADLER32_C) != 0 && Adler32(_src, (int)srcLen) != cAdler)
                                throw new InvalidDataException("压缩块校验不过（C 校验），文件可能坏了");
                            if ((flags & F_CRC32_C) != 0 && Crc32.Update(0, _src, (int)srcLen) != cCrc)
                                throw new InvalidDataException("压缩块校验不过（C 校验），文件可能坏了");
                            if (!Lzo1x.Decompress(_src, (int)srcLen, _dst, (int)dstLen, out produced))
                                throw new InvalidDataException("LZO1X 数据解不开，文件可能坏了");
                        }

                        if ((flags & F_ADLER32_D) != 0 && Adler32(_dst, produced) != dAdler)
                            throw new InvalidDataException("数据块校验不过（D 校验），文件可能坏了");
                        if ((flags & F_CRC32_D) != 0 && Crc32.Update(0, _dst, produced) != dCrc)
                            throw new InvalidDataException("数据块校验不过（D 校验），文件可能坏了");

                        dst.Write(_dst, 0, produced);
                        size += produced;

                        if (_progress != null && _fs.Length > 0)
                            _progress.Report(new ProgressInfo
                            {
                                Current = Path.GetFileName(_fs.Name),
                                Phase = "解压",
                                Percent = (int)Math.Min(99, _fs.Position * 100 / _fs.Length),
                                DoneBytes = _fs.Position,
                                TotalBytes = _fs.Length
                            });
                    }
                }
            }
            catch
            {
                try { File.Delete(temp); } catch { }
                throw;
            }

            DateTime? modified = null;
            if (mtimeLow is > 0 and < 0x7FFFFFFF)
            {
                try { modified = DateTimeOffset.FromUnixTimeSeconds(mtimeLow).LocalDateTime; } catch { }
            }

            return new Member
            {
                Name = CleanName(name),
                Temp = temp,
                Size = size,
                Modified = modified
            };
        }

        private int _membersSeen;

        /// <summary>文件名去掉目录和奇怪字符，只留最后一段。</summary>
        private static string CleanName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            name = name.Replace('\\', '/');
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name[(slash + 1)..];
            var bad = Path.GetInvalidFileNameChars();
            var sb = new System.Text.StringBuilder();
            foreach (char c in name) sb.Append(Array.IndexOf(bad, c) >= 0 ? '_' : c);
            string s = sb.ToString().Trim();
            if (s == "." || s == "..") s = "";
            return s;
        }
    }

    // ---- 校验用的小工具 ----

    internal static uint Adler32(byte[] data) => Adler32(data, data.Length);

    internal static uint Adler32(byte[] data, int len)
    {
        uint a = 1, b = 0;
        int i = 0;
        while (i < len)
        {
            int n = Math.Min(5552, len - i);
            for (int k = 0; k < n; k++)
            {
                a += data[i + k];
                b += a;
            }
            a %= 65521; b %= 65521;
            i += n;
        }
        return (b << 16) | a;
    }
}

/// <summary>CRC-32（IEEE），lzop 的 F_CRC32_* 用这个。</summary>
internal static class Crc32
{
    private static readonly uint[] Table = Build();

    private static uint[] Build()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    public static uint Update(uint crc, byte[] data) => Update(crc, data, data.Length);

    public static uint Update(uint crc, byte[] data, int len)
    {
        uint c = crc ^ 0xFFFFFFFFu;
        for (int i = 0; i < len; i++) c = Table[(c ^ data[i]) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
