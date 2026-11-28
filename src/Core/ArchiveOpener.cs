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
                return ArchiveSession.Open(path, password, legacy);

            case ReaderKind.Mpq:
                return Formats.Mpq.MpqSource.Open(path);

            case ReaderKind.Zoo:
                return Formats.Zoo.ZooSource.Open(path);

            case ReaderKind.Vmdk:
            case ReaderKind.Qcow2:
                throw new InvalidOperationException("虚拟磁盘浏览正在开发，1.1 版本加入。");

            case ReaderKind.SevenZip:
                return Formats.External.SevenZipSource.Open(path);

            default:
                throw new InvalidOperationException("不支持的格式：" + fmt.Name);
        }
    }
}
