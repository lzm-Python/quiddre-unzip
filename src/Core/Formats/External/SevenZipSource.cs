using System.Diagnostics;
using System.IO;
using System.Text;

namespace Quiddre.Core.Formats.External;

/// <summary>
/// 调用随包的 7z.exe，覆盖 7Z、XZ、ISO、CAB、WIM、MSI 等格式。
///
/// 为什么 7z 也走这里：SharpCompress 对 LZMA2 字典有 64 MB 上限，
/// 而"极限"压缩（md=128m/256m）的 7z 包一解就报字典超限，
/// 随包的 7z.exe 没有这个限制，深压的大包也能解。
/// </summary>
public sealed class SevenZipSource : IArchiveSource
{
    private readonly string _exe;
    private readonly string _archive;
    private readonly string? _password;
    private readonly List<ArchiveItem> _items = new();

    /// <summary>整包里有条目是加密的（7z 会在列表里写 Encrypted = +）。</summary>
    public bool Encrypted { get; private set; }

    public string FormatName { get; private set; } = "7-Zip 内核";
    public List<ArchiveItem> Items => _items;

    private SevenZipSource(string exe, string archive, string formatName, string? password)
    {
        _exe = exe;
        _archive = archive;
        FormatName = formatName;
        _password = password;
    }

    /// <summary>
    /// 随包内核的文件名。Windows 上是 7z.exe；Linux / macOS 上用 7zz（7-Zip 官方为 Unix 出的独立二进制）。
    /// 报错文案里引用的就是这个，别再写死 7z.exe。
    /// </summary>
    public static string EngineFileName => OperatingSystem.IsWindows() ? "7z.exe" : "7zz";

    public static string? FindEngine()
    {
        if (OperatingSystem.IsWindows())
            return FindEngineWindows();
        return FindEngineUnix();
    }

    private static string? FindEngineWindows()
    {
        string local = Path.Combine(AppContext.BaseDirectory, "7z.exe");
        if (File.Exists(local)) return local;
        local = Path.Combine(AppContext.BaseDirectory, "7za.exe");
        if (File.Exists(local)) return local;
        local = Path.Combine(AppContext.BaseDirectory, "tools", "7z.exe");
        if (File.Exists(local)) return local;
        local = Path.Combine(AppContext.BaseDirectory, "tools", "7za.exe");
        if (File.Exists(local)) return local;

        string localApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quiddre", "tools");
        foreach (var name in new[] { "7z.exe", "7za.exe" })
        {
            string p = Path.Combine(localApp, name);
            if (File.Exists(p)) return p;
        }

        foreach (var p in new[]
                 {
                     @"C:\Program Files\7-Zip\7z.exe",
                     @"C:\Program Files (x86)\7-Zip\7z.exe"
                 })
            if (File.Exists(p)) return p;

        return null;
    }

