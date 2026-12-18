using System.Diagnostics;
using System.Text;

namespace Quiddre.Core;

/// <summary>把包内条目名落到本机文件系统：修名字、防越界、防重名、支持长路径。</summary>
public static class EntryPath
{
    private static readonly char[] Bad = { '<', '>', ':', '"', '|', '?', '*', '\\', '/' };
    private static readonly string[] Reserved =
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>修掉 Windows 不认的字符，保留层级。会返回以 / 分隔的相对路径，可能为空。</summary>
    public static string Sanitize(string name)
    {
        var parts = new List<string>();
        foreach (var raw in name.Replace('\\', '/').Split('/'))
        {
            string seg = raw.Trim();
            if (seg.Length == 0 || seg == ".") continue;
            var sb = new StringBuilder(seg.Length);
            foreach (char c in seg)
            {
                if (c < 32 || Array.IndexOf(Bad, c) >= 0) sb.Append('_');
                else sb.Append(c);
            }
            string s = sb.ToString().TrimEnd('.', ' ');
            if (s.Length == 0) continue;

            string stem = s;
            int dot = s.IndexOf('.');
            if (dot > 0) stem = s[..dot];
            if (Reserved.Contains(stem, StringComparer.OrdinalIgnoreCase)) s = "_" + s;

            if (s.Length > 120) s = s[..100] + "_" + s.GetHashCode().ToString("x8");
            parts.Add(s);
        }
        return string.Join("/", parts);
    }

    /// <summary>拼成绝对路径；太长的自动加 \\?\ 前缀，免得被 260 卡住。</summary>
    public static string Combine(string root, string relative)
    {
        string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        string rootFull = Path.GetFullPath(root);
        if (!rootFull.EndsWith(Path.DirectorySeparatorChar)) rootFull += Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("路径越界：" + relative);
        return LongSafe(full);
    }

    public static string LongSafe(string full)
    {
        if (full.Length < 240 || full.StartsWith(@"\\?\")) return full;
        if (full.StartsWith(@"\\")) return @"\\?\UNC\" + full.TrimStart('\\');
        return @"\\?\" + full;
    }

    /// <summary>同名冲突时追加 (2)、(3)…，大小写不敏感。</summary>
    public static string Unique(HashSet<string> used, string relative)
    {
        if (used.Add(relative)) return relative;
        string dir = "";
        string file = relative;
        int slash = relative.LastIndexOf('/');
        if (slash >= 0) { dir = relative[..(slash + 1)]; file = relative[(slash + 1)..]; }

        string stem = file, ext = "";
        int dot = file.LastIndexOf('.');
        if (dot > 0) { stem = file[..dot]; ext = file[dot..]; }

        for (int i = 2; i < 10000; i++)
        {
            string cand = dir + stem + " (" + i + ")" + ext;
            if (used.Add(cand)) return cand;
        }
        string fallback = dir + stem + "_" + Guid.NewGuid().ToString("N")[..6] + ext;
        used.Add(fallback);
        return fallback;
    }
}

/// <summary>进度节流：一秒钟最多报十几次，三万个小文件也不会把界面淹掉。</summary>
public sealed class ProgressGate
{
    private readonly IProgress<ProgressInfo>? _p;
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private long _last;

    public ProgressGate(IProgress<ProgressInfo>? progress) => _p = progress;

    public void Report(ProgressInfo info, bool force = false)
    {
        if (_p == null) return;
        long now = _sw.ElapsedMilliseconds;
        if (!force && now - _last < 80) return;
        _last = now;
        _p.Report(info);
    }
}
