using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Quiddre.Core;

/// <summary>
/// 几套解码都失败以后，把"到底为什么"翻成人话。
///
/// 只做能确证的判断：分卷缺卷（看同级目录里下一卷在不在）、zip 没有结尾目录（末尾 64 KB 里找不到 0x06054b50）、
/// 格式只认不解、缺 7z 内核。其余一律归到"损坏或格式太新"，并附上第一手错误原文，不硬编原因。
/// </summary>
public static class OpenDiagnosis
{
    public sealed record Attempt(string Stage, Exception Error);

    public static ArchiveOpenException Explain(string path, string? password, IReadOnlyList<Attempt> attempts)
    {
        var fmt = FormatDb.Resolve(path);
        string first = FirstMessage(attempts);
        string detail = $"识别为 {fmt.Name}；" + (first.Length > 0 ? first : "没有更多信息");

        // 分卷缺卷
        string? next = MissingNextVolume(path);
        if (next != null && LooksVolumeish(attempts, first))
        {
            return new ArchiveOpenException(OpenFailReason.MissingVolume,
                "这个包是分卷压缩，缺了下一卷：" + Path.GetFileName(next) + "\n\n" +
                "把同一组的分卷（" + string.Join("、", SiblingPattern(next)) + "）都放进同一个文件夹，" +
                "然后从任意一卷打开就行。\n\n详情：" + detail, detail, attempts);
        }

        // 文件像没下完
        if (LooksLikeTruncatedZip(path, attempts))
        {
            return new ArchiveOpenException(OpenFailReason.Truncated,
                "这个包像是没下完或者被截断了：文件末尾少了压缩包该有的目录结构。\n\n" +
                "重新下一遍通常就好了；如果是网盘预览下载的，改用「下载」按钮别用预览。\n\n详情：" + detail, detail, attempts);
        }

        // 只认不解
        if (fmt.Kind == ReaderKind.Unsupported || fmt.Kind == ReaderKind.StuffIt)
        {
            return new ArchiveOpenException(OpenFailReason.Unsupported,
                "这是 " + fmt.Name + "，这个版本只能认出来，还解不开。\n\n" +
                "要里面的东西，得用官方的解包工具先解开，再拿解出来的文件给我。\n\n详情：" + detail, detail, attempts);
        }

        // 缺 7z 内核（只有"找不到内核"才算，别把"7z 也读不了"混进来）
        // 内核名各平台不同（Windows 是 7z.exe，Linux 是 7zz），所以按"7-Zip 内核 + 没找到"两段来认
        if (attempts.Any(a => a.Error.Message.Contains("7-Zip 内核") &&
                              (a.Error.Message.Contains("没有找到") || a.Error.Message.Contains("没找到"))))
        {
            return new ArchiveOpenException(OpenFailReason.EngineMissing,
                "这个格式要用随包的 7-Zip 内核来解，但现在没找到 " +
                Formats.External.SevenZipSource.EngineFileName + "。\n\n" +
                "把 tools 文件夹和程序放在一起，或者重装一次就带回来了。\n\n详情：" + detail, detail, attempts);
        }

        // 三套都不认：损坏或太新
        bool allRejected = attempts.All(a =>
            a.Error is InvalidDataException || a.Error is InvalidOperationException ||
            a.Error is NotSupportedException || a.Error.Message.Contains("不可用") ||
            a.Error.Message.Contains("不支持") || a.Error.Message.Contains("无法") ||
            a.Error.Message.Contains("不是") || a.Error.Message.Contains("CRC") ||
            a.Error.Message.Contains("损坏"));

        if (allRejected)
        {
            return new ArchiveOpenException(OpenFailReason.Corrupt,
                "打不开：这个文件的内容坏了，或者被别的东西改过。\n\n" +
                "三套解码（专用解码、7-Zip 内核、通用解码）都读不出来。可以拿原始来源重新下一份。\n\n详情：" + detail, detail, attempts);
        }

        return new ArchiveOpenException(OpenFailReason.Unknown,
            "打不开：可能是很少见的压缩方式，或者文件在传输中坏了一点。\n\n" +
            "换个来源重新下一份；如果别的软件能打开，把那个软件的名字告诉我，我再对着它补。\n\n详情：" + detail, detail, attempts);
    }