    /// <summary>
    /// Linux / macOS 的查找顺序：先看程序自己目录（随包内核最优先，行为就跟 Windows 一致），
    /// 再看 AppImage 的 APPDIR、Flatpak 的 /app，最后才看系统装的 p7zip / 7zz。
    /// 7zz 是官方静态二进制，7zzs 是同一份的全静态版，7z / 7za 是发行版 p7zip 装的名字。
    /// </summary>
    private static string? FindEngineUnix()
    {
        string[] names = { "7zz", "7zzs", "7z", "7za" };

        var dirs = new List<string>
        {
            AppContext.BaseDirectory,
            Path.Combine(AppContext.BaseDirectory, "tools")
        };

        string? appImage = Environment.GetEnvironmentVariable("APPDIR");
        if (!string.IsNullOrEmpty(appImage))
        {
            dirs.Add(Path.Combine(appImage, "usr", "bin"));
            dirs.Add(Path.Combine(appImage, "usr", "lib"));
            dirs.Add(Path.Combine(appImage, "usr", "lib", "quiddre"));
        }

        // Flatpak 运行时把随包的东西装在 /app 下
        dirs.Add("/app/bin");
        dirs.Add("/app/lib");
        dirs.Add("/app/share/quiddre");

        foreach (var dir in dirs)
        {
            foreach (var name in names)
            {
                string p = Path.Combine(dir, name);
                if (Usable(p)) return p;
            }
        }

        foreach (var p in new[]
                 {
                     "/usr/bin/7zz", "/usr/bin/7z", "/usr/bin/7za",
                     "/usr/local/bin/7zz", "/usr/local/bin/7z",
                     "/usr/lib/p7zip/7z", "/usr/libexec/p7zip/7z",
                     "/opt/7zip/7zz", "/snap/bin/7z"
                 })
            if (Usable(p)) return p;

        // 兜底走一遍 PATH
        string? pathVar = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathVar))
        {
            foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (var name in names)
                {
                    string p = Path.Combine(dir, name);
                    if (Usable(p)) return p;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 存在且能跑。随包放进来的内核常常丢掉可执行位（解压、拷贝、打包都容易丢），
    /// 这里顺手补一次；补不上（只读挂载）就判为不可用，让它继续往下找。
    /// </summary>
    private static bool Usable(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return File.Exists(path);   // 只在 Unix 路径上调用，这里纯属给分析器一个交代
            if (!File.Exists(path)) return false;
            var mode = File.GetUnixFileMode(path);
            const UnixFileMode need = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            if ((mode & need) == need) return true;
            File.SetUnixFileMode(path, mode | need);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static SevenZipSource Open(string path, string? password = null)
    {
        string? exe = FindEngine();
        if (exe == null)
            throw new InvalidOperationException("这个格式需要 7-Zip 内核（" + EngineFileName + "），当前没有找到。");

        var fmt = FormatDb.ByExt(path);
        var src = new SevenZipSource(exe, path, fmt?.Name ?? "压缩包", password);
        src.List();
        return src;
    }

    /// <summary>
    /// 密码参数。没给密码时不能传空的 -p：
    /// 7z 会当成"要问我密码"，而我们的进程没有控制台给它输入，结果是整组进程被 Ctrl+Break 打断。
    /// 所以没密码就干脆不传，另外把 stdin 关掉，让它读不到输入就老实报错。
    /// </summary>
    private string[] Pwd() => _password == null ? Array.Empty<string>() : new[] { "-p" + _password };

    private void List()
    {
        var listArgs = new List<string> { "l", "-slt", "-sccUTF-8", "-ba" };
        listArgs.AddRange(Pwd());
        listArgs.Add(_archive);
        var output = Run(listArgs.ToArray());
        var blocks = output.Split(new[] { "\r\n\r\n", "\n\n" }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var block in blocks)
        {
            string? name = null, size = null, modified = null, folder = null, attr = null, enc = null;
            foreach (var line in block.Split('\n'))
            {
                string t = line.Trim();
                if (t.StartsWith("Path = ")) name = t[7..];
                else if (t.StartsWith("Size = ")) size = t[7..];
                else if (t.StartsWith("Modified = ")) modified = t[11..];
                else if (t.StartsWith("Folder = ")) folder = t[9..];
                else if (t.StartsWith("Attributes = ")) attr = t[13..];
                else if (t.StartsWith("Encrypted = ")) enc = t[12..];
            }
            if (name == null || name.Length == 0) continue;
            if (name == _archive) continue;

            // -ba 模式下 7z 不输出 Folder 行，目录只能靠 Attributes 首位 D 判断
            bool isDir = folder?.StartsWith("+") == true ||
                         (attr != null && attr.Length > 0 && (attr[0] == 'D' || attr[0] == 'd'));
            bool isEnc = enc?.StartsWith("+") == true;
            if (isEnc) Encrypted = true;

            _items.Add(new ArchiveItem
            {
                Path = name.Replace('\\', '/'),
                Size = long.TryParse(size, out var s) ? s : 0,
                IsDirectory = isDir,
                Modified = modified != null && DateTime.TryParse(modified, out var m) ? m : null,
                Encrypted = isEnc
            });
        }

        // 头加密的 7z：连列表都要密码。这种必须在通用错误判断之前认出来，
        // 不然会被说成"文件坏了"，用户就找不到该输密码这件事。
        if (LooksEncrypted(output))
            throw new PasswordRequiredException(_password != null, "这个 7z 连文件名都加密了，需要密码");

        // 7z 读不了的时候也会返回一堆无关输出，不能当成"空包"混过去：
        // 不抛的话，界面上会显示成一个只有占位条目的假包，等解压才炸。
        if (output.Contains("Cannot open the file as archive", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("Is not archive", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("ERROR:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("7-Zip 内核读不了这个文件：" + FirstError(output));

        // 单流格式（.Z 这类）7z 只报一条"整包"，条目名就是压缩包自己，会被过滤掉，
        // 结果列表是空的但又能解压。这里补一条占位条目，界面上才不会显示成空包。
        if (_items.Count == 0)
        {
            string stem = Path.GetFileNameWithoutExtension(_archive);
            if (stem.Length == 0) stem = "解压结果";
            _items.Add(new ArchiveItem { Path = stem, Size = 0 });
        }

        // 有加密条目又没给密码：打开这一步就抛出去，让界面弹密码框
        if (Encrypted && _password == null)
            throw new PasswordRequiredException(false);
    }

    public ExtractReport Extract(string destDir, ISet<string>? selected,
                                 IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(EntryPath.LongSafe(Path.GetFullPath(destDir)));
        var report = new ExtractReport();

        // -bsp1：把百分比写到 stderr，能实时反映进度
        var args = new List<string> { "x", "-y", "-bsp1", "-bso0", "-sccUTF-8" };
        args.AddRange(Pwd());
        args.Add("-o" + destDir);
        args.Add(_archive);
        if (selected != null)
            foreach (var s in selected) args.Add(s);

        progress?.Report(new ProgressInfo { Current = "正在解压…", Phase = "解压", Percent = 0 });

        int last = 0;
        var log = new StringBuilder();
        Run(args.ToArray(), ct, line =>
        {
            log.AppendLine(line);
            int pct = ParsePercent(line);
            if (pct >= 0 && pct != last)
            {
                last = pct;
                progress?.Report(new ProgressInfo
                {
                    Current = TrimProgressLine(line),
                    Phase = "解压",
                    Percent = Math.Clamp(pct, 0, 99)
                });
            }
        });

        string text = log.ToString();
        if (LooksEncrypted(text))
            throw new PasswordRequiredException(_password != null, "这个压缩包设了密码，需要输入密码");

        if (text.Contains("ERROR:", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Cannot open", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Can not open", StringComparison.OrdinalIgnoreCase))
            throw new ArchiveOpenException(OpenFailReason.Corrupt,
                "这个包解不干净：7-Zip 内核解到一半报错了。\n\n" +
                "多半是文件损坏或者没下完，重新下一份再试；如果包里有多个文件，也可能是其中某个坏了。\n\n详情：" +
                FirstError(text), FirstError(text));

        report.Ok = Items.Count(i => !i.IsDirectory && (selected == null || selected.Contains(i.Path)));
        report.Directories = Items.Count(i => i.IsDirectory);
        progress?.Report(new ProgressInfo { Current = "完成", Phase = "解压", Percent = 100 });
        return report;
    }

    /// <summary>从 7z 的输出里认出"要密码"这件事。</summary>
    private static bool LooksEncrypted(string text) =>
        text.Contains("Enter password", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Wrong password", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("encrypted archive", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Can not open encrypted", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Cannot open encrypted", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("密码错误", StringComparison.OrdinalIgnoreCase);

    private static int ParsePercent(string line)
    {
        int i = line.IndexOf('%');
        if (i <= 0) return -1;
        int start = i - 1;
        while (start >= 0 && char.IsDigit(line[start])) start--;
        if (start == i - 1) return -1;
        return int.TryParse(line.AsSpan(start + 1, i - start - 1), out var v) ? v : -1;
    }

    private static string TrimProgressLine(string line)
    {
        string t = line.Replace("\b", "").Trim();
        int i = t.IndexOf('%');
        if (i >= 0) t = t[Math.Min(t.Length, i + 1)..].Trim();
        return t.Length > 120 ? t[..120] : t;
    }

    public byte[] ReadEntry(string entryPath)
    {
        var ms = new MemoryStream();
        var psi = new ProcessStartInfo(_exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in new[] { "e", "-so", "-sccUTF-8" }) psi.ArgumentList.Add(a);
        foreach (var a in Pwd()) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add(_archive);
        psi.ArgumentList.Add(entryPath);

        using var p = Process.Start(psi)!;
        try { p.StandardInput.Close(); } catch { }
        p.StandardOutput.BaseStream.CopyTo(ms);
        p.WaitForExit();
        return ms.ToArray();
    }

    /// <summary>跑 7z。stdout / stderr 都用异步读，避免大输出把管道堵死。</summary>
    private string Run(string[] args, CancellationToken? ct = null, Action<string>? onErrorLine = null)
    {
        var psi = new ProcessStartInfo(_exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) { lock (stdout) stdout.AppendLine(e.Data); } };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (stderr) stderr.AppendLine(e.Data);
            onErrorLine?.Invoke(e.Data);
        };

        p.Start();
        // stdin 直接关掉：7z 想弹密码提示的时候读不到输入，会立刻报错而不是把进程挂住
        try { p.StandardInput.Close(); } catch { }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        while (!p.WaitForExit(200))
        {
            if (ct?.IsCancellationRequested == true)
            {
                try { p.Kill(true); } catch { }
                throw new OperationCanceledException();
            }
        }
        p.WaitForExit();   // 等异步读取把剩余缓冲读完
        return stdout + "\n" + stderr;
    }

    private static string FirstError(string text)
    {
        foreach (var line in text.Split('\n'))
            if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || line.Contains("Cannot", StringComparison.OrdinalIgnoreCase))
                return line.Trim();
        return "未知错误";
    }

    public void Dispose() { }
}
