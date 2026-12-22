using System.IO;
using System.Text;

namespace Quiddre.Core;

public static class ArchiveOpener
{
    public static IArchiveSource Open(string path, string? password = null, Encoding? legacy = null)
    {
        var fmt = FormatDb.Resolve(path);
        // 分卷：点到 .002 / .r01 / .z03 / .part2.rar 都先回到第一卷
        string target = Formats.Volumes.VolumeResolver.ToOpenable(path);

        switch (fmt.Kind)
        {
            case ReaderKind.Sharp:
                return ArchiveSession.Open(target, password, legacy);

            case ReaderKind.Mpq:
                return Formats.Mpq.MpqSource.Open(target);

            case ReaderKind.Zoo:
                return Formats.Zoo.ZooSource.Open(target);

            case ReaderKind.QuP:
                return Formats.QuP.QuPSource.Open(target);

            case ReaderKind.UnityWeb:
                return Formats.Unity.UnityWebSource.Open(target);

            case ReaderKind.UnityBundle:
                return Formats.Unity.UnityBundleSource.Open(target);

            case ReaderKind.UnrealPak:
                return Formats.Unreal.UnrealPakSource.Open(target, password);

            case ReaderKind.Psarc:
                return Formats.Psarc.PsarcSource.Open(target);

            case ReaderKind.Xp3:
                return Formats.Xp3.Xp3Source.Open(target);

            case ReaderKind.GodotPck:
                return Formats.Godot.GodotPckSource.Open(target);

            case ReaderKind.Brotli:
                return Formats.Streams.BrotliSource.Open(target);

            case ReaderKind.Lzop:
                return Formats.Streams.LzopSource.Open(target);

            case ReaderKind.Vmdk:
            case ReaderKind.Qcow2:
            case ReaderKind.SevenZip:
                // 7z.exe 找不到时退回内置引擎，别把格式直接判死
                if (Formats.External.SevenZipSource.FindEngine() != null)
                    return Formats.External.SevenZipSource.Open(target);
                return ArchiveSession.Open(target, password, legacy);

            case ReaderKind.StuffIt:
                throw new NotSupportedException(
                    "这是 Mac 上的 StuffIt 压缩（.sit/.sitx）。它的解码器有版权限制，这个版本能做到的是认出格式，" +
                    "解压需要另装 StuffIt Expander 或 The Unarchiver。");

            default:
                throw new InvalidOperationException("不支持的格式：" + fmt.Name);
        }
    }
}




