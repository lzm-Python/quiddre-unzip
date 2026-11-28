using System.IO;

namespace Quiddre.Core;

public static class Safety
{
    public const long MaxSingleFileBytes = 8L * 1024 * 1024 * 1024;      // 单文件上限 8GB
    public const long MaxTotalBytes = 64L * 1024 * 1024 * 1024;          // 单次解压总量 64GB
    public const double MaxRatio = 200.0;                                 // 压缩比上限

    /// <summary>把包内条目名安全地拼到目标根目录下，越界直接抛异常。</summary>
    public static string Resolve(string root, string entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath))
            throw new InvalidOperationException("空文件名");

        string clean = entryPath.Replace('\\', '/').TrimStart('/');
        if (clean.Contains(':') || clean.StartsWith(".."))
            throw new InvalidOperationException($"可疑路径：{entryPath}");

        string full = Path.GetFullPath(Path.Combine(root, clean));
        string rootFull = Path.GetFullPath(root);
        if (!rootFull.EndsWith(Path.DirectorySeparatorChar))
            rootFull += Path.DirectorySeparatorChar;

        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"路径越界：{entryPath}");

        return full;
    }

    public static bool IsForbiddenTarget(string destDir)
    {
        string full = Path.GetFullPath(destDir).TrimEnd('\\').ToLowerInvariant();
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).ToLowerInvariant();
        string sys = Environment.GetFolderPath(Environment.SpecialFolder.System).ToLowerInvariant();
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).ToLowerInvariant();
        if (full == win || full.StartsWith(win + "\\")) return true;
        if (full == sys || full.StartsWith(sys + "\\")) return true;
        if (pf.Length > 0 && (full == pf || full.StartsWith(pf + "\\"))) return true;
        return false;
    }

    public static void CheckRatio(long packed, long unpacked, string name)
    {
        if (packed <= 0) return;
        if (unpacked > MaxSingleFileBytes)
            throw new InvalidOperationException($"文件过大，已中止：{name}");
        if (unpacked / (double)packed > MaxRatio && unpacked > 16L * 1024 * 1024)
            throw new InvalidOperationException($"压缩比异常（疑似压缩炸弹）：{name}");
    }
}
