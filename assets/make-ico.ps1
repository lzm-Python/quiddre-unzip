# 由 PNG 生成多尺寸 Windows 图标（16/24/32/48/64/128/256）
# 用法：powershell -File assets\make-ico.ps1
# 需要 assets\app-icon.png（1536x1536，alpha 通道）

Add-Type -AssemblyName System.Drawing
$code = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class IconBuilder
{
    public static void Build(string srcPng, string outIco)
    {
        using (var src = Image.FromFile(srcPng))
        {
            int[] dib = { 16, 24, 32, 48 };
            int[] png = { 64, 128, 256 };
            var frames = new List<byte[]>();
            var sizes = new List<int>();

            foreach (int s in dib) { frames.Add(MakeDib(src, s)); sizes.Add(s); }
            foreach (int s in png) { frames.Add(MakePng(src, s)); sizes.Add(s); }

            using (var fs = new FileStream(outIco, FileMode.Create))
            {
                WriteU16(fs, 0); WriteU16(fs, 1); WriteU16(fs, (ushort)frames.Count);
                int offset = 6 + 16 * frames.Count;
                for (int i = 0; i < frames.Count; i++)
                {
                    int s = sizes[i];
                    fs.WriteByte((byte)(s >= 256 ? 0 : s));
                    fs.WriteByte((byte)(s >= 256 ? 0 : s));
                    fs.WriteByte(0); fs.WriteByte(0);
                    WriteU16(fs, 1); WriteU16(fs, 32);
                    WriteU32(fs, (uint)frames[i].Length);
                    WriteU32(fs, (uint)offset);
                    offset += frames[i].Length;
                }
                foreach (var f in frames) fs.Write(f, 0, f.Length);
            }
        }
    }

    static Bitmap Resize(Image src, int s)
    {
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, s, s));
        }
        return bmp;
    }

    static byte[] MakePng(Image src, int s)
    {
        using (var bmp = Resize(src, s))
        using (var ms = new MemoryStream())
        {
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
    }

    static byte[] MakeDib(Image src, int s)
    {
        byte[] pixels;
        int stride;
        using (var bmp = Resize(src, s))
        {
            var data = bmp.LockBits(new Rectangle(0, 0, s, s), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            stride = data.Stride;
            pixels = new byte[stride * s];
            for (int y = 0; y < s; y++)
                System.Runtime.InteropServices.Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + y * stride), pixels, y * stride, stride);
            bmp.UnlockBits(data);
        }

        var maskStride = ((s + 31) / 32) * 4;
        var ms = new MemoryStream();
        WriteU32(ms, 40);
        WriteU32(ms, (uint)s);
        WriteU32(ms, (uint)(s * 2));
        WriteU16(ms, 1); WriteU16(ms, 32);
        WriteU32(ms, 0);
        WriteU32(ms, (uint)(s * s * 4 + maskStride * s));
        WriteU32(ms, 0); WriteU32(ms, 0);
        WriteU32(ms, 0); WriteU32(ms, 0);

        for (int y = s - 1; y >= 0; y--)
        {
            int o = y * stride;
            for (int x = 0; x < s; x++)
            {
                ms.WriteByte(pixels[o + x * 4 + 0]);
                ms.WriteByte(pixels[o + x * 4 + 1]);
                ms.WriteByte(pixels[o + x * 4 + 2]);
                ms.WriteByte(pixels[o + x * 4 + 3]);
            }
        }
        var zero = new byte[maskStride * s];
        ms.Write(zero, 0, zero.Length);
        return ms.ToArray();
    }

    static void WriteU16(Stream s, ushort v) { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); }
    static void WriteU32(Stream s, uint v) { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 24)); }
}
'@
Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing

$p = Split-Path $PSScriptRoot -Parent
$png = Join-Path $PSScriptRoot 'app-icon.png'
$ico = Join-Path $p 'src\App\app.ico'
if (-not (Test-Path $png)) { throw '缺少 assets\app-icon.png（1536x1536 透明 PNG）' }
[IconBuilder]::Build($png, $ico)
Write-Host ('已生成 ' + $ico)
