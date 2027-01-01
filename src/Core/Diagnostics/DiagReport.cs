using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Quiddre.Core.Formats;
using Quiddre.Core.Formats.Volumes;

namespace Quiddre.Core.Diagnostics;

/// <summary>
/// 打不开的时候，把"我看到的、我试过的、它报的错"落成一份纯文本报告。
///
/// 目的是让人不必复述：报告里有文件大小、头尾字节、格式判定链、三跳兜底各跳的异常原文、
/// 7-Zip 内核和 Oodle 库的状态、同目录还有哪些分卷。用户把这份 txt 发回来，
/// 就能照着真实数据定位问题，不用猜。
///
/// 刻意不写的内容：压缩包里的文件内容、文件名清单、机器上无关的目录树。
/// </summary>
public static class DiagReport
{
    private const int HeadBytes = 64;

    /// <summary>
    /// 生成报告并返回文件的完整路径。只有三处都写不进去才抛异常（压缩包同目录 → 桌面 → 临时目录）。
    /// </summary>
    public static string Write(string? archivePath, Exception? error, string appVersion, string? extra = null)
    {
        string text = Build(archivePath, error, appVersion, extra);
        string name = FileNameFor(archivePath);

        var tried = new List<string>();
        foreach (var dir in TargetDirectories(archivePath))
        {
            try
            {
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, name);
                File.WriteAllText(path, text, new UTF8Encoding(true));
                return path;
            }
            catch (Exception ex) { tried.Add(dir + "（" + ex.GetType().Name + "）"); }
        }
        throw new IOException("报告没写成，试过这些位置：" + string.Join("、", tried));
    }

    private static IEnumerable<string> TargetDirectories(string? archivePath)
    {
        if (!string.IsNullOrEmpty(archivePath))
        {
            string? dir = null;
            try { dir = Path.GetDirectoryName(Path.GetFullPath(archivePath)); } catch { }
            if (!string.IsNullOrEmpty(dir)) yield return dir!;
        }

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (desktop.Length > 0) yield return desktop;

        yield return Path.GetTempPath();
    }

    private static string FileNameFor(string? archivePath)
    {
        string stem = "未命名";
        try
        {
            if (!string.IsNullOrEmpty(archivePath)) stem = Path.GetFileNameWithoutExtension(archivePath);
        }
        catch { }
        foreach (char c in Path.GetInvalidFileNameChars()) stem = stem.Replace(c, '_');
        if (stem.Length > 40) stem = stem[..40];
        return "Quiddre诊断-" + stem + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt";
    }

    private static string Build(string? archivePath, Exception? error, string appVersion, string? extra)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Quiddre Unzip 诊断报告");
        sb.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
        sb.AppendLine("程序版本：" + (appVersion.Length > 0 ? appVersion : "未知"));
        sb.AppendLine("系统：" + Environment.OSVersion.VersionString + " / " + (Environment.Is64BitProcess ? "64 位进程" : "32 位进程"));
        sb.AppendLine("运行时：" + Environment.Version);
        sb.AppendLine("程序目录：" + AppContext.BaseDirectory);
        sb.AppendLine("报告位置说明：压缩包所在目录优先，写不进去才落到桌面或临时目录。");
        sb.AppendLine();

        FileSection(sb, archivePath);
        FormatSection(sb, archivePath);
        VolumeSection(sb, archivePath);
        EngineSection(sb);
        OodleSection(sb, archivePath);
        ErrorSection(sb, error);
        ExtraSection(sb, extra);

        return sb.ToString();
    }

    private static void FileSection(StringBuilder sb, string? archivePath)
    {
        sb.AppendLine("[文件]");
        if (string.IsNullOrEmpty(archivePath))
        {
            sb.AppendLine("（没有指定文件）");
            sb.AppendLine();
            return;
        }

        try
        {
            var fi = new FileInfo(archivePath);
            sb.AppendLine("路径：" + fi.FullName);
            sb.AppendLine("存在：" + (fi.Exists ? "是" : "否"));
            if (!fi.Exists) { sb.AppendLine(); return; }

            sb.AppendLine("大小：" + fi.Length + " 字节（" + Human(fi.Length) + "）");
            sb.AppendLine("修改时间：" + fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("属性：" + fi.Attributes);
            sb.AppendLine("只读：" + fi.IsReadOnly + "　所在卷剩余空间：" + FreeSpace(fi.DirectoryName));
            sb.AppendLine("前 1 MB 的 SHA-256（文件更小就是全文）：" + HashHead(fi.FullName, 1024 * 1024));
            sb.AppendLine("开头 " + HeadBytes + " 字节：" + Hex(fi.FullName, 0, HeadBytes));
            sb.AppendLine("结尾 " + HeadBytes + " 字节：" + Hex(fi.FullName, Math.Max(0, fi.Length - HeadBytes), HeadBytes));

            string? alt = AlternateStreams(fi.FullName);
            if (alt != null) sb.AppendLine("附加数据流（下载标记等）：" + alt);
        }
        catch (Exception ex) { sb.AppendLine("（读文件信息出错：" + ex.GetType().Name + "：" + ex.Message + "）"); }
        sb.AppendLine();
    }

    private static void FormatSection(StringBuilder sb, string? archivePath)
    {
        sb.AppendLine("[格式判定]");
        if (string.IsNullOrEmpty(archivePath) || !File.Exists(archivePath))
        {
            sb.AppendLine("（跳过：文件不存在）");
            sb.AppendLine();
            return;
        }

        try
        {
            sb.AppendLine("扩展名：" + (Path.GetExtension(archivePath) is { Length: > 0 } e ? e : "（无）"));
            sb.AppendLine("按扩展名判定：" + Describe(FormatDb.ByExt(archivePath)));
            sb.AppendLine("按魔数判定：" + Describe(FormatDb.ByMagic(archivePath)));
            sb.AppendLine("最终判定：" + Describe(FormatDb.Resolve(archivePath)));

            if (archivePath.EndsWith(".pak", StringComparison.OrdinalIgnoreCase))
            {
                int? ver = Formats.Unreal.UnrealPakSource.Probe(archivePath);
                sb.AppendLine("UE Pak 版本探测：" + (ver?.ToString() ?? "探不到（找不到文件尾的 5A 6F 12 E1）"));
            }
        }
        catch (Exception ex) { sb.AppendLine("（格式判定出错：" + ex.GetType().Name + "：" + ex.Message + "）"); }
        sb.AppendLine();
    }

    private static string Describe(FormatInfo? f) =>
        f == null ? "认不出" : f.Name + "（" + f.Kind + "）";

    private static void VolumeSection(StringBuilder sb, string? archivePath)
    {
        sb.AppendLine("[分卷]");
        if (string.IsNullOrEmpty(archivePath) || !File.Exists(archivePath))
        {
            sb.AppendLine("（跳过）");
            sb.AppendLine();
            return;
        }

        try
        {
            string? first = VolumeResolver.FirstVolume(archivePath);
            sb.AppendLine("是分卷：" + (VolumeResolver.IsVolume(archivePath) ? "是" : "否"));
            if (first != null) sb.AppendLine("第一卷：" + first + "（" + (File.Exists(first) ? "在" : "不在") + "）");
            sb.AppendLine("会交给引擎打开的路径：" + VolumeResolver.ToOpenable(archivePath));

            string? missing = OpenDiagnosis.MissingNextVolume(VolumeResolver.ToOpenable(archivePath));
            sb.AppendLine("下一卷推断：" + (missing ?? "（不适用）"));

            // 同名前缀的兄弟文件：最多列 12 个，多于这个数只报个数
            string target = VolumeResolver.ToOpenable(archivePath);
            string dir = Path.GetDirectoryName(target) ?? "";
            string stem = Path.GetFileNameWithoutExtension(target);
            if (stem.Length > 0 && Directory.Exists(dir))
            {
                var sibs = Directory.GetFiles(dir)
                    .Where(f => Path.GetFileName(f).StartsWith(stem, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (sibs.Count > 0)
                {
                    sb.AppendLine("同名前缀的文件（" + sibs.Count + " 个）：");
                    foreach (var f in sibs.Take(12))
                        sb.AppendLine("  " + Path.GetFileName(f) + "　" + Human(new FileInfo(f).Length));
                    if (sibs.Count > 12) sb.AppendLine("  …另有 " + (sibs.Count - 12) + " 个");
                }
            }
        }
        catch (Exception ex) { sb.AppendLine("（分卷判断出错：" + ex.GetType().Name + "：" + ex.Message + "）"); }
        sb.AppendLine();
    }

    private static void EngineSection(StringBuilder sb)
    {
        sb.AppendLine("[引擎]");
        try
        {
            string? exe = Formats.External.SevenZipSource.FindEngine();
            if (exe == null)
                sb.AppendLine("7-Zip 内核：没找到（随包的 " +
                              Formats.External.SevenZipSource.EngineFileName + " 不在程序目录）");
            else
            {
                sb.AppendLine("7-Zip 内核：" + exe + "（" + Human(new FileInfo(exe).Length) + "）");
                sb.AppendLine("7-Zip 版本：" + SevenZipVersion(exe));
            }
        }
        catch (Exception ex) { sb.AppendLine("（引擎检查出错：" + ex.GetType().Name + "：" + ex.Message + "）"); }
        sb.AppendLine();
    }

    /// <summary>
    /// 版本从 exe 的资源信息里读，不启动它。
    /// 之前试过跑 `7z.exe` 取输出的第一行，它在没有控制台、stdout 被重定向的情况下会挂住不退，白等。
    /// </summary>
    private static string SevenZipVersion(string exe)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(exe);
            string s = v.ProductVersion ?? v.FileVersion ?? "";
            if (s.Length > 0) return s + (string.IsNullOrEmpty(v.CompanyName) ? "" : "（" + v.CompanyName + "）");
            return "（exe 里没有版本信息）";
        }
        catch (Exception ex) { return "（取版本失败：" + ex.GetType().Name + "）"; }
    }

    private static void OodleSection(StringBuilder sb, string? archivePath)
    {
        sb.AppendLine("[Oodle 解压库]");
        try
        {
            bool ok = Formats.Unreal.OodleDecoder.Available(archivePath);
            sb.AppendLine("状态：" + (ok ? "已加载" : "没找到"));
            if (ok) sb.AppendLine("路径：" + Formats.Unreal.OodleDecoder.Source);
            if (Formats.Unreal.OodleDecoder.Note.Length > 0)
                sb.AppendLine("说明：" + Formats.Unreal.OodleDecoder.Note);

            var searched = Formats.Unreal.OodleDecoder.LastSearch;
            if (searched.Count > 0)
            {
                sb.AppendLine("看过的位置（" + searched.Count + " 条）：");
                foreach (var s in searched.Take(20)) sb.AppendLine("  " + s);
                if (searched.Count > 20) sb.AppendLine("  …另有 " + (searched.Count - 20) + " 条");
            }

            string? saved = Settings.OodleDll;
            sb.AppendLine("手工指定过：" + (saved ?? "（没有）"));
        }
        catch (Exception ex) { sb.AppendLine("（Oodle 检查出错：" + ex.GetType().Name + "：" + ex.Message + "）"); }
        sb.AppendLine();
    }

    private static void ErrorSection(StringBuilder sb, Exception? error)
    {
        sb.AppendLine("[错误]");
        if (error == null)
        {
            sb.AppendLine("（没有异常：可能是用户手工导出的报告）");
        }
        else
        {
            sb.AppendLine("类型：" + error.GetType().FullName);
            if (error is ArchiveOpenException aoe)
            {
                sb.AppendLine("原因分类：" + aoe.Reason);
                if (!string.IsNullOrEmpty(aoe.Detail)) sb.AppendLine("详情：" + OneLine(aoe.Detail!));
            }
            sb.AppendLine("给用户看的话：");
            sb.AppendLine(Indent(error.Message));
            sb.AppendLine();
            sb.AppendLine("堆栈（前 25 行）：");
            sb.AppendLine(Indent(Head(error.StackTrace ?? "（无）", 25)));

            var inner = error.InnerException;
            int depth = 0;
            while (inner != null && depth++ < 4)
            {
                sb.AppendLine("内层 " + depth + "：" + inner.GetType().FullName + "：" + OneLine(inner.Message));
                inner = inner.InnerException;
            }
        }
        sb.AppendLine();

        if (error is ArchiveOpenException { Attempts.Count: > 0 } ao)
        {
            sb.AppendLine("[三跳尝试]");
            int i = 0;
            foreach (var a in ao.Attempts)
            {
                i++;
                sb.AppendLine(i + ". " + a.Stage + " → " + a.Error.GetType().Name + "：" + OneLine(a.Error.Message));
            }
            sb.AppendLine();
        }
    }

    private static void ExtraSection(StringBuilder sb, string? extra)
    {
        if (string.IsNullOrWhiteSpace(extra)) return;
        sb.AppendLine("[附注]");
        sb.AppendLine(extra!.Trim());
        sb.AppendLine();
    }

    // ---------- 小工具 ----------

    private static string OneLine(string s)
    {
        s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        return s.Length > 400 ? s[..400] + "…" : s;
    }

    private static string Indent(string s)
    {
        var lines = (s ?? "").Replace("\r\n", "\n").Split('\n');
        return string.Join("\n", lines.Select(l => "  " + l.TrimEnd()));
    }

    private static string Head(string s, int lines)
    {
        var all = s.Replace("\r\n", "\n").Split('\n');
        return string.Join("\n", all.Take(lines));
    }

    private static string Human(long n)
    {
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        double v = n;
        int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? n + " B" : v.ToString(v >= 100 ? "0" : "0.0") + " " + u[i];
    }

    private static string FreeSpace(string? dir)
    {
        try
        {
            if (string.IsNullOrEmpty(dir)) return "未知";
            var di = new DriveInfo(Path.GetPathRoot(dir)!);
            return Human(di.AvailableFreeSpace);
        }
        catch { return "未知"; }
    }

    private static string HashHead(string path, int bytes)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[(int)Math.Min(bytes, fs.Length)];
            int read = 0;
            while (read < buf.Length)
            {
                int n = fs.Read(buf, read, buf.Length - read);
                if (n <= 0) break;
                read += n;
            }
            return Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, read)));
        }
        catch (Exception ex) { return "（算不出：" + ex.GetType().Name + "）"; }
    }

    private static string Hex(string path, long offset, int count)
    {
        try
        {
            using var fs = File.OpenRead(path);
            if (offset > 0) fs.Seek(offset, SeekOrigin.Begin);
            var buf = new byte[Math.Min(count, Math.Max(0, fs.Length - offset))];
            int read = 0;
            while (read < buf.Length)
            {
                int n = fs.Read(buf, read, buf.Length - read);
                if (n <= 0) break;
                read += n;
            }
            if (read == 0) return "（空）";
            var sb = new StringBuilder();
            for (int i = 0; i < read; i++)
            {
                if (i % 16 == 0) sb.Append("\n    ");
                else sb.Append(' ');
                sb.Append(buf[i].ToString("X2"));
            }
            // 顺便给出可读形态，碰到 ASCII 就能直接看出是哪个格式
            var asc = new StringBuilder();
            for (int i = 0; i < Math.Min(read, 32); i++)
                asc.Append(buf[i] >= 32 && buf[i] < 127 ? (char)buf[i] : '.');
            return sb + "\n    可读：" + asc;
        }
        catch (Exception ex) { return "（读不出：" + ex.GetType().Name + "）"; }
    }

    private static string? AlternateStreams(string path)
    {
        // 下载来的文件常被 Windows 挂一个 Zone.Identifier 流，能看出"是从网上下的"
        try
        {
            using var fs = new FileStream(path + ":Zone.Identifier", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return "Zone.Identifier（有下载来源标记）";
        }
        catch { return null; }
    }
}
