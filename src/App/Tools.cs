using System.IO;

namespace Quiddre.App;

internal static class Tools
{
    /// <summary>把内置的 7z.exe 与 7z.dll 释放到用户目录，返回 7z.exe 路径。</summary>
    public static string? Ensure7z()
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quiddre", "tools");
            Directory.CreateDirectory(dir);

            string exe = Path.Combine(dir, "7z.exe");
            string dll = Path.Combine(dir, "7z.dll");

            if (!(File.Exists(exe) && new FileInfo(exe).Length > 400_000))
                Extract("7z.exe", exe);
            if (!(File.Exists(dll) && new FileInfo(dll).Length > 1_000_000))
                Extract("7z.dll", dll);

            return File.Exists(exe) ? exe : null;
        }
        catch
        {
            return null;
        }
    }

    private static void Extract(string resource, string target)
    {
        using var res = typeof(Tools).Assembly.GetManifestResourceStream(resource);
        if (res == null) return;
        using var fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
        res.CopyTo(fs);
    }
}
