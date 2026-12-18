using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Quiddre.App;

/// <summary>界面图标全部用 GDI+ 矢量路径现绘，24×24 设计网格，按需上色。</summary>
public static class VectorIcons
{
    private static readonly Dictionary<string, Image> Cache = new();

    public static readonly Color FolderColor = Color.FromArgb(0xE0, 0xA8, 0x3A);
    public static readonly Color DocColor = Color.FromArgb(0x6B, 0x72, 0x80);
    public static readonly Color BlueColor = Color.FromArgb(0x5F, 0x88, 0xD6);
    public static readonly Color GreenColor = Color.FromArgb(0x4A, 0xA0, 0x7A);
    public static readonly Color PinkColor = Color.FromArgb(0xC0, 0x5A, 0x9E);
    public static readonly Color PurpleColor = Color.FromArgb(0x7C, 0x6A, 0xD6);
    public static readonly Color AccentColor = Color.FromArgb(0x5B, 0x5B, 0xD6);
    public static readonly Color GrayColor = Color.FromArgb(0x9A, 0xA1, 0xAC);

    public static Image Get(string name, int size, Color color)
    {
        string key = name + "|" + size + "|" + color.ToArgb();
        if (Cache.TryGetValue(key, out var img)) return img;
        img = Draw(name, size, color);
        Cache[key] = img;
        return img;
    }

    public static Image Get(string name, int size = 18) => Get(name, size, AccentColor);

    /// <summary>按扩展名挑图标与颜色。</summary>
    public static (string Icon, Color Color) ForFile(string path)
    {
        string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        switch (ext)
        {
            case ".jpg": case ".jpeg": case ".png": case ".gif": case ".webp":
            case ".bmp": case ".ico": case ".heic": case ".svg":
                return ("image", GreenColor);
            case ".mp4": case ".mkv": case ".avi": case ".mov": case ".wmv":
            case ".flv": case ".webm": case ".ts": case ".m4v":
                return ("video", PinkColor);
            case ".mp3": case ".flac": case ".wav": case ".aac": case ".ogg": case ".m4a":
                return ("audio", PurpleColor);
            case ".zip": case ".7z": case ".rar": case ".qup": case ".tar": case ".gz":
            case ".xz": case ".bz2": case ".zst": case ".iso":
                return ("archive", AccentColor);
            case ".exe": case ".dll": case ".apk": case ".msi": case ".bat": case ".cmd": case ".sys":
                return ("app", BlueColor);
            case ".txt": case ".md": case ".log": case ".json": case ".xml": case ".ini":
            case ".csv": case ".yml": case ".yaml": case ".cs": case ".js": case ".py": case ".html":
                return ("text", DocColor);
            default:
                return ("file", GrayColor);
        }
    }

    private static Bitmap Draw(string name, int size, Color color)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        float u = size / 24f;
        using var pen = new Pen(color, Math.Max(1.3f, 1.75f * u))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        using var brush = new SolidBrush(color);
        using var soft = new SolidBrush(Color.FromArgb(28, color));
        using var folderFill = new SolidBrush(Color.FromArgb(60, color));

        // 24 网格折线，按当前尺寸放大
        GraphicsPath P(params (float X, float Y)[] pts)
        {
            var p = new GraphicsPath();
            if (pts.Length < 2) return p;
            p.AddLine(pts[0].X * u, pts[0].Y * u, pts[1].X * u, pts[1].Y * u);
            for (int i = 2; i < pts.Length; i++)
                p.AddLine(pts[i - 1].X * u, pts[i - 1].Y * u, pts[i].X * u, pts[i].Y * u);
            return p;
        }

