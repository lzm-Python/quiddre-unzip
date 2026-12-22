using System;
using System.IO;

namespace Quiddre.Core.Formats.Cpk;

/// <summary>
/// CriWare 的 CRILAYLA 压缩（很多 CPK 里的音频、贴图、脚本都是它压的）。
///
/// 一个 CRILAYLA 文件是这么摆的：
/// <c>"CRILAYLA"</c> 8 字节 + u32 解压后长度（不含下面那 0x100）+ u32 压缩体长度 +
/// 压缩体（csize 字节）+ 原文件前 0x100 字节（原样，不压缩）。
///
/// 压缩体是**从尾部往前**读的：最后 0x100 字节之后的最后一个字节开始，每个字节从最高位往最低位取。
/// 每段数据先读 1 位：0 是原样字节（再读 8 位），1 是回溯复制（13 位距离 + 变长长度）。
/// 回溯距离是「读到的 13 位 + 3」，所以最短 3、最长 8194。
/// 长度是 3 + 变长整数，位宽依次 2/3/5/8，每级取到全 1 就继续下一级，最后一级是 8 位、取到 255 还继续。
/// 写入也是从尾部往前：解码出来的第 1 个字节放在最后一位，所以整段输出正好落在「前 0x100 字节之后」。
///
/// 混凝土实现参照 ConnorKrammer/cpk-tools 的 LibCPK（这份代码被很多 CPK 工具用在真实游戏包上），
/// 逐位对齐；本机没有真实 Layla 包可对比，只做了自造样本的双向校验，别的地方已经如实写明。
/// </summary>
public static class Crilayla
{
    /// <summary>原样存放的头 0x100 字节。</summary>
    public const int RawPrefix = 0x100;

    /// <summary>回溯距离上限（13 位 + 3）。</summary>
    public const int MaxDistance = 0x2000 + 2;

    public static bool LooksLike(byte[] data) =>
        data.Length >= 0x10 + RawPrefix &&
        data[0] == (byte)'C' && data[1] == (byte)'R' && data[2] == (byte)'I' && data[3] == (byte)'L' &&
        data[4] == (byte)'A' && data[5] == (byte)'Y' && data[6] == (byte)'L' && data[7] == (byte)'A';

    /// <summary>解一个 CRILAYLA 文件，返回原文件内容。</summary>
    public static byte[] Decompress(byte[] input)
    {
        if (!LooksLike(input))
            throw new InvalidDataException("这块数据不是 CRILAYLA 压缩的（开头不是 CRILAYLA）");

        int unpacked = BitConverter.ToInt32(input, 8);    // 不含 0x100 那段
        int bodySize = BitConverter.ToInt32(input, 12);   // 压缩体长度
        if (unpacked < 0 || unpacked > 0x4000_0000)
            throw new InvalidDataException("CRILAYLA 声明的解压长度不合常理（" + unpacked + " 字节），数据可能坏了");

        int bodyStart = 0x10;
        int rawStart = bodyStart + bodySize;
        if (bodySize <= 0 || rawStart + RawPrefix > input.Length)
        {
            // 头里的长度对不上就按「0x100 在最后」来，宁可试一下也别直接放弃
            rawStart = input.Length - RawPrefix;
            bodySize = rawStart - bodyStart;
            if (bodySize <= 0)
                throw new InvalidDataException("CRILAYLA 数据太短，连压缩体都没有");
        }

        int total = RawPrefix + unpacked;
        var output = new byte[total];
        Buffer.BlockCopy(input, rawStart, output, 0, RawPrefix);

        int at = rawStart - 1;          // 从压缩体最后一个字节往前读
        int pool = 0, bitsLeft = 0;
        int dest = total;               // 从尾部往前写
        long produced = 0;

        while (dest > RawPrefix)
        {
            if (NextBits(input, ref at, ref pool, ref bitsLeft, 1) != 0)
            {
                int distance = (int)NextBits(input, ref at, ref pool, ref bitsLeft, 13) + 3;
                long length = 3;

                int level;
                int[] widths = { 2, 3, 5, 8 };
                for (level = 0; level < widths.Length; level++)
                {
                    long part = NextBits(input, ref at, ref pool, ref bitsLeft, widths[level]);
                    length += part;
                    if (part != (long)((1 << widths[level]) - 1)) break;
                }
                if (level == widths.Length)
                {
                    long part;
                    do
                    {
                        part = NextBits(input, ref at, ref pool, ref bitsLeft, 8);
                        length += part;
                    } while (part == 255);
                }

                if (length > dest - RawPrefix)
                    throw new InvalidDataException("CRILAYLA 里有一段复制超出了解压长度，数据坏了");

                int source = dest - 1 + distance;
                if (source >= total)
                    throw new InvalidDataException("CRILAYLA 的复制跑到了数据外面，包可能被截断");

                for (long i = 0; i < length; i++)
                {
                    output[dest - 1] = output[source];
                    dest--;
                    source--;
                }
                produced += length;
            }
            else
            {
                output[dest - 1] = (byte)NextBits(input, ref at, ref pool, ref bitsLeft, 8);
                dest--;
                produced++;
            }
        }

        if (produced != unpacked)
            throw new InvalidDataException("CRILAYLA 解出来的长度对不上（算出 " + produced + "，应该是 " + unpacked + "）");

        return output;
    }

