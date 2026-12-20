using System.IO;
using System.Text;

namespace Quiddre.Core;

public static class ArchiveOpener
{
    public static IArchiveSource Open(string path, string? password = null, Encoding? legacy = null)
    {
        var fmt = FormatDb.Resolve(path);

        switch (fmt.Kind)
        {
            case ReaderKind.Sharp:
                if (path.EndsWith(".crx", StringComparison.OrdinalIgnoreCase))
                    return ArchiveSession.Open(path, password, legacy);
                return ArchiveSession.Open(path, password, legacy);

            case ReaderKind.Mpq:
                return Formats.Mpq.MpqSource.Open(path);

            case ReaderKind.Zoo:
                return Formats.Zoo.ZooSource.Open(path);

            case ReaderKind.QuP:
                return Formats.QuP.QuPSource.Open(path);

            case ReaderKind.Brotli:
                return Formats.Streams.BrotliSource.Open(path);

            case ReaderKind.Vmdk:
            case ReaderKind.Qcow2:
            case ReaderKind.SevenZip:
                // 7z.exe 找不到时退回内置引擎，别把格式直接判死
                if (Formats.External.SevenZipSource.FindEngine() != null)
                    return Formats.External.SevenZipSource.Open(path);
                return ArchiveSession.Open(path, password, legacy);

            default:
                throw new InvalidOperationException("不支持的格式：" + fmt.Name);
        }
    }
}