        switch (name)
        {
            case "open":   // 打开的文件夹
                g.DrawPath(pen, P(
                    (3.2f, 8.4f), (3.2f, 6.2f), (5.0f, 6.2f), (6.8f, 8.2f), (20.8f, 8.2f), (20.8f, 8.6f)));
                g.DrawPath(pen, P((3.6f, 9.6f), (20.6f, 9.6f), (18.9f, 18.1f), (6.0f, 18.1f)));
                break;

            case "extractAll":  // 盒子 + 下箭头
                g.DrawPath(pen, P((4.2f, 4.6f), (19.8f, 4.6f), (19.8f, 15.4f), (4.2f, 15.4f), (4.2f, 4.6f)));
                g.DrawLine(pen, 4.2f * u, 8.6f * u, 19.8f * u, 8.6f * u);
                g.DrawLine(pen, 12 * u, 10.6f * u, 12 * u, 19.4f * u);
                g.DrawPath(pen, P((9.4f, 16.8f), (12f, 19.4f), (14.6f, 16.8f)));
                break;

            case "extractSel":  // 盒子 + 对勾
                g.DrawPath(pen, P((4.2f, 4.6f), (19.8f, 4.6f), (19.8f, 15.4f), (4.2f, 15.4f), (4.2f, 4.6f)));
                g.DrawLine(pen, 4.2f * u, 8.6f * u, 19.8f * u, 8.6f * u);
                g.DrawPath(pen, P((8.2f, 12.6f), (11.2f, 15.4f), (16.4f, 9.9f)));
                break;

            case "create":  // 方框 + 加号
                g.DrawPath(pen, P((4f, 4.4f), (20f, 4.4f), (20f, 19.6f), (4f, 19.6f), (4f, 4.4f)));
                g.DrawLine(pen, 12 * u, 8.6f * u, 12 * u, 15.4f * u);
                g.DrawLine(pen, 8.6f * u, 12 * u, 15.4f * u, 12 * u);
                break;

            case "addFile":
                g.DrawPath(pen, P((6f, 3.4f), (14f, 3.4f), (19f, 8.4f), (19f, 20.4f), (6f, 20.4f), (6f, 3.4f)));
                g.DrawPath(pen, P((14f, 3.4f), (14f, 8.4f), (19f, 8.4f)));
                g.DrawLine(pen, 12.4f * u, 12.4f * u, 12.4f * u, 17.2f * u);
                g.DrawLine(pen, 10f * u, 14.8f * u, 14.8f * u, 14.8f * u);
                break;

            case "addFolder":
                g.DrawPath(pen, P((3f, 7.6f), (3f, 5.4f), (6.2f, 5.4f), (8f, 7.6f), (21f, 7.6f), (21f, 18.2f), (3f, 18.2f), (3f, 7.6f)));
                g.DrawLine(pen, 12 * u, 10.6f * u, 12 * u, 16.2f * u);
                g.DrawLine(pen, 9.2f * u, 13.4f * u, 14.8f * u, 13.4f * u);
                break;

            case "apk":
                g.DrawPath(pen, P((7f, 3.6f), (17f, 3.6f), (17f, 20.4f), (7f, 20.4f), (7f, 3.6f)));
                g.DrawLine(pen, 7f * u, 7.6f * u, 17f * u, 7.6f * u);
                g.DrawLine(pen, 10.6f * u, 17.4f * u, 13.4f * u, 17.4f * u);
                break;

            case "about":
                g.DrawEllipse(pen, 3.2f * u, 3.2f * u, 17.6f * u, 17.6f * u);
                g.DrawLine(pen, 12 * u, 10.8f * u, 12 * u, 16.4f * u);
                g.FillEllipse(brush, 11f * u, 7.2f * u, 2f * u, 2f * u);
                break;

            case "folder":
                g.FillPath(new SolidBrush(Color.FromArgb(60, color)), P(
                    (3f, 7.8f), (3f, 5.6f), (6.4f, 5.6f), (8.2f, 7.8f), (21f, 7.8f), (21f, 18.2f), (3f, 18.2f), (3f, 7.8f)));
                g.DrawPath(pen, P((3f, 7.8f), (3f, 5.6f), (6.4f, 5.6f), (8.2f, 7.8f), (21f, 7.8f), (21f, 18.2f), (3f, 18.2f), (3f, 7.8f)));
                break;

            case "file":
                g.DrawPath(pen, P((6f, 3.2f), (14.2f, 3.2f), (19f, 8f), (19f, 20.6f), (6f, 20.6f), (6f, 3.2f)));
                g.DrawPath(pen, P((14.2f, 3.2f), (14.2f, 8f), (19f, 8f)));
                break;

            case "text":
                g.DrawPath(pen, P((6f, 3.2f), (14.2f, 3.2f), (19f, 8f), (19f, 20.6f), (6f, 20.6f), (6f, 3.2f)));
                g.DrawPath(pen, P((14.2f, 3.2f), (14.2f, 8f), (19f, 8f)));
                g.DrawLine(pen, 9f * u, 12.2f * u, 16f * u, 12.2f * u);
                g.DrawLine(pen, 9f * u, 15.4f * u, 16f * u, 15.4f * u);
                break;

            case "image":
                g.DrawPath(pen, P((3.6f, 5.4f), (20.4f, 5.4f), (20.4f, 18.6f), (3.6f, 18.6f), (3.6f, 5.4f)));
                g.FillEllipse(brush, 7.2f * u, 8.4f * u, 3f * u, 3f * u);
                g.DrawPath(pen, P((4.6f, 17.4f), (10.4f, 12f), (14.4f, 15.6f), (17f, 13.2f), (19.4f, 17.4f)));
                break;

            case "video":
                g.DrawPath(pen, P((3.6f, 5.4f), (20.4f, 5.4f), (20.4f, 18.6f), (3.6f, 18.6f), (3.6f, 5.4f)));
                g.FillPath(brush, P((10.2f, 9.2f), (15.4f, 12f), (10.2f, 14.8f)));
                break;

            case "audio":
                g.DrawPath(pen, P((9.4f, 16.4f), (9.4f, 6.6f), (18.6f, 4.8f), (18.6f, 14.2f)));
                g.DrawEllipse(pen, 6.4f * u, 15.2f * u, 5f * u, 4f * u);
                g.DrawEllipse(pen, 15.6f * u, 13f * u, 5f * u, 4f * u);
                break;

            case "archive":
                g.DrawPath(pen, P((3.8f, 5f), (20.2f, 5f), (20.2f, 19.4f), (3.8f, 19.4f), (3.8f, 5f)));
                g.DrawLine(pen, 3.8f * u, 8.6f * u, 20.2f * u, 8.6f * u);
                g.DrawLine(pen, 12 * u, 10.6f * u, 12 * u, 13.4f * u);
                g.FillRectangle(brush, 11f * u, 14.6f * u, 2f * u, 3f * u);
                break;

            case "app":
                g.DrawPath(pen, P((4.4f, 4.4f), (19.6f, 4.4f), (19.6f, 19.6f), (4.4f, 19.6f), (4.4f, 4.4f)));
                g.DrawPath(pen, P((4.4f, 9.2f), (19.6f, 9.2f)));
                g.DrawLine(pen, 8.2f * u, 13.6f * u, 10.4f * u, 16.4f * u);
                g.DrawLine(pen, 13.2f * u, 13.6f * u, 15.6f * u, 16.4f * u);
                break;

            case "chevron":
                g.DrawPath(pen, P((7.6f, 10f), (12f, 14.4f), (16.4f, 10f)));
                break;

            case "logo":  // Q 圆环 + 尾巴
                g.DrawEllipse(pen, 4f * u, 4f * u, 14.4f * u, 14.4f * u);
                g.DrawLine(pen, 14.4f * u, 14.4f * u, 19.6f * u, 19.6f * u);
                break;

            case "drop":
                g.DrawLine(pen, 12f * u, 3.6f * u, 12f * u, 14.4f * u);
                g.DrawPath(pen, P((8.2f, 10.6f), (12f, 14.6f), (15.8f, 10.6f)));
                g.DrawPath(pen, P((4.2f, 15.4f), (4.2f, 18.2f), (6.2f, 20.4f), (17.8f, 20.4f), (19.8f, 18.2f), (19.8f, 15.4f)));
                break;

            case "close":
                g.DrawLine(pen, 7f * u, 7f * u, 17f * u, 17f * u);
                g.DrawLine(pen, 17f * u, 7f * u, 7f * u, 17f * u);
                break;

            default:
                g.DrawRectangle(pen, 5f * u, 5f * u, 14f * u, 14f * u);
                break;
        }

        return bmp;
    }
}