    private static long NextBits(byte[] data, ref int at, ref int pool, ref int bitsLeft, int count)
    {
        long v = 0;
        int got = 0;
        while (got < count)
        {
            if (bitsLeft == 0)
            {
                if (at < 0) throw new InvalidDataException("CRILAYLA 的压缩数据不够了，包可能被截断");
                pool = data[at--];
                bitsLeft = 8;
            }
            int take = Math.Min(bitsLeft, count - got);
            v = (v << take) | (long)((pool >> (bitsLeft - take)) & ((1 << take) - 1));
            bitsLeft -= take;
            got += take;
        }
        return v;
    }

    /// <summary>
    /// 压成 CRILAYLA（只给自检和造样本用，界面里不走这条路：写出还是交给 7-Zip）。
    /// 做法就是把原文件倒过来做普通 LZ77：最短匹配 3、最大距离 8194，再把比特流按倒序铺字节。
    /// </summary>
    public static byte[] Compress(byte[] data)
    {
        if (data.Length <= RawPrefix)
            throw new ArgumentException("小于 256 字节的内容压不了 CRILAYLA");

        int n = data.Length;
        var rev = new byte[n];
        for (int i = 0; i < n; i++) rev[i] = data[n - 1 - i];

        var bits = new BitWriter();
        var head = new Dictionary<int, List<int>>();     // 3 字节前缀 -> 出现位置
        int pos = 0;
        int limit = n - RawPrefix;                       // 前 0x100 字节原样存，不参与编码

        while (pos < limit)
        {
            int bestLen = 0, bestDist = 0;
            int remaining = limit - pos;
            if (remaining >= 3 && pos >= 3)
            {
                int key = (rev[pos] << 16) | (rev[pos + 1] << 8) | rev[pos + 2];
                if (head.TryGetValue(key, out var hits))
                {
                    for (int h = hits.Count - 1; h >= 0 && h >= hits.Count - 32; h--)
                    {
                        int q = hits[h];
                        int dist = pos - q;
                        if (dist < 3 || dist > MaxDistance) continue;
                        int len = 0;
                        while (pos + len < limit && rev[q + len] == rev[pos + len] && len < 1 << 20) len++;
                        if (len > bestLen) { bestLen = len; bestDist = dist; }
                        if (bestLen >= 1 << 16) break;
                    }
                }
                if (bestLen < 3) { bestLen = 0; bestDist = 0; }
            }

            if (bestLen >= 3)
            {
                bits.Write(1, 1);
                bits.Write(bestDist - 3, 13);
                long left = bestLen - 3;
                int[] widths = { 2, 3, 5, 8 };
                int w = 0;
                while (w < widths.Length)
                {
                    long cap = (1 << widths[w]) - 1;
                    long part = Math.Min(left, cap);
                    bits.Write(part, widths[w]);
                    left -= part;
                    if (part != cap) break;
                    w++;
                }
                if (w == widths.Length)
                {
                    while (left > 0)
                    {
                        long part = Math.Min(left, 255);
                        bits.Write(part, 8);
                        left -= part;
                        if (part != 255) break;
                    }
                }
                for (int i = 0; i < bestLen; i++)
                {
                    if (pos + i + 2 < n)
                    {
                        int key = (rev[pos + i] << 16) | (rev[pos + i + 1] << 8) | rev[pos + i + 2];
                        if (!head.TryGetValue(key, out var list)) head[key] = list = new List<int>();
                        list.Add(pos + i);
                    }
                }
                pos += bestLen;
            }
            else
            {
                bits.Write(0, 1);
                bits.Write(rev[pos], 8);
                if (pos + 2 < n)
                {
                    int key = (rev[pos] << 16) | (rev[pos + 1] << 8) | rev[pos + 2];
                    if (!head.TryGetValue(key, out var list)) head[key] = list = new List<int>();
                    list.Add(pos);
                }
                pos++;
            }
        }

        var body = bits.ToBytes();
        var output = new byte[0x10 + body.Length + RawPrefix];
        Buffer.BlockCopy(new byte[] { (byte)'C', (byte)'R', (byte)'I', (byte)'L', (byte)'A', (byte)'Y', (byte)'L', (byte)'A' }, 0, output, 0, 8);
        BitConverter.GetBytes(n - RawPrefix).CopyTo(output, 8);
        BitConverter.GetBytes(body.Length).CopyTo(output, 12);
        Buffer.BlockCopy(body, 0, output, 0x10, body.Length);
        Buffer.BlockCopy(data, 0, output, 0x10 + body.Length, RawPrefix);
        return output;
    }

    /// <summary>按位写、高位在前；最后不足一字节的补 0；写完把字节顺序倒过来（解码是从尾部往前读的）。</summary>
    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = new();
        private int _cur;
        private int _used;

        public void Write(long value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                _cur = (_cur << 1) | (int)((value >> i) & 1);
                if (++_used == 8)
                {
                    _bytes.Add((byte)_cur);
                    _cur = 0;
                    _used = 0;
                }
            }
        }

        public byte[] ToBytes()
        {
            if (_used > 0)
            {
                _bytes.Add((byte)(_cur << (8 - _used)));
                _cur = 0;
                _used = 0;
            }
            var arr = _bytes.ToArray();
            Array.Reverse(arr);
            return arr;
        }
    }
}
