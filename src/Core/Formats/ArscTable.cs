using System.Text;

namespace Quiddre.Core.Formats;

/// <summary>resources.arsc 解析器，用来把 @0x7f... 资源引用翻译成明文。</summary>
public sealed class ArscTable
{
    private readonly Dictionary<uint, string> _strings = new();

    public static ArscTable Parse(byte[] data)
    {
        var table = new ArscTable();
        table.ParseInternal(data);
        return table;
    }

    public string? Resolve(string reference)
    {
        string s = reference.StartsWith("@") ? reference[1..] : reference;
        if (!s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return reference;
        if (!uint.TryParse(s[2..], System.Globalization.NumberStyles.HexNumber, null, out uint id)) return reference;
        return _strings.TryGetValue(id, out var v) ? v : null;
    }

    private static ushort U16(byte[] d, int p) => (ushort)(d[p] | (d[p + 1] << 8));
    private static uint U32(byte[] d, int p) => (uint)(d[p] | (d[p + 1] << 8) | (d[p + 2] << 16) | (d[p + 3] << 24));

    private void ParseInternal(byte[] d)
    {
        if (d.Length < 12 || U16(d, 0) != 0x0002) return;

        string[] global = Array.Empty<string>();
        int pos = U16(d, 2); // headerSize

        while (pos + 8 <= d.Length)
        {
            ushort type = U16(d, pos);
            uint size = U32(d, pos + 4);
            if (size < 8) break;

            if (type == 0x0001)
                global = ReadPool(d, pos);
            else if (type == 0x0200)
                ReadPackage(d, pos, global);

            pos += (int)size;
        }
    }

    private void ReadPackage(byte[] d, int p, string[] global)
    {
        int headerSize = U16(d, p + 2);
        uint pkgSize = U32(d, p + 4);
        uint pkgId = U32(d, p + 8);
        int typeStrings = (int)U32(d, p + 268);
        int end = p + (int)pkgSize;

        string[] typePool = Array.Empty<string>();
        if (typeStrings > 0 && p + typeStrings + 8 <= d.Length)
            typePool = ReadPool(d, p + typeStrings);

        int q = p + headerSize;
        while (q + 8 <= end && q + 8 <= d.Length)
        {
            ushort type = U16(d, q);
            uint size = U32(d, q + 4);
            if (size < 8) break;

            if (type == 0x0201)
                ReadTypeChunk(d, q, pkgId, typePool, global);

            q += (int)size;
        }
    }

    private void ReadTypeChunk(byte[] d, int q, uint pkgId, string[] typePool, string[] global)
    {
        int headerSize = U16(d, q + 2);
        byte typeId = d[q + 8];
        uint entryCount = U32(d, q + 12);
        uint entriesStart = U32(d, q + 16);

        if (entryCount > 200000) return;

        for (uint i = 0; i < entryCount; i++)
        {
            int offPos = q + headerSize + (int)(i * 4);
            if (offPos + 4 > d.Length) break;
            uint off = U32(d, offPos);
            if (off == 0xFFFFFFFF) continue;

            int e = q + (int)entriesStart + (int)off;
            if (e + 8 > d.Length) continue;

            int entrySize = U16(d, e);
            ushort flags = U16(d, e + 2);
            if ((flags & 1) != 0) continue; // 复杂条目（bag），不是字符串

            int v = e + entrySize;
            if (v + 8 > d.Length) continue;

            int dataType = d[v + 3];
            uint data = U32(d, v + 4);
            if (dataType != 0x03) continue;

            uint id = (pkgId << 24) | ((uint)typeId << 16) | i;
            if (data < global.Length && global[data].Length > 0)
                _strings[id] = global[data];
        }
    }

    private static string[] ReadPool(byte[] d, int pos)
    {
        int headerSize = U16(d, pos + 2);
        int count = (int)U32(d, pos + 8);
        uint flags = U32(d, pos + 16);
        int stringsStart = (int)U32(d, pos + 20);
        bool utf8 = (flags & 0x100) != 0;

        if (count <= 0 || count > 200000) return Array.Empty<string>();
        var list = new string[count];

        for (int i = 0; i < count; i++)
        {
            int o = pos + headerSize + i * 4;
            if (o + 4 > d.Length) break;
            int off = (int)U32(d, o);
            int p = pos + stringsStart + off;
            if (p < 0 || p + 2 >= d.Length) continue;

            if (utf8)
            {
                ReadVar8(d, ref p);
                int len = ReadVar8(d, ref p);
                if (len <= 0 || p + len > d.Length) { list[i] = ""; continue; }
                list[i] = Encoding.UTF8.GetString(d, p, len);
            }
            else
            {
                int chars = U16(d, p);
                p += 2;
                if (chars <= 0 || p + chars * 2 > d.Length) { list[i] = ""; continue; }
                list[i] = Encoding.Unicode.GetString(d, p, chars * 2);
            }
        }
        return list;
    }

    private static int ReadVar8(byte[] d, ref int p)
    {
        if (p >= d.Length) return 0;
        byte b = d[p];
        if ((b & 0x80) != 0 && p + 1 < d.Length)
        {
            int v = ((b & 0x7F) << 8) | d[p + 1];
            p += 2;
            return v;
        }
        p += 1;
        return b;
    }
}
