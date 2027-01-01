using System.IO;

namespace Quiddre.Core;

public enum ReaderKind
{
    Sharp,      // 内置 SharpCompress 引擎
    SevenZip,   // 调用随包 7z.exe
    Mpq,        // 自研 MPQ 读取
    Zoo,        // 自研 ZOO 读取
    QuP,        // 自研 QUP 读取
    Vmdk,       // 自研 VMDK 读取
    Qcow2,      // 自研 QCOW2 读取
    Brotli,     // 自研 Brotli 单文件流
    Lzop,       // 自研 lzop（LZO1X）
    GodotPck,   // 自研 Godot .pck 资源包
    Xp3,        // 自研 KiriKiri .xp3 资源包
    Psarc,      // 自研 索尼 PSARC 归档
    Cpk,        // 自研 CriWare CPK 资源包
    UnrealPak,  // 自研 UE .pak 资源包
    UnityBundle,// 自研 Unity AssetBundle
    StuffIt,    // .sit/.sitx：只做识别，解压要版权库，这个版本不做
    UnityWeb,   // .unityweb：剥 gzip/brotli 外壳
    Unsupported
}

public sealed record FormatInfo(string Name, ReaderKind Kind, params string[] Exts);

public static class FormatDb
{
    public static readonly FormatInfo[] All =
    {
        new("ZIP 压缩包",        ReaderKind.Sharp,    ".zip"),
        new("QUP 压缩包",        ReaderKind.QuP,      ".qup"),
        new("7Z 压缩包",         ReaderKind.SevenZip, ".7z"),
        new("RAR 压缩包",        ReaderKind.Sharp,    ".rar"),
        new("TAR 归档",          ReaderKind.Sharp,    ".tar"),
        new("GZIP 压缩",         ReaderKind.Sharp,    ".gz", ".tgz"),
        new("BZIP2 压缩",        ReaderKind.Sharp,    ".bz2", ".tbz", ".tbz2"),
        new("XZ 压缩",           ReaderKind.SevenZip, ".xz", ".txz"),
        new("LZMA 单文件",       ReaderKind.SevenZip, ".lzma"),
        new("LZIP 压缩",         ReaderKind.Sharp,    ".lz"),
        new("COMPRESS 压缩",     ReaderKind.SevenZip, ".z", ".taz"),
        new("BROTLI 压缩",       ReaderKind.Brotli,   ".br"),
        new("LZOP 压缩",         ReaderKind.Lzop,     ".lzo", ".lzop", ".tzo"),
        new("Godot 资源包",      ReaderKind.GodotPck, ".pck"),
        new("KiriKiri XP3 资源包", ReaderKind.Xp3,    ".xp3"),
        new("PSARC 归档",        ReaderKind.Psarc,   ".psarc"),
        new("CriWare CPK 资源包", ReaderKind.Cpk,   ".cpk"),
        new("Unity 资源包",      ReaderKind.UnityBundle, ".unity3d"),
        new("Unity WebGL 数据",  ReaderKind.UnityWeb,   ".unityweb"),
        new("ZSTD 压缩",         ReaderKind.Sharp,    ".zst", ".tzst"),
        new("LZ4 压缩",          ReaderKind.Sharp,    ".lz4"),
        new("CPIO 归档",         ReaderKind.Sharp,    ".cpio"),
        new("AR 静态库",         ReaderKind.Sharp,    ".ar"),
        new("ARJ 归档",          ReaderKind.SevenZip, ".arj"),
        new("LHA/LZH 归档",      ReaderKind.SevenZip, ".lha", ".lzh"),
        new("ARC 归档",          ReaderKind.Sharp,    ".arc"),
        new("ZOO 归档",          ReaderKind.Zoo,      ".zoo"),
        new("MPQ 暴雪归档",      ReaderKind.Mpq,      ".mpq", ".w3x", ".w3m", ".sc2map"),
        new("VMDK 虚拟磁盘",     ReaderKind.Vmdk,     ".vmdk"),
        new("QCOW2 虚拟磁盘",    ReaderKind.Qcow2,    ".qcow2", ".qcow"),        new("ISO 光盘镜像",      ReaderKind.SevenZip, ".iso"),
        new("UDF 光盘镜像",      ReaderKind.SevenZip, ".udf"),
        new("CAB 微软压缩包",    ReaderKind.SevenZip, ".cab"),
        new("MSI 安装包",        ReaderKind.SevenZip, ".msi"),
        new("StuffIt 压缩（只识别）", ReaderKind.StuffIt, ".sit", ".sitx"),
        new("NSIS 安装包",       ReaderKind.SevenZip, ".exe.nsis"),
        new("CHM 帮助文档",      ReaderKind.SevenZip, ".chm"),
        new("WIM 映像",          ReaderKind.SevenZip, ".wim"),
        new("ESD 映像",          ReaderKind.SevenZip, ".esd"),
        new("SWM 分卷映像",      ReaderKind.SevenZip, ".swm"),
        new("DMG 苹果镜像",      ReaderKind.SevenZip, ".dmg"),
        new("VHD 虚拟磁盘",      ReaderKind.SevenZip, ".vhd"),
        new("VHDX 虚拟磁盘",     ReaderKind.SevenZip, ".vhdx"),
        new("SquashFS 镜像",     ReaderKind.SevenZip, ".squashfs", ".sqfs"),
        new("CramFS 镜像",       ReaderKind.SevenZip, ".cramfs"),
        new("RPM 包",            ReaderKind.SevenZip, ".rpm"),
        new("DEB 包",            ReaderKind.SevenZip, ".deb"),
        new("XAR 归档",          ReaderKind.SevenZip, ".xar", ".pkg"),
        new("WARC 网页归档",     ReaderKind.SevenZip, ".warc"),
        new("MTREE 清单",        ReaderKind.SevenZip, ".mtree"),
        new("ELF 可执行文件",    ReaderKind.SevenZip, ".elf", ".so"),
        new("Mach-O 可执行文件", ReaderKind.SevenZip, ".macho", ".dylib"),
        new("PE 可执行文件",     ReaderKind.SevenZip, ".dll", ".sys"),
        new("FAT 分区镜像",      ReaderKind.SevenZip, ".img.fat"),
        new("NTFS 分区镜像",     ReaderKind.SevenZip, ".img.ntfs"),
        new("EXT 分区镜像",      ReaderKind.SevenZip, ".img.ext"),
        new("HFS+ 分区镜像",     ReaderKind.SevenZip, ".img.hfs"),
        new("APFS 分区镜像",     ReaderKind.SevenZip, ".img.apfs"),
        new("MBR 分区表",        ReaderKind.SevenZip, ".mbr"),
        new("GPT 分区表",        ReaderKind.SevenZip, ".gpt"),
        new("APM 分区表",        ReaderKind.SevenZip, ".apm"),
        new("APK 安卓安装包",    ReaderKind.Sharp,    ".apk"),
        new("JAR 归档",          ReaderKind.Sharp,    ".jar", ".war", ".ear"),
        new("IPA 苹果安装包",    ReaderKind.Sharp,    ".ipa"),
        new("XAPK 安卓合集",     ReaderKind.Sharp,    ".xapk", ".apks", ".apkm"),
        new("AAB 安卓应用包",    ReaderKind.Sharp,    ".aab"),
        new("OBB 安卓数据包",    ReaderKind.Sharp,    ".obb"),
        new("IPSW iOS 固件",     ReaderKind.Sharp,    ".ipsw"),
        new("MSIX 应用包",       ReaderKind.Sharp,    ".msix", ".appx", ".msixbundle", ".appxbundle"),
        new("XPI 火狐扩展",      ReaderKind.Sharp,    ".xpi"),
        new("Minecraft 基岩包",  ReaderKind.Sharp,    ".mcpack", ".mcworld", ".mcaddon"),
        new("Anki 卡片包",       ReaderKind.Sharp,    ".apkg"),
        new("iWork 文档包",      ReaderKind.Sharp,    ".pages", ".numbers", ".key"),
        new("Office 文档包",     ReaderKind.Sharp,    ".docx", ".xlsx", ".pptx"),
        new("OpenDocument 包",   ReaderKind.Sharp,    ".odt", ".ods", ".odp"),
        new("EPUB 电子书",       ReaderKind.Sharp,    ".epub"),
        new("CBZ 漫画包",        ReaderKind.Sharp,    ".cbz", ".cbr"),
        new("NUPKG 包",          ReaderKind.Sharp,    ".nupkg"),
        new("VSIX 扩展包",       ReaderKind.Sharp,    ".vsix"),
        new("WHL 轮子包",        ReaderKind.Sharp,    ".whl"),
        new("CRX 浏览器扩展",    ReaderKind.Sharp,    ".crx"),
    };

