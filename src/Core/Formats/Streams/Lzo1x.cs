using System;

namespace Quiddre.Core.Formats.Streams;

/// <summary>
/// LZO1X 解压。没有外部库可用（7-Zip 不认 LZO），所以按 miniLZO 的
/// lzo1x_decompress 主循环自己实现一份，只做解压、不做压缩。
///
/// 记号结构（跟 miniLZO 一一对应）：
///   开头字节 &gt; 17 表示先来一段字面量，长度 = 字节值 - 17；
///   然后循环：t &gt;= 16 是匹配，t == 0 是"长字面量"，其余 t 是短字面量段（长度 t + 3）。
///   匹配分四种：t &gt;= 64（短偏移）、t &gt;= 32（中偏移）、t &gt;= 16（长偏移，也是流结束标记）、
///   t &lt; 16（两字节短匹配）。每次匹配后面最多跟 3 个字面量，数量藏在"最后那个偏移字节"的低 2 位。
/// </summary>
internal static class Lzo1x
{
    /// <summary>把 src[0..srcLen) 解到 dst（容量 dstLen），成功返回 true。</summary>
    public static bool Decompress(byte[] src, int srcLen, byte[] dst, int dstLen, out int written)
    {
        written = 0;
        if (srcLen < 1) return false;

        int ip = 0, op = 0, t = 0;
        bool finished = false;
        int state = 0;   // 0 = 要读新记号；1 = 刚拷完字面量（后面一定是匹配）；2 = 手上已有匹配记号 t

        // 拷 n 个字面量
        bool Lit(int n)
        {
            if (n < 0 || ip + n > srcLen || op + n > dstLen) return false;
            Buffer.BlockCopy(src, ip, dst, op, n);
            ip += n; op += n;
            return true;
        }

        // 从 op - off 处往回拷 len 字节，允许重叠（前向一字节一拷）
        bool Back(int off, int len)
        {
            int from = op - off;
            if (off <= 0 || from < 0 || op + len > dstLen) return false;
            for (int i = 0; i < len; i++) dst[op + i] = dst[from + i];
            op += len;
            return true;
        }

        // 匹配后面那 0..3 个字面量；顺便决定下一步读什么
        bool Trailing()
        {
            int n = src[ip - 2] & 3;
            if (n == 0) { state = 0; return true; }
            if (!Lit(n)) return false;
            if (ip >= srcLen) return false;
            t = src[ip++];
            state = 2;
            return true;
        }

        // 解一个匹配记号
        bool Match(int tok)
        {
            int len, off;
            if (tok >= 64)
            {
                if (ip >= srcLen) return false;
                off = 1 + ((tok >> 2) & 7) + (src[ip++] << 3);
                len = (tok >> 5) + 1;
                if (!Back(off, len)) return false;
            }
            else if (tok >= 32)
            {
                len = tok & 31;
                if (len == 0)
                {
                    while (true)
                    {
                        if (ip >= srcLen) return false;
                        if (src[ip] != 0) break;
                        len += 255; ip++;
                    }
                    len += 31 + src[ip++];
                }
                if (ip + 1 >= srcLen) return false;
                off = 1 + (src[ip] >> 2) + (src[ip + 1] << 6);
                ip += 2;
                if (!Back(off, len + 2)) return false;
            }
            else if (tok >= 16)
            {
                len = tok & 7;
                if (len == 0)
                {
                    while (true)
                    {
                        if (ip >= srcLen) return false;
                        if (src[ip] != 0) break;
                        len += 255; ip++;
                    }
                    len += 7 + src[ip++];
                }
                if (ip + 1 >= srcLen) return false;
                int dist = ((tok & 8) << 11) + (src[ip] >> 2) + (src[ip + 1] << 6);
                ip += 2;
                if (dist == 0) { finished = true; state = 0; return true; }   // 流结束标记
                if (!Back(dist + 0x4000, len + 2)) return false;
            }
            else
            {
                // 两字节短匹配：固定 2 字节、偏移 0x801 起
                if (ip >= srcLen) return false;
                off = 1 + (tok >> 2) + (src[ip++] << 2);
                if (!Back(off, 2)) return false;
            }
            return Trailing();
        }

        // 流开头的字面量段
        if (src[0] > 17)
        {
            int n0 = src[ip++] - 17;
            if (!Lit(n0)) return false;
            if (n0 < 4)
            {
                if (ip >= srcLen) return false;
                t = src[ip++];
                state = 2;
            }
            else state = 1;
        }

        while (!finished)
        {
            if (state == 2)
            {
                if (!Match(t)) return false;
                continue;
            }
            if (ip >= srcLen) return false;
            t = src[ip++];

            if (state == 1)
            {
                // 字面量段后面的记号一定是匹配
                if (t >= 16)
                {
                    if (!Match(t)) return false;
                    continue;
                }
                if (ip >= srcLen) return false;
                int off = 0x801 + (t >> 2) + (src[ip++] << 2);
                if (!Back(off, 3)) return false;
                if (!Trailing()) return false;
                continue;
            }

            // state 0：t >= 16 直接是匹配，否则是字面量段
            if (t >= 16)
            {
                if (!Match(t)) return false;
                continue;
            }
            int len = t;
            if (len == 0)
            {
                while (true)
                {
                    if (ip >= srcLen) return false;
                    if (src[ip] != 0) break;
                    len += 255; ip++;
                }
                len += 15 + src[ip++];
            }
            if (!Lit(len + 3)) return false;
            state = 1;
        }

        written = op;
        return op == dstLen;
    }
}
