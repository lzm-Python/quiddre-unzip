using System.IO;
using System.Text.RegularExpressions;

namespace Quiddre.Core.Formats.Volumes;

/// <summary>
/// 分卷包归属判定：用户点到 .002 / .r01 / .z03 / .part2.rar 时，找出这一卷所在的第一卷。
/// 只做“指路”，真正的合并交给 7-Zip（它自己会按卷序读全部分片）。
/// </summary>
public static class VolumeResolver
{
    private static readonly Regex Part = new(@"^(?<base>.*)\.part(?<num>\d+)\.(?<ext>rar|7z|zip)$", RegexOptions.IgnoreCase);
    private static readonly Regex Numbered = new(@"^(?<base>.*)\.(?<num>\d{3})$", RegexOptions.IgnoreCase);

    /// <summary>非第一卷时返回第一卷的完整路径；本身就是第一卷或不是分卷时返回 null。</summary>
    public static string? FirstVolume(string path)
    {
        string name = Path.GetFileName(path);
        string dir = Path.GetDirectoryName(path) ?? "";

        var m = Part.Match(name);
        if (m.Success && int.TryParse(m.Groups["num"].Value, out int part) && part != 1)
        {
            string num = m.Groups["num"].Value;
            // part10 → part1；part02 → part01（只有真带前导零才补零）
            string one = num.Length > 1 && num[0] == '0' ? "1".PadLeft(num.Length, '0') : "1";
            return Path.Combine(dir, $"{m.Groups["base"].Value}.part{one}.{m.Groups["ext"].Value}");
        }

        // .r00 / .r01 … → 同名 .rar
        if (name.Length >= 4 && name[^4] == '.' &&
            char.ToLowerInvariant(name[^3]) == 'r' && char.IsDigit(name[^2]) && char.IsDigit(name[^1]))
            return Path.Combine(dir, name[..^4] + ".rar");

        // .z01 / .z02 … → 同名 .zip
        if (name.Length >= 4 && name[^4] == '.' &&
            char.ToLowerInvariant(name[^3]) == 'z' && char.IsDigit(name[^2]) && char.IsDigit(name[^1]))
            return Path.Combine(dir, name[..^4] + ".zip");

        // .001 / .002 …（含 a.7z.002 这种）→ 同族 .001
        m = Numbered.Match(name);
        if (m.Success && m.Groups["num"].Value != "001")
            return Path.Combine(dir, m.Groups["base"].Value + ".001");

        return null;
    }

    /// <summary>是不是分卷（含第一卷）。</summary>
    public static bool IsVolume(string path)
    {
        string name = Path.GetFileName(path);
        if (Part.IsMatch(name)) return true;
        if (Numbered.IsMatch(name)) return true;
        if (name.Length >= 4 && name[^4] == '.' &&
            (char.ToLowerInvariant(name[^3]) == 'r' || char.ToLowerInvariant(name[^3]) == 'z') &&
            char.IsDigit(name[^2]) && char.IsDigit(name[^1]))
            return true;
        return false;
    }

    /// <summary>给界面看的名字。</summary>
    public static string Describe(string path)
    {
        string lower = (FirstVolume(path) ?? path).ToLowerInvariant();
        // a.zip.001 去掉 .001 再看实际类型
        if (Numbered.IsMatch(Path.GetFileName(lower)) && lower.Length > 4) lower = lower[..^4];
        if (lower.EndsWith(".rar")) return "RAR 分卷压缩包";
        if (lower.EndsWith(".7z")) return "7Z 分卷压缩包";
        if (lower.EndsWith(".zip")) return "ZIP 分卷压缩包";
        return "分卷压缩包";
    }

    /// <summary>真正交给 7-Zip 的路径：第一卷在就用第一卷，不在就原样。</summary>
    public static string ToOpenable(string path)
    {
        var first = FirstVolume(path);
        return first != null && File.Exists(first) ? first : path;
    }
}
