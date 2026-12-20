using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Quiddre.App;

/// <summary>
/// 把界面上现绘的矢量图标做成 .ico，并挂到资源管理器里，让桌面上的压缩包显示成我们的图标。
/// 只改图标（DefaultIcon），不改原来的打开方式；卸载时把写进去的项删掉。
/// </summary>
internal static class FileIcons
{
    public const string IconName = "arc_pure12";

    /// <summary>我们要接管图标的扩展名。</summary>
    public static readonly string[] Extensions =
    {
        ".zip", ".zipx", ".rar", ".7z", ".qup", ".tar", ".tgz", ".gz",
        ".xz", ".bz2", ".zst", ".iso", ".cab", ".wim", ".dmg", ".chm", ".rpm", ".deb",
        ".aab", ".obb", ".ipsw", ".msix", ".appx", ".xpi", ".mcpack", ".mcworld", ".mcaddon", ".apkg",
        ".z", ".taz", ".br"
    };

    private static readonly int[] Sizes = { 16, 20, 24, 32, 48, 64, 128, 256 };

    public static string IconDir =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quiddre", "icons");

    public static string IconPath => System.IO.Path.Combine(IconDir, "quiddre-archive.ico");

    /// <summary>导出多尺寸 ico（32 位 BMP 帧，兼容老系统）。</summary>
    public static void SaveIco(string path)
    {
        string dir = System.IO.Path.GetDirectoryName(path)!;
        System.IO.Directory.CreateDirectory(dir);

        var frames = new List<(int Size, byte[] Dib)>();
        foreach (int s in Sizes)
        {
            using var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                using var img = VectorIcons.Get(IconName, s, VectorIcons.ZipColor);
                g.DrawImage(img, 0, 0, s, s);
            }
            frames.Add((s, ToDib(bmp)));
        }

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var w = new BinaryWriter(fs);
        w.Write((ushort)0);              // reserved
        w.Write((ushort)1);              // type = icon
        w.Write((ushort)frames.Count);

        int offset = 6 + 16 * frames.Count;
        foreach (var (size, dib) in frames)
        {
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0);            // palette
            w.Write((byte)0);            // reserved
            w.Write((ushort)1);          // planes
            w.Write((ushort)32);         // bpp
            w.Write(dib.Length);
            w.Write(offset);
            offset += dib.Length;
        }
        foreach (var (_, dib) in frames) w.Write(dib);
    }

    /// <summary>把 Bitmap 转成 ICO 用的 32 位 DIB（含 AND 掩码）。</summary>
    private static byte[] ToDib(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var pixels = new byte[w * h * 4];
        try
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * w * 4, w * 4);
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        int maskRow = ((w + 31) / 32) * 4;
        int maskSize = maskRow * h;
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write(40);          // biSize
        bw.Write(w);
        bw.Write(h * 2);       // 双倍高度：XOR + AND
        bw.Write((ushort)1);
        bw.Write((ushort)32);
        bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
        for (int y = h - 1; y >= 0; y--)
            bw.Write(pixels, y * w * 4, w * 4);
        bw.Write(new byte[maskSize]);
        bw.Flush();
        return ms.ToArray();
    }

    /// <summary>把图标挂到资源管理器：优先覆盖现有 ProgID 的 DefaultIcon，其次写扩展名自身的 DefaultIcon。</summary>
    public static List<string> Install()
    {
        SaveIco(IconPath);
        var log = new List<string>();
        foreach (string ext in Extensions)
        {
            try
            {
                string? progId = null;
                using (var k = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}"))
                    progId = k?.GetValue(null) as string;
                if (string.IsNullOrWhiteSpace(progId))
                {
                    using var k = Registry.ClassesRoot.OpenSubKey(ext);
                    progId = k?.GetValue(null) as string;
                }

                if (!string.IsNullOrWhiteSpace(progId))
                {
                    // auto_file 这类 ProgID 的图标由关联程序决定，覆盖 DefaultIcon 无效，
                    // 所以给它另立一个我们自己的 ProgID：图标用我们的，打开命令沿用原来的。
                    if (progId.EndsWith("_auto_file", StringComparison.OrdinalIgnoreCase))
                    {
                        string? cmd = null;
                        using (var oc = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{progId}\shell\open\command"))
                            cmd = oc?.GetValue(null) as string;

                        string own = "QuiddreUnzip" + ext;
                        using (var pk = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{own}\DefaultIcon"))
                            pk.SetValue(null, IconPath + ",0");
                        if (!string.IsNullOrWhiteSpace(cmd))
                        {
                            using var ck = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{own}\shell\open\command");
                            ck.SetValue(null, cmd);
                        }
                        using (var ek = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}"))
                            ek.SetValue(null, own);
                        log.Add(ext + " -> " + own + "（接管 auto_file）");
                        continue;
                    }

                    using var pk2 = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}\DefaultIcon");
                    pk2.SetValue(null, IconPath + ",0");
                    log.Add(ext + " -> " + progId);
                }
                else
                {
                    using var ek = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\DefaultIcon");
                    ek.SetValue(null, IconPath + ",0");
                    log.Add(ext + " -> 自身");
                }
            }
            catch (Exception ex)
            {
                log.Add(ext + " 失败：" + ex.Message);
            }
        }
        // UserChoice 指向 Applications\<exe> 的扩展名，图标跟着 exe 走，所以也给这个 ProgID 挂一份
        try
        {
            string exe = System.IO.Path.GetFileName(Environment.ProcessPath ?? "Quiddre Unzip.exe");
            using var ak = Registry.CurrentUser.CreateSubKey($@"Software\Classes\Applications\{exe}\DefaultIcon");
            ak.SetValue(null, IconPath + ",0");
            log.Add("Applications/" + exe + " -> 已挂图标");
        }
        catch (Exception ex)
        {
            log.Add("Applications 挂载失败：" + ex.Message);
        }

        NotifyShell();
        return log;
    }

    public static void Remove()
    {
        foreach (string ext in Extensions)
        {
            try
            {
                using var ek = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}\DefaultIcon", writable: true);
                if (ek?.GetValue(null) is string v && v.StartsWith(IconPath, StringComparison.OrdinalIgnoreCase))
                    Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{ext}\DefaultIcon", false);

                string? progId = null;
                using (var k = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}"))
                    progId = k?.GetValue(null) as string;
                if (string.IsNullOrWhiteSpace(progId))
                {
                    using var k = Registry.ClassesRoot.OpenSubKey(ext);
                    progId = k?.GetValue(null) as string;
                }
                if (!string.IsNullOrWhiteSpace(progId))
                {
                    using var pk = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{progId}\DefaultIcon", writable: true);
                    if (pk?.GetValue(null) is string pv && pv.StartsWith(IconPath, StringComparison.OrdinalIgnoreCase))
                        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{progId}\DefaultIcon", false);
                }
            }
            catch { }
        }
        NotifyShell();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    private static void NotifyShell()
    {
        const int SHCNE_ASSOCCHANGED = 0x08000000;
        const uint SHCNF_IDLIST = 0x0000;
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }
}