    private static string FirstMessage(IReadOnlyList<Attempt> attempts)
    {
        foreach (var a in attempts)
        {
            string m = (a.Error.Message ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (m.Length == 0 || m == "PASSWORD") continue;
            if (m.Length > 120) m = m[..120] + "…";
            return a.Stage + "：" + m;
        }
        return "";
    }

    private static bool LooksVolumeish(IReadOnlyList<Attempt> attempts, string first)
    {
        string all = first + " " + string.Join(" ", attempts.Select(a => a.Error.Message));
        foreach (var kw in new[] { "volume", "Volume", "分卷", "Unexpected end", "unexpected end",
                                   "incomplete", "Incomplete", "Truncated", "truncated", "CRC" })
            if (all.Contains(kw)) return true;
        return false;
    }

    /// <summary>
    /// 按名字推断"下一卷叫什么"，只用于已经判定为分卷问题的场合。
    /// 支持 x.zip.001 / x.7z.001 / x.001 / x.part01.rar 四种命名。
    /// </summary>
    public static string? MissingNextVolume(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (dir == null) return null;
        string name = Path.GetFileName(path);

        var m = Regex.Match(name, @"^(?<stem>.+)\.(?<num>\d{3})$");
        if (m.Success)
        {
            string stem = m.Groups["stem"].Value;
            int num = int.Parse(m.Groups["num"].Value);
            int max = num;
            while (File.Exists(Path.Combine(dir, stem + "." + (max + 1).ToString("000")))) max++;
            string next = Path.Combine(dir, stem + "." + (max + 1).ToString("000"));
            return File.Exists(next) ? null : next;
        }

        var p = Regex.Match(name, @"^(?<stem>.+?)\.part(?<num>\d+)\.rar$", RegexOptions.IgnoreCase);
        if (p.Success)
        {
            string stem = p.Groups["stem"].Value;
            int num = int.Parse(p.Groups["num"].Value);
            int width = p.Groups["num"].Value.Length;
            int max = num;
            while (File.Exists(Path.Combine(dir, stem + ".part" + (max + 1).ToString("D" + width) + ".rar"))) max++;
            string next = Path.Combine(dir, stem + ".part" + (max + 1).ToString("D" + width) + ".rar");
            return File.Exists(next) ? null : next;
        }

        return null;
    }

    private static IEnumerable<string> SiblingPattern(string next)
    {
        string n = Path.GetFileName(next);
        var m = Regex.Match(n, @"^(?<stem>.+)\.(?<num>\d{3})$");
        if (m.Success) { yield return m.Groups["stem"].Value + ".001 …"; yield break; }
        var p = Regex.Match(n, @"^(?<stem>.+?)\.part(?<num>\d+)\.rar$", RegexOptions.IgnoreCase);
        if (p.Success) { yield return p.Groups["stem"].Value + ".part1.rar …"; yield break; }
        yield return n;
    }

    /// <summary>zip 的结尾目录签名 0x06054b50 长这样；末尾找不到就说明文件被截断。</summary>
    public static bool LooksLikeTruncatedZip(string path, IReadOnlyList<Attempt> attempts)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length < 22) return false;

            // 必须真的以 PK 开头才算 zip 家族：光看扩展名的话，
            // 一个纯随机字节的 .zip 会被说成"没下完"，那就冤枉人了。
            using (var probe = File.OpenRead(path))
            {
                var head = new byte[4];
                int n = probe.Read(head, 0, 4);
                if (n < 4 || head[0] != 0x50 || head[1] != 0x4B) return false;
            }

            // 开头的 0xPK 是 zip 家族，但结尾少了中央目录 → 截断
            int tailLen = (int)Math.Min(66_000, fi.Length);
            var tail = new byte[tailLen];
            using (var fs = File.OpenRead(path))
            {
                fs.Seek(-tailLen, SeekOrigin.End);
                int read = 0;
                while (read < tailLen)
                {
                    int n = fs.Read(tail, read, tailLen - read);
                    if (n <= 0) break;
                    read += n;
                }
            }
            for (int i = tail.Length - 22; i >= 0; i--)
                if (tail[i] == 0x50 && tail[i + 1] == 0x4B && tail[i + 2] == 0x05 && tail[i + 3] == 0x06)
                    return false;

            // 末尾完全没有签名：再确认至少开头是 PK，避免把别的格式误判
            return tail.Length > 0;
        }
        catch { return false; }
    }

    /// <summary>把一串异常压成一句短的，日志和详情用。</summary>
    public static string Squash(IEnumerable<Attempt> attempts)
    {
        var sb = new StringBuilder();
        foreach (var a in attempts)
        {
            if (sb.Length > 0) sb.Append(" | ");
            sb.Append(a.Stage).Append("：").Append((a.Error.Message ?? "").Replace('\n', ' ').Replace('\r', ' '));
        }
        return sb.ToString();
    }
}
