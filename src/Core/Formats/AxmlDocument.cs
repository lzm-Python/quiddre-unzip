using System.Text;

namespace Quiddre.Core.Formats;

/// <summary>Android 二进制 XML（AXML）解析器，用于读取 AndroidManifest.xml。</p>
public sealed class AxmlDocument
{
    public sealed class Element
    {
        public string Name = "";
        public Dictionary<string, string> Attributes = new();
        public List<Element> Children = new();
        public Element? Parent;
    }

    public Element Root = new() { Name = "#document" };

    private string[] _strings = Array.Empty<string>();
    private readonly byte[] _data;

    public AxmlDocument(byte[] data) { _data = data; }

    public static AxmlDocument Parse(byte[] data)
    {
        var doc = new AxmlDocument(data);
        doc.ParseInternal();
        return doc;
    }

    private void ParseInternal()
    {
        int pos = 0;
        var stack = new Stack<Element>();
        stack.Push(Root);

        while (pos + 8 <= _data.Length)
        {
            ushort type = U16(pos);
            ushort headerSize = U16(pos + 2);
            uint size = U32(pos + 4);

            if (type == 0x0003)
            {
                // 整个 XML 的根块，size 覆盖全文，只跳头部
                pos += headerSize;
                continue;
            }

            if (type == 0x0001)
            {
                _strings = ReadStringPool(pos, headerSize);
            }
            else if (type == 0x0102)
            {
                var el = ReadElement(pos, headerSize);
                stack.Peek().Children.Add(el);
                el.Parent = stack.Peek();
                stack.Push(el);
            }
            else if (type == 0x0103)
            {
                if (stack.Count > 1) stack.Pop();
            }

            if (size < 8) break;
            pos += (int)size;
        }
    }

    private Element ReadElement(int pos, int headerSize)
    {
        int nameIdx = (int)U32(pos + 20);
        var el = new Element { Name = Str(nameIdx) };

        int attrStart = pos + headerSize + U16(pos + 24);
        int attrSize = U16(pos + 26);
        int attrCount = U16(pos + 28);

        for (int i = 0; i < attrCount; i++)
        {
            int a = attrStart + i * attrSize;
            if (a + 20 > _data.Length) break;

            int attrName = (int)U32(a + 4);
            int rawValue = (int)U32(a + 8);
            int dataType = _data[a + 15];
            uint data = U32(a + 16);

            string value;
            if (dataType == 0x03)
                value = rawValue >= 0 && rawValue != -1 ? Str(rawValue) : Str((int)data);
            else if (rawValue >= 0 && rawValue != -1 && rawValue != 0xFFFFFFFF)
                value = Str(rawValue);
            else
                value = FormatTyped(dataType, data);

            el.Attributes[Str(attrName)] = value;
        }
        return el;
    }

    public static string FormatTyped(int dataType, uint data)
    {
        return dataType switch
        {
            0x10 => ((int)data).ToString(),
            0x11 => "0x" + data.ToString("X"),
            0x12 => data != 0 ? "true" : "false",
            0x01 => $"@0x{data:X8}",
            0x05 => $"{(int)data / 160.0:0.#}dp",
            _ => "0x" + data.ToString("X")
        };
    }

    private string Str(int idx) =>
        idx >= 0 && idx < _strings.Length ? _strings[idx] : "";

    private string[] ReadStringPool(int pos, int headerSize)
    {
        int count = (int)U32(pos + 8);
        uint flags = U32(pos + 16);
        int stringsStart = (int)U32(pos + 20);
        bool utf8 = (flags & 0x100) != 0;
        var list = new string[count];

        for (int i = 0; i < count; i++)
        {
            int off = (int)U32(pos + headerSize + i * 4);
            if (pos + stringsStart + off + 1 >= _data.Length) { list[i] = ""; continue; }
            int p = pos + stringsStart + off;

            if (utf8)
            {
                ReadVar8(ref p);              // 跳过 utf16 长度
                int byteLen = ReadVar8(ref p);
                if (byteLen <= 0 || p + byteLen > _data.Length) { list[i] = ""; continue; }
                list[i] = Encoding.UTF8.GetString(_data, p, byteLen);
            }
            else
            {
                int chars = U16(p); p += 2;
                if (chars <= 0 || p + chars * 2 > _data.Length) { list[i] = ""; continue; }
                list[i] = Encoding.Unicode.GetString(_data, p, chars * 2);
            }
        }
        return list;
    }

    private int ReadVar8(ref int p)
    {
        byte b = _data[p];
        if ((b & 0x80) != 0) { int v = ((b & 0x7F) << 8) | _data[p + 1]; p += 2; return v; }
        p += 1;
        return b;
    }

    private ushort U16(int p) => (ushort)(_data[p] | (_data[p + 1] << 8));
    private uint U32(int p) => (uint)(_data[p] | (_data[p + 1] << 8) | (_data[p + 2] << 16) | (_data[p + 3] << 24));

    public IEnumerable<Element> AllElements()
    {
        var stack = new Stack<Element>();
        stack.Push(Root);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            if (!ReferenceEquals(e, Root)) yield return e;
            foreach (var c in e.Children) stack.Push(c);
        }
    }
}
