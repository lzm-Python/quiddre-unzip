using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Quiddre.Core.Formats.Unreal;

/// <summary>
/// Oodle（Kraken/Mermaid/Leviathan…）是 RAD 的商业压缩库，源码不开，但**解压函数**跟着游戏一起发布：
/// 大多数 UE4.27 / UE5 游戏的目录里都有一个 <c>oo2core_*_win64.dll</c>。
///
/// 所以这里的做法不是自己塞一个库，而是用游戏自己带的那个 dll，只调它的 <c>OodleLZ_Decompress</c>。
/// 全程本地、不联网、不内置任何二进制。
///
/// 1.7.2 起查找分三层：用户手工指定的路径（记住的）→ 环境变量 → 从 pak 所在目录往上找，
/// 并对游戏根做一次限深度的广度搜索（UE 的 dll 通常埋在 Engine\Binaries\ThirdParty\Oodle\Win64，
/// 只往上看目录名是找不到的）。搜过哪些地方记在 <see cref="LastSearch"/> 里，诊断报告直接用。
/// </summary>
public static class OodleDecoder
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr DecompressFn(
        IntPtr compBuf, IntPtr compBufSize,
        IntPtr rawBuf, IntPtr rawLen,
        int fuzzSafe, int checkCrc, int verbosity,
        IntPtr decBufBase, IntPtr decBufSize,
        IntPtr fpCallback, IntPtr callbackUserData,
        IntPtr decoderMemory, IntPtr decoderMemorySize,
        int threadPhase);

    private static bool _tried;
    private static DecompressFn? _fn;
    private static string _source = "";
    private static string _note = "";
    private static readonly List<string> _searched = new();

    /// <summary>上次成功加载的 dll 路径；没加载上就是空串。</summary>
    public static string Source => _source;

    /// <summary>查找过程的记录（找过哪些目录、碰到什么错）。诊断报告用。</summary>
    public static IReadOnlyList<string> LastSearch => _searched;

    /// <summary>没找到或加载失败的原因，一句话。</summary>
    public static string Note => _note;

    public static void Reset()
    {
        _tried = false;
        _fn = null;
        _source = "";
        _note = "";
        _searched.Clear();
    }

    /// <summary>能解 Oodle 就返回 true。</summary>
    public static bool Available(string? forPakPath)
    {
        if (_tried) return _fn != null;
        _tried = true;
        _searched.Clear();
        _note = "";

        int budget = 2000;

        // 一、用户手工指定过的（最优先：他真的知道 dll 在哪）
        string? saved = Settings.OodleDll;
        if (!string.IsNullOrEmpty(saved))
        {
            Record("用户指定：" + saved);
            if (File.Exists(saved) && TryLoad(saved)) return true;
            if (!File.Exists(saved)) SetNote("上次指定的 dll 已经不在了：" + saved);
        }

        // 二、环境变量
        string env = Environment.GetEnvironmentVariable("QUIDDRE_OODLE") ?? "";
        if (env.Length > 0)
        {
            if (Directory.Exists(env))
                foreach (var f in SafeFiles(env, "oo2core*.dll")) { Record(f); if (TryLoad(f)) return true; }
            else
            {
                Record("环境变量 QUIDDRE_OODLE：" + env);
                if (File.Exists(env) && TryLoad(env)) return true;
            }
        }

        // 三、pak 所在目录 → 往上几级（游戏根）→ 限深度广搜
        string? dir = string.IsNullOrEmpty(forPakPath) ? null : Path.GetDirectoryName(Path.GetFullPath(forPakPath!));
        var roots = new List<string>();
        for (int up = 0; up < 5 && !string.IsNullOrEmpty(dir); up++)
        {
            if (!roots.Contains(dir!, StringComparer.OrdinalIgnoreCase)) roots.Add(dir!);
            dir = Path.GetDirectoryName(dir!);
        }

        foreach (var root in roots)
        {
            // 浅层：本级直接放着的
            foreach (var f in SafeFiles(root, "oo2core*.dll")) { Record(f); if (TryLoad(f)) return true; }
            // 已知位置先直连，省得空跑一遍全树
            foreach (var rel in KnownRelative)
            {
                string d = Path.Combine(root, rel);
                if (!Directory.Exists(d)) continue;
                Record("看一眼：" + d);
                foreach (var f in SafeFiles(d, "oo2core*.dll")) { Record(f); if (TryLoad(f)) return true; }
            }
        }

        int treeRoots = 0;
        foreach (var root in roots)
        {
            if (budget <= 0 || treeRoots >= 3) break;
            // 盘根目录一律不搜：一个盘几十万个目录，扫起来白等。游戏装在盘根这种少数情况，手工指一次 dll 更省事
            string trimmed = root.TrimEnd('\\');
            string? driveRoot = Path.GetPathRoot(trimmed)?.TrimEnd('\\');
            if (string.Equals(trimmed, driveRoot, StringComparison.OrdinalIgnoreCase))
            {
                Record("跳过盘根：" + trimmed + "（避免全盘扫描）");
                continue;
            }

            treeRoots++;
            Record("搜过目录树：" + root + "（最多 6 层）");
            string? hit = SearchTree(root, ref budget);
            if (hit != null && TryLoad(hit)) return true;
        }

        // 四、程序自己所在目录
        foreach (var f in SafeFiles(AppContext.BaseDirectory, "oo2core*.dll")) { Record(f); if (TryLoad(f)) return true; }

        if (_note.Length == 0) _note = "没有找到 oo2core_*_win64.dll";
        return _fn != null;
    }

    private static readonly string[] KnownRelative =
    {
        @"Engine\Binaries\ThirdParty\Oodle\Win64",
        @"Engine\Binaries\ThirdParty\Oodle\Win32",
        @"Engine\Binaries\Win64",
        @"Binaries\Win64",
    };

    private static readonly string[] SkipNames =
    {
        "Windows", "$Recycle.Bin", "System Volume Information", "node_modules",
        "Content", "Saved", "Intermediate", "DerivedDataCache", "Movies", ".git",
    };

    /// <summary>
    /// 限深度广搜：最多 6 层、最多用掉 <paramref name="budget"/> 个目录名额。
    /// 目录名带 Oodle 的先看，其余按字母序，保证同一台机器每次结果一致。
    /// </summary>
    private static string? SearchTree(string root, ref int budget)
    {
        if (!Directory.Exists(root)) return null;

        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0)
        {
            var (d, depth) = queue.Dequeue();
            if (--budget <= 0) return null;

            foreach (var f in SafeFiles(d, "oo2core*.dll"))
            {
                Record(f);
                if (TryLoad(f)) return f;
            }

            if (depth >= 6) continue;

            string[] subs;
            try { subs = Directory.GetDirectories(d); }
            catch { continue; }
            Array.Sort(subs, (a, b) =>
            {
                bool ao = Oodleish(a), bo = Oodleish(b);
                if (ao != bo) return ao ? -1 : 1;
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });

            foreach (var s in subs)
            {
                string name = Path.GetFileName(s);
                if (SkipNames.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                queue.Enqueue((s, depth + 1));
            }
        }
        return null;
    }

    /// <summary>第一手失败原因最有用，后面的候选别把它盖掉。</summary>
    private static void SetNote(string text)
    {
        if (_note.Length == 0) _note = text;
    }

    /// <summary>记一笔"看过哪里"，重复的不记，报告里更干净。</summary>
    private static void Record(string line)
    {
        if (line.Length == 0) return;
        if (_searched.Contains(line)) return;
        if (_searched.Count < 200) _searched.Add(line);
    }

    private static bool Oodleish(string path) =>
        Path.GetFileName(path).Contains("oodle", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        string[] list;
        try { list = Directory.GetFiles(dir, pattern, SearchOption.TopDirectoryOnly); }
        catch { return Array.Empty<string>(); }
        Array.Sort(list, StringComparer.OrdinalIgnoreCase);
        return list;
    }

    private static bool TryLoad(string dll)
    {
        try
        {
            // 先看有没有 MZ 头：名字叫 .dll 但内容不是 PE 的情况，直接说清楚，别让人以为是位数问题
            try
            {
                using var fs = File.OpenRead(dll);
                Span<byte> head = stackalloc byte[2];
                if (fs.Read(head) < 2 || head[0] != 'M' || head[1] != 'Z')
                {
                    SetNote("这个名字对，但文件不是 dll（没有 MZ 头）：" + Path.GetFileName(dll));
                    return false;
                }
            }
            catch (Exception ex)
            {
                SetNote("读不了这个文件：" + Path.GetFileName(dll) + "（" + ex.GetType().Name + "）");
                return false;
            }

            IntPtr h = NativeLibrary.Load(dll);
            if (!NativeLibrary.TryGetExport(h, "OodleLZ_Decompress", out var fn))
            {
                NativeLibrary.Free(h);
                SetNote("这个 dll 里没有 OodleLZ_Decompress 导出：" + Path.GetFileName(dll));
                return false;
            }
            _fn = Marshal.GetDelegateForFunctionPointer<DecompressFn>(fn);
            _source = dll;
            _note = "";
            return true;
        }
        catch (BadImageFormatException)
        {
            // 32 位 dll 塞进 64 位进程就是这个错，说清楚比说"加载失败"有用
            SetNote("这个 dll 的位数跟程序对不上（可能是 32 位）：" + Path.GetFileName(dll));
            return false;
        }
        catch (Exception ex)
        {
            SetNote("加载失败：" + Path.GetFileName(dll) + "（" + ex.GetType().Name + "）");
            return false;
        }
    }

    /// <summary>
    /// 解一块。Oodle 在 UE 里是"每块独立压"，所以按块来，输出长度由调用方给。
    /// 返回实际解出的字节数，0 表示失败。
    /// </summary>
    public static int Decompress(byte[] comp, int compLen, byte[] raw, int rawLen, string? pakPath)
    {
        if (!Available(pakPath) || _fn == null) return 0;

        // 压缩块比输出还大时不可能是有效数据，先挡掉，免得白申请一遍内存
        if (compLen <= 0 || rawLen <= 0) return 0;

        IntPtr c = Marshal.AllocHGlobal(compLen);
        IntPtr r = Marshal.AllocHGlobal(rawLen);
        try
        {
            Marshal.Copy(comp, 0, c, compLen);
            IntPtr got = _fn(c, (IntPtr)compLen, r, (IntPtr)rawLen,
                             1 /*fuzzSafe*/, 0 /*checkCrc*/, 0 /*verbosity*/,
                             IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 3 /*threadPhase = all*/);
            long n = (long)got;
            if (n <= 0) return 0;
            Marshal.Copy(r, raw, 0, (int)Math.Min(n, rawLen));
            return (int)Math.Min(n, rawLen);
        }
        catch { return 0; }
        finally
        {
            Marshal.FreeHGlobal(c);
            Marshal.FreeHGlobal(r);
        }
    }

    /// <summary>找不到库时给用户看的话，把该放哪写清楚。</summary>
    public static string HelpText(string pakPath)
    {
        string dir = "";
        try { dir = Path.GetDirectoryName(Path.GetFullPath(pakPath)) ?? ""; } catch { }

        var sb = new StringBuilder();
        sb.Append("这个 Pak 用 Oodle 压缩。Oodle 是 RAD 的商业库，不能内置，");
        sb.Append("但游戏自己带着解压函数——点“是”，直接指到游戏目录里的 oo2core_*_win64.dll 就行，指一次以后都记得。\n\n");
        sb.Append("也可以自己把它复制到下面任意一处，再打开一次：\n");
        if (dir.Length > 0) sb.Append("  ").Append(dir).Append('\n');
        sb.Append("  ").Append(AppContext.BaseDirectory).Append('\n');
        sb.Append("或者设一个环境变量 QUIDDRE_OODLE 指向那个 dll。");
        if (_note.Length > 0) sb.Append("\n\n（").Append(_note).Append("）");
        return sb.ToString();
    }
}
