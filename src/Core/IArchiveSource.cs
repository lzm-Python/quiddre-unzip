using System.IO;

namespace Quiddre.Core;

public interface IArchiveSource : IDisposable
{
    string FormatName { get; }
    List<ArchiveItem> Items { get; }
    void Extract(string destDir, ISet<string>? selected, IProgress<ProgressInfo>? progress, CancellationToken ct);
    byte[] ReadEntry(string entryPath);
}
