using System.Drawing;
using System.Drawing.Drawing2D;

namespace Quiddre.App;

/// <summary>开发用：--iconcand 导出"纯压缩包"图标的候选样张，供挑选。</summary>
internal static class IconCandidates
{
    private static readonly (string Name, string Label, Color Color)[] Rows =
    {
        ("arc_pure11", "1  蓝紫单色 · 浅填充 + 描边", VectorIcons.ZipColor),
        ("arc_pure12", "2  蓝紫渐变填充 + 细描边", VectorIcons.ZipColor),
        ("arc_pure13", "3  蓝紫渐变实心，无描边", VectorIcons.ZipColor),
        ("arc_zip",    "现在这样（箱子 + 字母）", VectorIcons.ZipColor)
    };

    private static readonly int[] Sizes = { 22, 32, 48, 64 };

    public static void Save(string path)
    {
        int rowH = 80;
        int width = 320 + Sizes.Length * 90;
        int height = 64 + Rows.Length * rowH;

        using var bmp = new Bitmap(width, height);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.White);

        using var title = new Font("Microsoft YaHei UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);
        using var label = new Font("Microsoft YaHei UI", 12, FontStyle.Regular, GraphicsUnit.Pixel);
        g.DrawString("Quiddre Unzip · 三层堆叠 + 靠右拉链（应用图标蓝紫配色）", title, Brushes.Black, 16, 18);

        for (int i = 0; i < Rows.Length; i++)
        {
            int y = 60 + i * rowH;
            g.DrawString(Rows[i].Label, label, Brushes.DimGray, 16, y + 26);
            for (int j = 0; j < Sizes.Length; j++)
            {
                int s = Sizes[j];
                using var img = VectorIcons.Get(Rows[i].Name, s, Rows[i].Color);
                int x = 320 + j * 90;
                g.DrawImage(img, x, y + (rowH - s) / 2, s, s);
            }
            using var line = new Pen(Color.FromArgb(0xEE, 0xF0, 0xF3));
            g.DrawLine(line, 16, y + rowH - 1, width - 16, y + rowH - 1);
        }

        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
