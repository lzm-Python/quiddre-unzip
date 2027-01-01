using System.Diagnostics;
using System.IO;
using System.Text;

namespace Quiddre.Core.Formats.External;

/// <summary>
/// 用随包的 7z.exe 写包。写入侧走它，是为了三件内置引擎做不到的事：
/// 分卷（-v）、AES 加密（-p / -mem=AES256）、7z 格式本身。
///
/// 空目录、时间、中文名都由 7z 自己处理，这里只负责把参数拼对、把进度读出来。
/// </summary>
public static class SevenZipCreate
{
    /// <summary>
    /// 返回真正生成的那个文件（分卷时是 .001 那一卷）。
    /// </summary>
    public static string Create(IReadOnlyList<(string FullPath, string Relative, bool IsDir)> items,
                                string outFile, string type, int level, string? password,
                                bool encryptNames, long volumeBytes,
                                IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        string? exe = SevenZipSource.FindEngine();
        if (exe == null)
            throw new InvalidOperationException("写这个包要用随包的 7-Zip 内核（" +
                SevenZipSource.EngineFileName + "），现在没找到。把 tools 文件夹和程序放在一起就行。");

        string? baseDir = CommonBase(items);
        if (baseDir == null)
            throw new InvalidOperationException("分卷和加密要用 7z 内核写，它要求所有内容在同一个文件夹下（不能跨盘）。可以先建一个文件夹，把它们放进去再压。");

        var args = new List<string>
        {
            "a",
            "-t" + type,
            "-mx=" + LevelToMx(level),
            "-bsp1", "-bso0", "-sccUTF-8", "-y"
        };
        // 固实压缩是 7z 独有的，zip 带上 -ms=on 会直接报"参数错误"
        if (type == "7z") args.Add("-ms=on");
        // 没密码就不传 -p：空的 -p 会让 7z 停下来问密码，进程会被打断
        if (password != null) args.Add("-p" + password);
        if (type == "7z" && password != null)
        {
            // 7z 的头加密：连文件名一起锁上，不给密码连条目名都看不到
            args.Add(encryptNames ? "-mhe=on" : "-mhe=off");
            args.Add("-m0=lzma2");
        }
        if (type == "zip" && password != null)
            args.Add("-mem=AES256");
        if (volumeBytes > 0)
            args.Add("-v" + volumeBytes + "b");

        args.Add(outFile);
        foreach (var it in items)
            if (!it.IsDir) args.Add(it.Relative);
        // 目录单独补一遍：空目录 7z 只在显式给出时才建
        foreach (var it in items)
            if (it.IsDir) args.Add(it.Relative);

        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = baseDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        var err = new StringBuilder();
        int last = 0;

        using var p = new Process { StartInfo = psi };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (err) err.AppendLine(e.Data);
            int pct = ParsePercent(e.Data);
            if (pct >= 0 && pct != last)
            {
                last = pct;
                progress?.Report(new ProgressInfo
                {
                    Current = "压缩中",
                    Phase = "压缩",
                    Percent = Math.Clamp(pct, 0, 99)
                });
            }
        };
        p.OutputDataReceived += (_, _) => { };

        p.Start();
        try { p.StandardInput.Close(); } catch { }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        while (!p.WaitForExit(200))
        {
            if (ct.IsCancellationRequested)
            {
                try { p.Kill(true); } catch { }
                CleanPartial(outFile);
                throw new OperationCanceledException();
            }
        }
        p.WaitForExit();

        string text = err.ToString();
        if (p.ExitCode != 0 || text.Contains("ERROR:", StringComparison.OrdinalIgnoreCase))
        {
            CleanPartial(outFile);
            throw new InvalidOperationException("压缩失败：" + FirstError(text));
        }

        progress?.Report(new ProgressInfo { Current = "完成", Phase = "压缩", Percent = 100 });

        if (volumeBytes > 0)
        {
            string first = outFile + ".001";
            if (!File.Exists(first))
            {
                // 有些情况下 7z 会把整个包写进一个卷（内容比卷大不到），依然要给出真实文件名
                if (File.Exists(outFile)) return outFile;
                throw new InvalidOperationException("压缩完成但没找到分卷文件：" + Path.GetFileName(first));
            }
            return first;
        }
        return outFile;
    }

    /// <summary>所有条目共用同一个根目录时返回它，跨盘或跨目录返回 null。</summary>
    private static string? CommonBase(IReadOnlyList<(string FullPath, string Relative, bool IsDir)> items)
    {
        string? baseDir = null;
        foreach (var it in items)
        {
            string rel = it.Relative.Replace('/', Path.DirectorySeparatorChar);
            if (!it.FullPath.EndsWith(rel, StringComparison.OrdinalIgnoreCase)) return null;
            string b = it.FullPath[..^rel.Length].TrimEnd(Path.DirectorySeparatorChar);
            if (b.Length == 0) return null;
            if (baseDir == null) baseDir = b;
            else if (!string.Equals(baseDir, b, StringComparison.OrdinalIgnoreCase)) return null;
        }
        return baseDir;
    }

    private static int LevelToMx(int level) => level switch { 0 => 0, 1 => 1, 2 => 5, _ => 9 };

    private static void CleanPartial(string outFile)
    {
        try { if (File.Exists(outFile)) File.Delete(outFile); } catch { }
        try
        {
            string? dir = Path.GetDirectoryName(outFile);
            if (dir == null) return;
            foreach (var f in Directory.EnumerateFiles(dir, Path.GetFileName(outFile) + ".*"))
                try { File.Delete(f); } catch { }
        }
        catch { }
    }

    private static int ParsePercent(string line)
    {
        int i = line.IndexOf('%');
        if (i <= 0) return -1;
        int start = i - 1;
        while (start >= 0 && char.IsDigit(line[start])) start--;
        if (start == i - 1) return -1;
        return int.TryParse(line.AsSpan(start + 1, i - start - 1), out var v) ? v : -1;
    }

    private static string FirstError(string text)
    {
        foreach (var line in text.Split('\n'))
            if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || line.Contains("Cannot", StringComparison.OrdinalIgnoreCase))
                return line.Trim();
        return "未知错误";
    }
}
