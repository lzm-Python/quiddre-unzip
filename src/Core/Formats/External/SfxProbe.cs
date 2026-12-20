using System.IO;

namespace Quiddre.Core.Formats.External;

/// <summary>
/// 自解压包（SFX）探测：PE 头之外，靠“尾巴里有没有压缩流签名”判断。
/// 只认 7z / RAR / ZIP 三种，别的安装器（Inno、NSIS）不当压缩包。
/// </summary>
public static class SfxProbe
{
    private static readonly (byte[] Sig, string Name)[] Sigs =
    {
        (new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }, "7Z 自解压包"),
        (new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07 }, "RAR 自解压包"),
        (new byte[] { 0x50, 0x4B, 0x03, 0x04 },             "ZIP 自解压包"),
    };

    private const int Chunk = 1 << 20;

    /// <summary>命中返回格式名，未命中返回 null。</summary>
    public static string? Probe(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[Chunk + 6];
            int carry = 0;
            int n;
            while ((n = fs.Read(buf, carry, Chunk)) > 0)
            {
                int total = carry + n;
                foreach (var (sig, name) in Sigs)
                {
                    int end = total - sig.Length;
                    for (int i = 0; i <= end; i++)
                    {
                        int k = 0;
                        while (k < sig.Length && buf[i + k] == sig[k]) k++;
                        if (k == sig.Length) return name;
                    }
                }
                // 留 5 字节尾巴，防止签名跨块被切断
                carry = Math.Min(5, total);
                Array.Copy(buf, total - carry, buf, 0, carry);
            }
        }
        catch { }
        return null;
    }
}
