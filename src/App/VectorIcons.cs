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

    // 每种压缩包一个配色，列表里靠颜色 + 字母一眼区分
    public static readonly Color ZipColor = Color.FromArgb(0x5B, 0x5B, 0xD6);
    public static readonly Color RarColor = Color.FromArgb(0xC0, 0x5A, 0x9E);
    public static readonly Color SevenColor = Color.FromArgb(0xD1, 0x83, 0x2B);
    public static readonly Color QuPColor = Color.FromArgb(0x11, 0xA3, 0xA3);
    public static readonly Color TarColor = Color.FromArgb(0x6B, 0x72, 0x80);
    public static readonly Color GzColor = Color.FromArgb(0x7C, 0x6A, 0xD6);
    public static readonly Color XzColor = Color.FromArgb(0xC0, 0x55, 0x3A);
    public static readonly Color BzColor = Color.FromArgb(0x2F, 0x9E, 0x6E);
    public static readonly Color ZstColor = Color.FromArgb(0x3E, 0x8F, 0xB8);
    public static readonly Color IsoColor = Color.FromArgb(0x5F, 0x88, 0xD6);
    public static readonly Color CabColor = Color.FromArgb(0x8A, 0x6E, 0x4B);
    public static readonly Color WimColor = Color.FromArgb(0x4E, 0x7F, 0x5B);
    public static readonly Color DmgColor = Color.FromArgb(0x8B, 0x8F, 0xA8);
    public static readonly Color ChmColor = Color.FromArgb(0x7A, 0x5C, 0x9E);
    public static readonly Color PkgColor = Color.FromArgb(0xB5, 0x50, 0x3E);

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
            case ".zip": case ".zipx":
                return ("arc_pure12", ZipColor);
            case ".rar": case ".r00":
                return ("arc_pure12", RarColor);
            case ".7z":
                return ("arc_pure12", SevenColor);
            case ".qup":
                return ("arc_pure12", QuPColor);
            case ".tar":
                return ("arc_pure12", TarColor);
            case ".gz": case ".tgz": case ".gzip":
                return ("arc_pure12", GzColor);
            case ".xz": case ".txz": case ".lzma":
                return ("arc_pure12", XzColor);
            case ".bz2": case ".tbz2":
                return ("arc_pure12", BzColor);
            case ".lzo": case ".lzop": case ".tzo":
                return ("arc_pure12", ZstColor);
            case ".zst": case ".zstd":
                return ("arc_pure12", ZstColor);
            case ".iso":
                return ("arc_pure12", IsoColor);
            case ".cab":
                return ("arc_pure12", CabColor);
            case ".wim": case ".swm":
                return ("arc_pure12", WimColor);
            case ".dmg":
                return ("arc_pure12", DmgColor);
            case ".chm":
                return ("arc_pure12", ChmColor);
            case ".z": case ".taz":
                return ("arc_pure12", GzColor);
            case ".br":
                return ("arc_pure12", ZstColor);
            case ".pak": case ".pck": case ".unity3d": case ".assetbundle": case ".unityweb":
                return ("arc_pure12", PurpleColor);
            case ".aab": case ".obb":
                return ("arc_pure12", PurpleColor);
            case ".ipsw":
                return ("arc_pure12", GrayColor);
            case ".msix": case ".appx": case ".msixbundle": case ".appxbundle":
                return ("arc_pure12", BlueColor);
            case ".xpi":
                return ("arc_pure12", PinkColor);
            case ".mcpack": case ".mcworld": case ".mcaddon":
                return ("arc_pure12", BzColor);
            case ".apkg":
                return ("arc_pure12", RarColor);
            case ".pages": case ".numbers": case ".key":
                return ("arc_pure12", DocColor);            case ".rpm": case ".deb":
                return ("arc_pure12", PkgColor);
            case ".exe": case ".dll": case ".apk": case ".msi": case ".bat": case ".cmd": case ".sys":
                return ("app", BlueColor);
            case ".txt": case ".md": case ".log": case ".json": case ".xml": case ".ini":
            case ".csv": case ".yml": case ".yaml": case ".cs": case ".js": case ".py": case ".html":
                return ("text", DocColor);
            default:
                return ("file", GrayColor);
        }
    }

    private static string LetterOf(string name) => name switch
    {
        "arc_zip" => "Z",
        "arc_rar" => "R",
        "arc_7z" => "7",
        "arc_qup" => "Q",
        "arc_tar" => "T",
        "arc_gz" => "G",
        "arc_xz" => "X",
        "arc_bz2" => "B",
        "arc_zst" => "S",
        "arc_iso" => "I",
        "arc_cab" => "C",
        "arc_wim" => "W",
        "arc_dmg" => "D",
        "arc_chm" => "H",
        "arc_pkg" => "P",
        _ => "A"
    };

    /// <summary>
    /// 纯压缩包图标（不带格式字母的通用归档图形）：
    /// 1 拉链档案盒 / 2 自封袋横向拉链 / 3 左右向中压缩箭头 / 4 开箱收纳箭头。
    /// 24 网格，按尺寸缩放。
    /// </summary>
    private static void DrawPure(Graphics g, float u, int size, Color color, int variant)
    {
        float w = Math.Max(1.25f, 1.7f * u);
        using var pen = new Pen(color, w) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var soft = new SolidBrush(Color.FromArgb(46, color));
        using var solid = new SolidBrush(color);
        float thinW = Math.Max(1f, 1.05f * u);
        using var thin = new Pen(Color.FromArgb(190, color), thinW) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        // 竖拉链齿：以 cx 为中心左右交错
        void TeethV(float cx, float y0, float y1)
        {
            float step = 2.4f * u;
            bool left = true;
            for (float y = y0; y <= y1 + 0.01f; y += step)
            {
                float a = left ? cx - 1.7f * u : cx + 0.45f * u;
                float b = left ? cx - 0.45f * u : cx + 1.7f * u;
                g.DrawLine(thin, a, y, b, y);
                left = !left;
            }
        }

        // 横拉链齿：以 cy 为中心上下交错
        void TeethH(float cy, float x0, float x1)
        {
            float step = 2.4f * u;
            bool up = true;
            for (float x = x0; x <= x1 + 0.01f; x += step)
            {
                float a = up ? cy - 1.7f * u : cy + 0.45f * u;
                float b = up ? cy - 0.45f * u : cy + 1.7f * u;
                g.DrawLine(thin, x, a, x, b);
                up = !up;
            }
        }

        // 拉链头（实心小块）
        void SliderV(float cx, float cy)
        {
            float hw = 1.5f * u, hh = 1.9f * u;
            using var body = Rounded(new RectangleF(cx - hw, cy - hh, hw * 2, hh * 2), 1.0f * u);
            g.FillPath(solid, body);
        }
        void SliderH(float cx, float cy)
        {
            float hw = 1.9f * u, hh = 1.5f * u;
            using var body = Rounded(new RectangleF(cx - hw, cy - hh, hw * 2, hh * 2), 1.0f * u);
            g.FillPath(solid, body);
        }

        switch (variant)
        {
            case 1: // 拉链档案盒：盒体 + 顶盖线 + 中间竖拉链
                using (var box = Rounded(new RectangleF(3.8f * u, 3.4f * u, 16.4f * u, 17.2f * u), 2.6f * u))
                {
                    g.FillPath(soft, box);
                    g.DrawPath(pen, box);
                }
                g.DrawLine(pen, 4.1f * u, 7.6f * u, 19.9f * u, 7.6f * u);
                SliderV(12f * u, 9.9f * u);
                g.DrawLine(pen, 12f * u, 11.4f * u, 12f * u, 19.4f * u);
                TeethV(12f * u, 12.6f * u, 19.2f * u);
                break;

            case 2: // 自封袋：袋体 + 顶部横拉链
                using (var bag = Rounded(new RectangleF(3.8f * u, 4.6f * u, 16.4f * u, 16f * u), 3.2f * u))
                {
                    g.FillPath(soft, bag);
                    g.DrawPath(pen, bag);
                }
                g.DrawLine(pen, 4.2f * u, 9.2f * u, 15.4f * u, 9.2f * u);
                TeethH(9.2f * u, 5.4f * u, 15f * u);
                SliderH(17.2f * u, 9.2f * u);
                break;

            case 3: // 左右两条边 + 向中压缩箭头
                g.DrawLine(pen, 4.6f * u, 5.2f * u, 4.6f * u, 18.8f * u);
                g.DrawLine(pen, 19.4f * u, 5.2f * u, 19.4f * u, 18.8f * u);
                g.DrawLine(pen, 7.0f * u, 12f * u, 10.4f * u, 12f * u);
                g.DrawLine(pen, 8.4f * u, 9.9f * u, 10.8f * u, 12f * u);
                g.DrawLine(pen, 8.4f * u, 14.1f * u, 10.8f * u, 12f * u);
                g.DrawLine(pen, 17.0f * u, 12f * u, 13.6f * u, 12f * u);
                g.DrawLine(pen, 15.6f * u, 9.9f * u, 13.2f * u, 12f * u);
                g.DrawLine(pen, 15.6f * u, 14.1f * u, 13.2f * u, 12f * u);
                break;

            case 4: // 敞口箱 + 向下的收纳箭头
                using (var tray = new GraphicsPath())
                {
                    tray.AddLine(4.2f * u, 10.2f * u, 19.8f * u, 10.2f * u);
                    tray.AddLine(19.8f * u, 10.2f * u, 18.6f * u, 20.4f * u);
                    tray.AddLine(18.6f * u, 20.4f * u, 5.4f * u, 20.4f * u);
                    tray.AddLine(5.4f * u, 20.4f * u, 4.2f * u, 10.2f * u);
                    tray.CloseFigure();
                    g.FillPath(soft, tray);
                    g.DrawPath(pen, tray);
                }
                g.DrawLine(pen, 4.2f * u, 13.4f * u, 19.8f * u, 13.4f * u);
                g.DrawLine(pen, 12f * u, 2.8f * u, 12f * u, 11.2f * u);
                g.DrawLine(pen, 9.1f * u, 8.4f * u, 12f * u, 11.4f * u);
                g.DrawLine(pen, 14.9f * u, 8.4f * u, 12f * u, 11.4f * u);
                break;

            case 9:  // 三层堆叠（本项目的紫 / 橙 / 青）+ 深色拉链
            case 10: // 三层堆叠（当前格式色的浅 / 中 / 深）+ 同色系拉链
                {
                    Color[] layers = variant == 9
                        ? new[] { AccentColor, SevenColor, QuPColor }
                        : new[] { Mix(color, 0.60f), Mix(color, 0.26f), Mix(color, 0.0f) };
                    Color strap = variant == 9 ? Color.FromArgb(0x1E, 0x22, 0x2A) : Mix(color, -0.58f);

                    float[] dx = { 0.0f, 0.9f, -0.2f };
                    float[] dw = { 0.0f, -0.9f, 0.2f };
                    for (int i = 0; i < 3; i++)
                    {
                        float top = (3.4f + i * 6.3f) * u;
                        float left = (4.2f + dx[i]) * u;
                        float wide = (15.6f + dw[i]) * u;
                        using var slab = Rounded(new RectangleF(left, top, wide, 5.0f * u), 1.3f * u);
                        using var fill = new SolidBrush(Mix(layers[i], 0.58f - i * 0.22f));
                        using var stroke = new Pen(layers[i], Math.Max(1.2f, 1.3f * u)) { LineJoin = LineJoin.Round };
                        g.FillPath(fill, slab);
                        g.DrawPath(stroke, slab);

                        // 右端书页：两条短竖线
                        using var page = new Pen(Color.FromArgb(170, layers[i]), Math.Max(1f, 1.0f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        g.DrawLine(page, 15.6f * u, (top + 1.5f * u), 15.6f * u, (top + 3.5f * u));
                        g.DrawLine(page, 17.2f * u, (top + 1.5f * u), 17.2f * u, (top + 3.5f * u));
                    }

                    // 竖向拉链带
                    using (var band = Rounded(new RectangleF(11.0f * u, 2.6f * u, 2.2f * u, 18.8f * u), 1.1f * u))
                    {
                        using var bandFill = new SolidBrush(strap);
                        g.FillPath(bandFill, band);
                    }

                    // 拉链齿
                    using (var tooth = new Pen(Color.White, Math.Max(1f, 1.0f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        bool left = true;
                        for (float y = 6.4f * u; y <= 21.0f * u; y += 2.2f * u)
                        {
                            float a = left ? 11.0f * u : 12.5f * u;
                            float b = left ? 11.5f * u : 13.2f * u;
                            g.DrawLine(tooth, a, y, b, y);
                            left = !left;
                        }
                    }

                    // 拉链头
                    using (var slider = Rounded(new RectangleF(10.5f * u, 2.0f * u, 3.2f * u, 4.0f * u), 1.2f * u))
                    {
                        using var sFill = new SolidBrush(Color.White);
                        using var sPen = new Pen(strap, Math.Max(1f, 1.2f * u));
                        g.FillPath(sFill, slider);
                        g.DrawPath(sPen, slider);
                    }
                    break;
                }

            case 11: // 三层堆叠（应用图标的蓝紫单色）+ 靠右拉链：浅填充 + 描边
            case 12: // 同上，三层做应用图标的蓝紫渐变填充
            case 13: // 同上，三层实心蓝紫渐变，无描边
                {
                    Color blue = Color.FromArgb(0x30, 0x83, 0xFF);
                    Color violet = Color.FromArgb(0x6D, 0x3A, 0xE5);
                    Color line = Color.FromArgb(0x4C, 0x53, 0xDF);
                    Color strap = Color.FromArgb(0x22, 0x26, 0x33);

                    var stack = new RectangleF(4.2f * u, 3.4f * u, 15.6f * u, 18.3f * u);
                    using var grad = new LinearGradientBrush(stack, blue, violet, LinearGradientMode.Vertical);

                    for (int i = 0; i < 3; i++)
                    {
                        float top = (3.4f + i * 6.3f) * u;
                        using var slab = Rounded(new RectangleF(4.2f * u, top, 15.6f * u, 5.0f * u), 1.15f * u);
                        if (variant == 11)
                        {
                            using var light = new SolidBrush(Color.FromArgb(0xEE, 0xF0, 0xFE));
                            g.FillPath(light, slab);
                            using var stroke = new Pen(line, Math.Max(1.4f, 1.7f * u)) { LineJoin = LineJoin.Round };
                            g.DrawPath(stroke, slab);
                        }
                        else
                        {
                            g.FillPath(grad, slab);
                            if (variant == 12)
                            {
                                using var stroke = new Pen(Mix(line, -0.25f), Math.Max(1.1f, 1.2f * u)) { LineJoin = LineJoin.Round };
                                g.DrawPath(stroke, slab);
                            }
                        }
                    }

                    // 靠右的竖向拉链
                    float zx = 15.0f * u;
                    using (var band = Rounded(new RectangleF(zx - 1.4f * u, 2.2f * u, 2.8f * u, 19.4f * u), 1.0f * u))
                    {
                        using var bandFill = new SolidBrush(strap);
                        g.FillPath(bandFill, band);
                    }
                    using (var tooth = new Pen(Color.White, Math.Max(1f, 1.0f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        bool left = true;
                        for (float y = 6.4f * u; y <= 20.8f * u; y += 2.2f * u)
                        {
                            float a = left ? zx - 1.05f * u : zx + 0.05f * u;
                            float b = left ? zx - 0.05f * u : zx + 1.05f * u;
                            g.DrawLine(tooth, a, y, b, y);
                            left = !left;
                        }
                    }
                    if (size >= 26)
                    {
                        using var slider = Rounded(new RectangleF(zx - 1.55f * u, 1.7f * u, 3.1f * u, 3.1f * u), 0.9f * u);
                        using var sFill = new SolidBrush(strap);
                        g.FillPath(sFill, slider);
                        using var slot = new Pen(Color.White, Math.Max(1f, 0.9f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        g.DrawLine(slot, zx, 2.4f * u, zx, 4.1f * u);
                    }
                    break;
                }
        }
    }
    /// <summary>把颜色朝白（t&gt;0）或朝黑（t&lt;0）混合。</summary>
    private static Color Mix(Color c, float t)
    {
        if (t >= 0)
        {
            return Color.FromArgb(
                (int)(c.R + (255 - c.R) * t),
                (int)(c.G + (255 - c.G) * t),
                (int)(c.B + (255 - c.B) * t));
        }
        float k = 1f + t;
        return Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k));
    }

    /// <summary>压缩包图标：箱子 + 格式字母，24 网格按尺寸缩放。</summary>
    private static void DrawArchive(Graphics g, float u, int size, Color color, string letter)
    {
        float w = Math.Max(1.25f, 1.7f * u);
        using var pen = new Pen(color, w)
        {
            LineJoin = LineJoin.Round,
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        using var soft = new SolidBrush(Color.FromArgb(46, color));
        using var solid = new SolidBrush(color);

        // 箱盖
        var lid = new RectangleF(4.4f * u, 4.4f * u, 15.2f * u, 4.6f * u);
        using (var lidPath = Rounded(lid, 1.6f * u))
        {
            g.FillPath(soft, lidPath);
            g.DrawPath(pen, lidPath);
        }

        // 箱身（下窄的梯形）
        using (var body = new GraphicsPath())
        {
            body.AddLine(4.4f * u, 9f * u, 19.6f * u, 9f * u);
            body.AddLine(19.6f * u, 9f * u, 18.3f * u, 20.2f * u);
            body.AddLine(18.3f * u, 20.2f * u, 5.7f * u, 20.2f * u);
            body.AddLine(5.7f * u, 20.2f * u, 4.4f * u, 9f * u);
            body.CloseFigure();
            g.FillPath(soft, body);
            g.DrawPath(pen, body);
        }

        // 箱盖上的封箱胶带，让它读起来是包裹而不是手提袋
        using (var tape = new Pen(Color.FromArgb(120, color), Math.Max(1f, 1.2f * u)))
        {
            g.DrawLine(tape, 12f * u, 4.6f * u, 12f * u, 8.8f * u);
        }

        if (size >= 22)
        {
            // 大尺寸放格式字母，小尺寸只留封条，避免糊成一团
            float fs = 8.4f * u;
            using var font = new Font("Segoe UI", fs, FontStyle.Bold, GraphicsUnit.Pixel);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString(letter, font, solid, new RectangleF(4.4f * u, 9.6f * u, 15.2f * u, 10.2f * u), fmt);
        }
        else
        {
            using var tape = new Pen(Color.FromArgb(150, color), Math.Max(1f, 1.5f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(tape, 8.8f * u, 14.8f * u, 15.2f * u, 14.8f * u);
        }
    }

    /// <summary>圆角矩形路径，单位已经是像素。</summary>
    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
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

        if (name.StartsWith("arc_pure", StringComparison.Ordinal))
        {
            int v = 1;
            if (name.Length > 8 && int.TryParse(name.Substring(8), out int parsed)) v = parsed;
            DrawPure(g, u, size, color, v);
            return bmp;
        }

        if (name.StartsWith("arc_", StringComparison.Ordinal))
        {
            DrawArchive(g, u, size, color, LetterOf(name));
            return bmp;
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

            case "search":
                g.DrawEllipse(pen, 3.8f * u, 3.8f * u, 12.4f * u, 12.4f * u);
                g.DrawLine(pen, 15.2f * u, 15.2f * u, 20.4f * u, 20.4f * u);
                break;

            case "copy":
                g.DrawPath(pen, P((4.4f, 8.2f), (4.4f, 2.8f), (12.6f, 2.8f), (16.4f, 6.6f), (16.4f, 8.2f)));
                g.DrawPath(pen, P((7.6f, 6.6f), (7.6f, 21.2f), (19.6f, 21.2f), (19.6f, 6.6f), (7.6f, 6.6f)));
                break;

            case "sun":
                g.DrawEllipse(pen, 7.4f * u, 7.4f * u, 9.2f * u, 9.2f * u);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    float x1 = 12 + (float)Math.Cos(a) * 8.2f, y1 = 12 + (float)Math.Sin(a) * 8.2f;
                    float x2 = 12 + (float)Math.Cos(a) * 9.8f, y2 = 12 + (float)Math.Sin(a) * 9.8f;
                    g.DrawLine(pen, x1 * u, y1 * u, x2 * u, y2 * u);
                }
                break;

            case "moon":
                g.DrawArc(pen, 4.2f * u, 2.6f * u, 15.6f * u, 17f * u, 300f, 250f);
                break;

            case "more":
                g.FillEllipse(brush, 5.2f * u, 11f * u, 2.2f * u, 2.2f * u);
                g.FillEllipse(brush, 10.9f * u, 11f * u, 2.2f * u, 2.2f * u);
                g.FillEllipse(brush, 16.6f * u, 11f * u, 2.2f * u, 2.2f * u);
                break;

            case "list":
                g.DrawLine(pen, 8.4f * u, 6.4f * u, 20f * u, 6.4f * u);
                g.DrawLine(pen, 8.4f * u, 12f * u, 20f * u, 12f * u);
                g.DrawLine(pen, 8.4f * u, 17.6f * u, 20f * u, 17.6f * u);
                g.FillRectangle(brush, 4f * u, 5.6f * u, 2f * u, 1.8f * u);
                g.FillRectangle(brush, 4f * u, 11.2f * u, 2f * u, 1.8f * u);
                g.FillRectangle(brush, 4f * u, 16.8f * u, 2f * u, 1.8f * u);
                break;

            case "grid":
                g.DrawRectangle(pen, 4f * u, 4f * u, 7f * u, 7f * u);
                g.DrawRectangle(pen, 13f * u, 4f * u, 7f * u, 7f * u);
                g.DrawRectangle(pen, 4f * u, 13f * u, 7f * u, 7f * u);
                g.DrawRectangle(pen, 13f * u, 13f * u, 7f * u, 7f * u);
                break;

            case "eye":
                g.DrawPath(pen, P((2.6f, 12f), (7f, 7.4f), (12f, 6f), (17f, 7.4f), (21.4f, 12f), (17f, 16.6f), (12f, 18f), (7f, 16.6f), (2.6f, 12f)));
                g.DrawEllipse(pen, 9f * u, 9f * u, 6f * u, 6f * u);
                break;

            case "chevronDown":
                g.DrawPath(pen, P((6.8f, 9.2f), (12f, 14.6f), (17.2f, 9.2f)));
                break;

            case "chevronRight":
                g.DrawPath(pen, P((9.2f, 6.8f), (14.6f, 12f), (9.2f, 17.2f)));
                break;

            default:
                g.DrawRectangle(pen, 5f * u, 5f * u, 14f * u, 14f * u);
                break;
        }

        return bmp;
    }
}
