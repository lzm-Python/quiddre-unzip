using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Quiddre.App;

// 界面图标全部用 GDI+ 矢量路径现绘，不引用任何位图文件，缩放不糊。
public static class VectorIcons
{
    private static readonly Color Ink = Color.FromArgb(0x3B, 0x3E, 0x8F);
    private static readonly Color Accent = Color.FromArgb(0xF5, 0x87, 0x2E);
    private static readonly Color Paper = Color.FromArgb(0xEE, 0xF0, 0xFB);

    private static readonly Dictionary<string, Image> Cache = new();

    public static Image Get(string name)
    {
        if (Cache.TryGetValue(name, out var img)) return img;
        img = Draw(name, 20);
        Cache[name] = img;
        return img;
    }

    private static Bitmap Draw(string name, int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float u = size / 20f;                       // 以 20×20 为设计网格等比放大
        using var ink = new Pen(Ink, 1.6f * u);
        using var accent = new Pen(Accent, 1.9f * u);
        using var fill = new SolidBrush(Paper);

        switch (name)
        {
            case "open":
                // 文件夹 + 上翻箭头
                {
                    var p = new GraphicsPath();
                    p.AddLine(2 * u, 6 * u, 7 * u, 6 * u);
                    p.AddLine(7 * u, 6 * u, 8.6f * u, 8 * u);
                    p.AddLine(8.6f * u, 8 * u, 18 * u, 8 * u);
                    p.AddLine(18 * u, 8 * u, 18 * u, 16 * u);
                    p.AddLine(18 * u, 16 * u, 2 * u, 16 * u);
                    p.CloseFigure();
                    g.FillPath(fill, p);
                    g.DrawPath(ink, p);
                    p.Dispose();
                    g.DrawLine(accent, 10 * u, 15 * u, 10 * u, 9.6f * u);
                    g.DrawLine(accent, 8.3f * u, 11.4f * u, 10 * u, 9.6f * u);
                    g.DrawLine(accent, 11.7f * u, 11.4f * u, 10 * u, 9.6f * u);
                }
                break;

            case "extractAll":
                // 箱子 + 向下箭头
                {
                    g.FillRectangle(fill, 3 * u, 5 * u, 14 * u, 11 * u);
                    g.DrawRectangle(ink, 3 * u, 5 * u, 14 * u, 11 * u);
                    g.DrawLine(ink, 3 * u, 8 * u, 17 * u, 8 * u);
                    g.DrawLine(accent, 10 * u, 9.6f * u, 10 * u, 15 * u);
                    g.DrawLine(accent, 8f * u, 13f * u, 10 * u, 15 * u);
                    g.DrawLine(accent, 12f * u, 13f * u, 10 * u, 15 * u);
                }
                break;

            case "extractSel":
                // 箱子 + 对勾
                {
                    g.FillRectangle(fill, 3 * u, 5 * u, 14 * u, 11 * u);
                    g.DrawRectangle(ink, 3 * u, 5 * u, 14 * u, 11 * u);
                    g.DrawLine(ink, 3 * u, 8 * u, 17 * u, 8 * u);
                    g.DrawLine(accent, 6.4f * u, 12.6f * u, 9.4f * u, 15.2f * u);
                    g.DrawLine(accent, 9.4f * u, 15.2f * u, 14f * u, 9.6f * u);
                }
                break;

            case "create":
                // 箱子 + 加号
                {
                    g.FillRectangle(fill, 3 * u, 5 * u, 14 * u, 11 * u);
                    g.DrawRectangle(ink, 3 * u, 5 * u, 14 * u, 11 * u);
                    g.DrawLine(ink, 3 * u, 8 * u, 17 * u, 8 * u);
                    g.DrawLine(accent, 10 * u, 9.8f * u, 10 * u, 14.6f * u);
                    g.DrawLine(accent, 7.6f * u, 12.2f * u, 12.4f * u, 12.2f * u);
                }
                break;

            case "apk":
                // 手机 + 屏幕点
                {
                    var p = new GraphicsPath();
                    p.AddArc(5 * u, 2 * u, 10 * u, 10 * u, 180, 180);
                    p.AddLine(15 * u, 7 * u, 15 * u, 15 * u);
                    p.AddArc(5 * u, 10 * u, 10 * u, 10 * u, 0, 180);
                    p.CloseFigure();
                    g.FillPath(fill, p);
                    g.DrawPath(ink, p);
                    p.Dispose();
                    g.DrawLine(ink, 5 * u, 7 * u, 15 * u, 7 * u);
                    using var dot = new SolidBrush(Accent);
                    g.FillEllipse(dot, 8.8f * u, 11.6f * u, 2.4f * u, 2.4f * u);
                }
                break;

            case "about":
                // 圆圈 + i
                {
                    g.FillEllipse(fill, 2.4f * u, 2.4f * u, 15.2f * u, 15.2f * u);
                    g.DrawEllipse(ink, 2.4f * u, 2.4f * u, 15.2f * u, 15.2f * u);
                    g.FillEllipse(new SolidBrush(Accent), 9.3f * u, 5.4f * u, 2.2f * u, 2.2f * u);
                    g.DrawLine(accent, 10.4f * u, 9.4f * u, 10.4f * u, 14.6f * u);
                }
                break;

            default:
                g.DrawRectangle(ink, 4 * u, 4 * u, 12 * u, 12 * u);
                break;
        }

        return bmp;
    }
}