    public static IEnumerable<string> ReadableExts() => All.SelectMany(f => f.Exts);

    public static FormatInfo? ByExt(string path)
    {
        // 分卷（.001 / .r00 / .z01 / .part2.rar）先认，别让后面的扩展名规则抢走
        if (Formats.Volumes.VolumeResolver.IsVolume(path))
            return new FormatInfo(Formats.Volumes.VolumeResolver.Describe(path), ReaderKind.SevenZip, ".001");

        string lower = path.ToLowerInvariant();
        // 双后缀优先（.img.ntfs 之类）
        foreach (var f in All)
            foreach (var e in f.Exts)
                if (e.Count(c => c == '.') >= 2 && lower.EndsWith(e)) return f;

        string ext = Path.GetExtension(lower);
        foreach (var f in All)
            foreach (var e in f.Exts)
                if (e.Equals(ext, StringComparison.OrdinalIgnoreCase)) return f;
        return null;
    }

    public static FormatInfo? ByMagic(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[512];
            int n = fs.Read(buf, 0, buf.Length);
            if (n < 4) return null;

            if (buf[0] == 0x50 && buf[1] == 0x4B && buf[2] == 0x03 && buf[3] == 0x04) return Find("ZIP 压缩包");
            if (buf[0] == 0x51 && buf[1] == 0x55 && buf[2] == 0x50 && buf[3] == 0x31) return Find("QUP 压缩包");
            if (buf[0] == 0x37 && buf[1] == 0x7A && buf[2] == 0xBC && buf[3] == 0xAF) return Find("7Z 压缩包");
            if (buf[0] == 0x52 && buf[1] == 0x61 && buf[2] == 0x72 && buf[3] == 0x21) return Find("RAR 压缩包");
            if (buf[0] == 0x1F && buf[1] == 0x8B) return Find("GZIP 压缩");
            if (buf[0] == 0x42 && buf[1] == 0x5A && buf[2] == 0x68) return Find("BZIP2 压缩");
            if (buf[0] == 0xFD && buf[1] == 0x37 && buf[2] == 0x7A && buf[3] == 0x58) return Find("XZ 压缩");
            if (buf[0] == 0x28 && buf[1] == 0xB5 && buf[2] == 0x2F && buf[3] == 0xFD) return Find("ZSTD 压缩");
            if (buf[0] == 0x1F && buf[1] == 0x9D) return Find("COMPRESS 压缩");
            if (buf[0] == 0x04 && buf[1] == 0x22 && buf[2] == 0x4D && buf[3] == 0x18) return Find("LZ4 压缩");
            if (buf[0] == 0x47 && buf[1] == 0x44 && buf[2] == 0x50 && buf[3] == 0x43) return Find("Godot 资源包");
            if (buf[0] == (byte)'U' && buf[1] == (byte)'n' && buf[2] == (byte)'i' && buf[3] == (byte)'t' &&
                buf[4] == (byte)'y' && buf[5] == (byte)'F' && buf[6] == (byte)'S') return Find("Unity 资源包");
            if (buf[0] == 0x4D && buf[1] == 0x53 && buf[2] == 0x43 && buf[3] == 0x46) return Find("CAB 微软压缩包");
            if (buf[0] == 0x4D && buf[1] == 0x53 && buf[2] == 0x57 && buf[3] == 0x49) return Find("WIM 映像");
            if (buf[0] == 0x4D && buf[1] == 0x50 && buf[2] == 0x51 && buf[3] == 0x1A) return Find("MPQ 暴雪归档");
            if (buf[0] == 0x5A && buf[1] == 0x4F && buf[2] == 0x4F && buf[3] == 0x20) return Find("ZOO 归档");
            if (buf[0] == 0x51 && buf[1] == 0x46 && buf[2] == 0x49 && buf[3] == 0xFB) return Find("QCOW2 虚拟磁盘");
            if (buf[0] == 0x4B && buf[1] == 0x44 && buf[2] == 0x4D && buf[3] == 0x56) return Find("VMDK 虚拟磁盘");
            if (buf[0] == 0xD0 && buf[1] == 0xCF && buf[2] == 0x11 && buf[3] == 0xE0) return Find("MSI 安装包");
            if (buf[0] == (byte)'S' && buf[1] == (byte)'I' && buf[2] == (byte)'T' && buf[3] == (byte)'!') return Find("StuffIt 压缩（只识别）");
            if (buf[0] == (byte)'S' && buf[1] == (byte)'t' && buf[2] == (byte)'u' && buf[3] == (byte)'f') return Find("StuffIt 压缩（只识别）");

            if (n > 262 && buf[257] == 'u' && buf[258] == 's' && buf[259] == 't' && buf[260] == 'a' && buf[261] == 'r')
                return Find("TAR 归档");

            // ISO 在偏移 32769 处有 CD001，需要单独读
            if (fs.Length > 32774)
            {
                fs.Seek(32769, SeekOrigin.Begin);
                var b = new byte[5];
                fs.Read(b, 0, 5);
                if (b[0] == 'C' && b[1] == 'D' && b[2] == '0' && b[3] == '0' && b[4] == '1')
                    return Find("ISO 光盘镜像");
            }
        }
        catch { }
        return null;
    }

    private static FormatInfo? Find(string name) => All.FirstOrDefault(f => f.Name == name);

    public static FormatInfo Resolve(string path)
    {
        // .unityweb 外壳是 gzip/brotli，光看魔数会跟 GZIP 撞车，先认扩展名
        if (path.EndsWith(".unityweb", StringComparison.OrdinalIgnoreCase))
            return new FormatInfo("Unity WebGL 数据", ReaderKind.UnityWeb, ".unityweb");

        // UE 的 .pak 没有文件头魔数，魔数在文件尾，得单独探一下
        if (path.EndsWith(".pak", StringComparison.OrdinalIgnoreCase) &&
            Formats.Unreal.UnrealPakSource.Probe(path) != null)
            return new FormatInfo("UE Pak 资源包", ReaderKind.UnrealPak, ".pak");

        // 自解压包：PE 外壳包着压缩流，靠扫签名认
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            var sfx = Formats.External.SfxProbe.Probe(path);
            if (sfx != null) return new FormatInfo(sfx, ReaderKind.SevenZip, ".exe");
        }

        var magic = ByMagic(path);
        var ext = ByExt(path);
        // ZIP 家族：魔数只能看出是 zip，具体是 aab / ipsw / msix 还得看扩展名
        if (ext != null && magic != null && magic.Name == "ZIP 压缩包" && ext.Kind == ReaderKind.Sharp)
            return ext;
        return magic ?? ext ?? new FormatInfo("未知格式", ReaderKind.Unsupported);
    }
}






