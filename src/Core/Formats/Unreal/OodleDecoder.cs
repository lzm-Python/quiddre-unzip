using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Quiddre.Core.Formats.Unreal;

/// <summary>
/// Oodle（Kraken/Mermaid/Leviathan…）是 RAD 的商业压缩库，源码不开，但**解压函数**跟着游戏一起发布：
/// 大多数 UE4.27 / UE5 游戏的目录里都有一个 <c>oo2core_*_win64.dll</c>。
///
/// 所以这里的做法不是自己塞一个库，而是用游戏自己带的那个 dll，只调它的 <c>OodleLZ_Decompress</c>。
/// 全程本地、不联网、不内置任何二进制。找不到 dll 就给一句明确的话，告诉用户该把 dll 放哪。
/// </summary>
internal static class OodleDecoder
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

    /// <summary>上次找库的结果，界面上可以直接显示出来。</summary>
    public static string Source => _source;

    public static void Reset()
    {
        _tried = false;
        _fn = null;
        _source = "";
    }

    /// <summary>能解 Oodle 就返回 true。查找顺序：环境变量、pak 所在目录、往上两级（游戏根）、系统 PATH。</summary>
    public static bool Available(string forPakPath)
    {
        if (_tried) return _fn != null;
        _tried = true;

        foreach (var cand in Candidates(forPakPath))
        {
            if (string.IsNullOrEmpty(cand) || !File.Exists(cand)) continue;
            if (TryLoad(cand)) return true;
        }
        return _fn != null;
    }

    private static IEnumerable<string> Candidates(string forPakPath)
    {
        string env = Environment.GetEnvironmentVariable("QUIDDRE_OODLE") ?? "";
        if (env.Length > 0)
        {
            if (Directory.Exists(env))
                foreach (var f in SafeFiles(env, "oo2core*.dll")) yield return f;
            else yield return env;
        }

        string? dir = Path.GetDirectoryName(Path.GetFullPath(forPakPath));
        for (int up = 0; up < 3 && !string.IsNullOrEmpty(dir); up++)
        {
            foreach (var f in SafeFiles(dir, "oo2core*.dll")) yield return f;
            dir = Path.GetDirectoryName(dir);
        }

        // 程序自己所在目录放一份也行
        string self = AppContext.BaseDirectory;
        foreach (var f in SafeFiles(self, "oo2core*.dll")) yield return f;
    }

    private static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        string[] list;
        try { list = Directory.GetFiles(dir, pattern, SearchOption.TopDirectoryOnly); }
        catch { yield break; }
        Array.Sort(list, StringComparer.OrdinalIgnoreCase);
        foreach (var f in list) yield return f;
    }

    private static bool TryLoad(string dll)
    {
        try
        {
            IntPtr h = NativeLibrary.Load(dll);
            if (!NativeLibrary.TryGetExport(h, "OodleLZ_Decompress", out var fn))
            {
                NativeLibrary.Free(h);
                return false;
            }
            _fn = Marshal.GetDelegateForFunctionPointer<DecompressFn>(fn);
            _source = dll;
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// 解一块。Oodle 在 UE 里是"每块独立压"，所以按块来，输出长度由调用方给。
    /// 返回实际解出的字节数，0 表示失败。
    /// </summary>
    public static int Decompress(byte[] comp, int compLen, byte[] raw, int rawLen, string pakPath)
    {
        if (!Available(pakPath) || _fn == null) return 0;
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
        finally
        {
            Marshal.FreeHGlobal(c);
            Marshal.FreeHGlobal(r);
        }
    }

    /// <summary>找不到库时给用户看的话，把该放哪写清楚。</summary>
    public static string HelpText(string pakPath)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(pakPath)) ?? "";
        var sb = new StringBuilder();
        sb.Append("这个 Pak 用 Oodle 压缩。Oodle 是 RAD 的商业库，不能内置，");
        sb.Append("但游戏自己带着解压函数——把游戏目录里的 oo2core_*_win64.dll 复制到下面任意一处，再打开一次就行：\n");
        sb.Append("  ").Append(dir).Append('\n');
        sb.Append("  ").Append(AppContext.BaseDirectory).Append('\n');
        sb.Append("或者设一个环境变量 QUIDDRE_OODLE 指向那个 dll。");
        return sb.ToString();
    }
}
