using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Quiddre.Core;

namespace Quiddre.Regress;

/// <summary>
/// 回归跑分：把 testdata 里的每个样本都开一遍、解一遍、算 MD5，结果写成一份 JSON。
///
/// 用法：
///   Quiddre.Regress &lt;样本目录&gt; --out 结果.json           跑一遍，输出结果
///   Quiddre.Regress &lt;样本目录&gt; --out 结果.json --baseline 基线.json   跑一遍并跟基线比
///
/// 比的是「识别到的格式名 / 条目清单（名字+大小+MD5）」和「失败时记的错因」。
/// 任何一项变化都会列出来，返回码 1。这样改读取路径以后，一条命令就知道有没有砍到别的格式。
/// </summary>
internal static class Program
{
    private static readonly string[] SkipExts = { ".txt", ".json", ".md", ".cs", ".ps1", ".png", ".jpg" };

    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("用法: Quiddre.Regress <样本目录> --out <结果.json> [--baseline <基线.json>]");
            return 2;
        }

        string root = Path.GetFullPath(args[0]);
        string? outPath = null, baselinePath = null;
        for (int i = 1; i < args.Length - 1; i++)
        {
            if (args[i] == "--out") outPath = args[i + 1];
            else if (args[i] == "--baseline") baselinePath = args[i + 1];
        }
        outPath ??= Path.Combine(Environment.CurrentDirectory, "regress-result.json");

        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                             .Where(f => !SkipExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                             .OrderBy(f => Path.GetRelativePath(root, f).Replace('\\', '/'), StringComparer.Ordinal)
                             .ToList();

        Console.WriteLine($"样本 {files.Count} 个，目录 {root}");

        var results = new List<CaseResult>();
        foreach (var f in files)
        {
            string rel = Path.GetRelativePath(root, f).Replace('\\', '/');
            var r = RunOne(f, rel);
            results.Add(r);
            string mark = r.Error == null ? "ok  " : "FAIL";
            Console.WriteLine($"{mark} {rel}   {r.Format}   条目 {r.Items.Count}" +
                              (r.Error != null ? "   错因：" + r.Error : ""));
        }

        var doc = new ResultDoc { Entries = results };
        var json = JsonSerializer.Serialize(doc, JsonOpts);
        File.WriteAllText(outPath, json, new UTF8Encoding(false));
        Console.WriteLine($"结果已写到 {outPath}");

        if (baselinePath == null || !File.Exists(baselinePath))
        {
            if (baselinePath != null) Console.WriteLine("没有基线文件，这次结果可以直接当基线用。");
            return 0;
        }

        var baseline = JsonSerializer.Deserialize<ResultDoc>(File.ReadAllText(baselinePath), JsonOpts);
        int problems = Compare(baseline?.Entries ?? new List<CaseResult>(), results);
        return problems == 0 ? 0 : 1;
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static CaseResult RunOne(string fullPath, string rel)
    {
        var r = new CaseResult { File = rel };
        string temp = Path.Combine(Path.GetTempPath(), "QuiddreRegress", Guid.NewGuid().ToString("N"));
        IArchiveSource? src = null;
        try
        {
            var fmt = FormatDb.Resolve(fullPath);
            r.Format = fmt.Name;

            // 用界面真实走的那条链（带兜底），回归才有意义
            src = ArchiveOpener.OpenSmart(fullPath);
            foreach (var it in src.Items.Where(i => !i.IsDirectory))
                r.Items.Add(new ItemResult { Path = it.Path, Size = it.Size });

            Directory.CreateDirectory(temp);
            var rep = src.Extract(temp, null, null, CancellationToken.None);
            foreach (var it in r.Items)
                it.Md5 = Md5Of(Path.Combine(temp, it.Path.Replace('/', Path.DirectorySeparatorChar)));

            r.Failed = rep.Failed;
        }
        catch (Exception ex)
        {
            r.Error = Shorten(ex.Message);
        }
        finally
        {
            src?.Dispose();
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
        }
        return r;
    }

    private static string? Md5Of(string path)
    {
        try
        {
            if (!File.Exists(path)) return "missing";
            using var fs = File.OpenRead(path);
            return Convert.ToHexString(MD5.HashData(fs));
        }
        catch (Exception ex) { return "?" + Shorten(ex.Message); }
    }

    private static string Shorten(string s)
    {
        s = s.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return s.Length > 160 ? s[..160] : s;
    }

    private static int Compare(List<CaseResult> baseline, List<CaseResult> now)
    {
        int problems = 0;
        var b = baseline.ToDictionary(x => x.File, x => x);
        var n = now.ToDictionary(x => x.File, x => x);

        foreach (var file in b.Keys.Union(n.Keys).OrderBy(x => x, StringComparer.Ordinal))
        {
            bool inB = b.TryGetValue(file, out var before);
            bool inN = n.TryGetValue(file, out var after);
            if (!inB) { Console.WriteLine($"新增 {file}"); problems++; continue; }
            if (!inN) { Console.WriteLine($"少了 {file}"); problems++; continue; }

            if (before!.Error != after!.Error)
            {
                Console.WriteLine($"错因变了 {file}\n   之前：{before.Error ?? "(无)"}\n   现在：{after.Error ?? "(无)"}");
                problems++;
                continue;
            }
            if (before.Format != after.Format)
            {
                Console.WriteLine($"格式名变了 {file}：{before.Format} -> {after.Format}");
                problems++;
            }
            if (before.Items.Count != after.Items.Count)
            {
                Console.WriteLine($"条目数变了 {file}：{before.Items.Count} -> {after.Items.Count}");
                problems++;
                continue;
            }
            for (int i = 0; i < before.Items.Count; i++)
            {
                var x = before.Items[i];
                var y = after.Items[i];
                if (x.Path != y.Path || x.Size != y.Size || x.Md5 != y.Md5)
                {
                    Console.WriteLine($"内容变了 {file}：{x.Path} ({x.Size}/{x.Md5}) -> {y.Path} ({y.Size}/{y.Md5})");
                    problems++;
                }
            }
        }

        Console.WriteLine(problems == 0 ? "全部与基线一致。" : $"共 {problems} 处与基线不一致。");
        return problems;
    }
}

internal sealed class ResultDoc
{
    public List<CaseResult> Entries { get; set; } = new();
}

internal sealed class CaseResult
{
    public string File { get; set; } = "";
    public string Format { get; set; } = "";
    public List<ItemResult> Items { get; set; } = new();
    public int Failed { get; set; }
    public string? Error { get; set; }
}

internal sealed class ItemResult
{
    public string Path { get; set; } = "";
    public long Size { get; set; }
    public string? Md5 { get; set; }
}
