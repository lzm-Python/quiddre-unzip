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

            case ReaderKind.Vmdk:
            case ReaderKind.Qcow2:
            case ReaderKind.SevenZip:
                return Formats.External.SevenZipSource.Open(path);

            default:
                throw new InvalidOperationException("不支持的格式：" + fmt.Name);
        }
    }
}
