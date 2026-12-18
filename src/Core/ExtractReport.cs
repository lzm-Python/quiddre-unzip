namespace Quiddre.Core;

/// <summary>一次解压的结果。单个条目出错不再中断整体，全部记在这里。</summary>
public sealed class ExtractReport
{
    public int Ok;
    public int Directories;
    public int Failed;
    public bool Cancelled;
    public List<string> Errors { get; } = new();

    public void Fail(string name, string reason)
    {
        Failed++;
        if (Errors.Count < 2000) Errors.Add(name + "  ←  " + reason);
    }

    public string Summary()
    {
        if (Cancelled) return $"已取消，已解出 {Ok} 个文件";
        if (Failed == 0) return $"全部解出：{Ok} 个文件" + (Directories > 0 ? $"，{Directories} 个文件夹" : "");
        return $"解出 {Ok} 个文件，{Failed} 个没成功";
    }

    public string ErrorText(int max = 40)
    {
        var lines = Errors.Take(max).ToList();
        string s = string.Join("\r\n", lines);
        if (Errors.Count > max) s += $"\r\n…另有 {Errors.Count - max} 条";
        return s;
    }

    /// <summary>把失败清单写进目标目录，方便事后查。</summary>
    public string? WriteLog(string destDir)
    {
        if (Failed == 0) return null;
        try
        {
            string path = Path.Combine(destDir, "解压失败清单.txt");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("Quiddre Unzip 解压记录");
            sb.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(Summary());
            sb.AppendLine();
            foreach (var e in Errors) sb.AppendLine(e);
            File.WriteAllText(path, sb.ToString(), System.Text.Encoding.UTF8);
            return path;
        }
        catch { return null; }
    }
}
