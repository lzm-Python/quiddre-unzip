using System.IO;

namespace Quiddre.Core;

public interface IArchiveSource : IDisposable
{
    string FormatName { get; }
    List<ArchiveItem> Items { get; }

    /// <summary>解压。单个条目出错只记进报告，不中断整体。</summary>
    ExtractReport Extract(string destDir, ISet<string>? selected, IProgress<ProgressInfo>? progress, CancellationToken ct);

    byte[] ReadEntry(string entryPath);
}
