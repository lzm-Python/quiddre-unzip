namespace Quiddre.Core;

public sealed class ArchiveItem
{
    public string Path = "";
    public bool IsDirectory;
    public long Size;
    public DateTime? Modified;
    public bool Encrypted;
    public override string ToString() => Path;
}

public sealed class ProgressInfo
{
    public string Current = "";
    public int Percent;
    public long DoneBytes;
    public long TotalBytes;
    public string Phase = "解压";
}
