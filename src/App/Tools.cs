using System.Diagnostics;
using System.IO;

namespace Quiddre.App;

internal static class Tools
{
    /// <summary>把内置的 7za.exe 释放到用户目录，返回路径。</summary>
    public static string? Ensure7za()
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quiddre", "tools");
            string exe = Path.Combine(dir, "7za.exe");
            if (File.Exists(exe) && new FileInfo(exe).Length > 100_000) return exe;

            Directory.CreateDirectory(dir);
            using var res = typeof(Tools).Assembly.GetManifestResourceStream("7za.exe");
            if (res == null) return null;
            using var fs = new FileStream(exe, FileMode.Create, FileAccess.Write, FileShare.None);
            res.CopyTo(fs);
            return exe;
        }
        catch
        {
            return null;
        }
    }
}
