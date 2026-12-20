using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Quiddre.App;

/// <summary>开发用：--iconsheet 导出一张图标样张，方便核对每个压缩包图标的辨识度。</summary>
internal static class IconSheet
{
    private static readonly string[] Names =
    {
        "arc_zip", "arc_rar", "arc_7z", "arc_qup", "arc_tar", "arc_gz", "arc_xz", "arc_bz2",
        "arc_zst", "arc_iso", "arc_cab", "arc_wim", "arc_dmg", "arc_chm", "arc_pkg", "arc_other"
    };

    private static readonly Color[] Colors =
    {
        VectorIcons.ZipColor, VectorIcons.RarColor, VectorIcons.SevenColor, VectorIcons.QuPColor,
        VectorIcons.TarColor, VectorIcons.GzColor, VectorIcons.XzColor, VectorIcons.BzColor,
        VectorIcons.ZstColor, VectorIcons.IsoColor, VectorIcons.CabColor, VectorIcons.WimColor,
        VectorIcons.DmgColor, VectorIcons.ChmColor, VectorIcons.PkgColor, VectorIcons.GrayColor
    };

    private static readonly int[] Sizes = { 16, 20, 24, 32, 48 };

    public static void Save(string path)
    {
        int rowH = 64;
        int width = 200 + Sizes.Length * 70;
        int height = 60 + Names.Length * rowH;

        using var bmp = new Bitmap(width, height);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.White);

        using var title = new Font("Microsoft YaHei UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);
        using var label = new Font("Consolas", 12, FontStyle.Regular, GraphicsUnit.Pixel);
        g.DrawString("Quiddre Unzip 压缩包图标样张（16 / 20 / 24 / 32 / 48）", title, Brushes.Black, 16, 16);

        for (int i = 0; i < Names.Length; i++)
        {
            int y = 56 + i * rowH;
            g.DrawString(Names[i], label, Brushes.DimGray, 16, y + 22);
            for (int j = 0; j < Sizes.Length; j++)
            {
                int s = Sizes[j];
                var img = VectorIcons.Get(Names[i], s, Colors[i]);
                int x = 200 + j * 70;
                g.DrawImage(img, x, y + (rowH - s) / 2, s, s);
            }
            using var pen = new Pen(Color.FromArgb(0xEE, 0xF0, 0xF3));
            g.DrawLine(pen, 16, y + rowH - 1, width - 16, y + rowH - 1);
        }

        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
