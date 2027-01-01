using System.Diagnostics;
using System.Text;
using Quiddre.Core;
using Quiddre.Core.Formats.External;

// 7-Zip 内核专项自检：把"只有内核能做"的那几件事挨个做一遍。
// 写侧：7Z（AES + 头加密）、7Z 加密加分卷、ZIP AES；读侧：外造的 XZ / LZMA；最后解压落盘。
// 内核位置由 SevenZipSource.FindEngine() 决定，所以这份检查在 Windows（7z.exe）和 Linux（7zz）上都跑。

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

string root = Path.Combine(Path.GetTempPath(), "quiddre-enginecheck");
if (Directory.Exists(root)) Directory.Delete(root, true);
Directory.CreateDirectory(root);

string srcDir = Path.Combine(root, "待压缩");
Directory.CreateDirectory(Path.Combine(srcDir, "子目录"));
File.WriteAllText(Path.Combine(srcDir, "说明.txt"), new string('中', 5000));
File.WriteAllText(Path.Combine(srcDir, "子目录", "数据.bin"), new string('x', 4000));

Console.WriteLine("引擎 = " + (SevenZipSource.FindEngine() ?? "(没找到)"));
Console.WriteLine("引擎名 = " + SevenZipSource.EngineFileName);

int fail = 0;

void Check(string name, Action act, Func<bool>? verify = null)
{
    try
    {
        act();
        bool ok = verify?.Invoke() ?? true;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + (ok ? "" : "  （校验没过）"));
        if (!ok) fail++;
    }
    catch (Exception ex)
    {
        Console.WriteLine("FAIL  " + name + "  " + ex.GetType().Name + "：" + ex.Message);
        fail++;
    }
}

string Run7z(params string[] args)
{
    var psi = new ProcessStartInfo(SevenZipSource.FindEngine()!)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false
    };
    foreach (var a in args) psi.ArgumentList.Add(a);
    using var p = Process.Start(psi)!;
    string so = p.StandardOutput.ReadToEnd();
    string se = p.StandardError.ReadToEnd();
    p.WaitForExit();
    return so + se;
}

// 1. 7Z 加密：写出来，再让内核自己验一遍
string p1 = Path.Combine(root, "加密.7z");
Check("创建 7Z（AES + 头加密）", () =>
    Creator.Create(new[] { srcDir }, p1, OutFormat.SevenZip, 2, null, default,
        new CreateOptions { Password = "abc12345", EncryptNames = true }));

Check("内核校验 7Z 加密包", () => { }, () =>
    Run7z("t", "-pabc12345", p1).Contains("Everything is Ok"));

Check("不带密码读加密 7Z 应当失败", () => { }, () =>
{
    try
    {
        using var s = ArchiveOpener.OpenSmart(p1, null);
        return false;
    }
    catch { return true; }
});

Check("带密码能列出 7Z 条目", () =>
{
    using var s = ArchiveOpener.OpenSmart(p1, "abc12345");
    Console.WriteLine("      格式=" + s.FormatName + "，条目=" + s.Items.Count);
    if (s.Items.Count < 2) throw new InvalidOperationException("条目数不对");
});

// 2. 分卷：2 MB 一卷，源 12 MB
string bigDir = Path.Combine(root, "大文件");
Directory.CreateDirectory(bigDir);
var buf = new byte[12 * 1024 * 1024];
new Random(7).NextBytes(buf);
File.WriteAllBytes(Path.Combine(bigDir, "rand.bin"), buf);

string p2 = Path.Combine(root, "分卷.7z");
Check("创建 7Z 加密 + 2 MB 分卷", () =>
    Creator.Create(new[] { bigDir }, p2, OutFormat.SevenZip, 2, null, default,
        new CreateOptions { Password = "abc12345", EncryptNames = false, VolumeBytes = 2L * 1024 * 1024 }));

Check("分卷卷数与首卷校验", () => { }, () =>
{
    var vols = Directory.GetFiles(root, "分卷.7z.*").OrderBy(x => x, StringComparer.Ordinal).ToList();
    Console.WriteLine("      卷数=" + vols.Count + "，首卷=" + new FileInfo(vols[0]).Length + " 字节");
    return vols.Count >= 6 && Run7z("t", "-pabc12345", vols[0]).Contains("Everything is Ok");
});

// 3. ZIP AES：也走内核
string p3 = Path.Combine(root, "加密.zip");
Check("创建 ZIP AES 加密", () =>
    Creator.Create(new[] { srcDir }, p3, OutFormat.Zip, 2, null, default,
        new CreateOptions { Password = "abc12345" }));

Check("内核校验 ZIP AES", () => { }, () => Run7z("t", "-pabc12345", p3).Contains("Everything is Ok"));

// 4. 读侧：让内核造别的格式，再由 Core 打开
string txt = Path.Combine(root, "payload.txt");
File.WriteAllText(txt, new string('q', 200000));

string xz = Path.Combine(root, "外造.xz");
Run7z("a", "-txz", xz, txt);
Check("打开外造的 XZ", () =>
{
    using var s = ArchiveOpener.OpenSmart(xz);
    Console.WriteLine("      格式=" + s.FormatName + "，条目=" + s.Items.Count);
    if (s.Items.Count == 0) throw new InvalidOperationException("条目为空");
});

// 7-Zip 自己不写裸 lzma（E_NOTIMPL），所以只在装了 xz 的系统上造这份样本
if (OperatingSystem.IsWindows())
{
    Console.WriteLine("SKIP  打开外造的 LZMA（Windows 上没有 xz，造不出裸 lzma 样本）");
}
else
{
    var xzpsi = new ProcessStartInfo("xz") { UseShellExecute = false, RedirectStandardError = true };
    xzpsi.ArgumentList.Add("--format=lzma");
    xzpsi.ArgumentList.Add("-k");
    xzpsi.ArgumentList.Add(txt);
    using (var xp = Process.Start(xzpsi)!) xp.WaitForExit();

    string lz = txt + ".lzma";
    Check("打开外造的 LZMA", () =>
    {
        using var s = ArchiveOpener.OpenSmart(lz);
        Console.WriteLine("      格式=" + s.FormatName + "，条目=" + s.Items.Count);
        if (s.Items.Count == 0) throw new InvalidOperationException("条目为空");
    });
}

// 5. 解压落盘
Check("解压 7Z 到一个目录", () =>
{
    using var s = ArchiveOpener.OpenSmart(p1, "abc12345");
    string outDir = Path.Combine(root, "out");
    s.Extract(outDir, null, null, default);
    var files = Directory.GetFiles(outDir, "*", SearchOption.AllDirectories);
    Console.WriteLine("      落盘文件数=" + files.Length);
    if (files.Length < 2) throw new InvalidOperationException("解出来的文件太少");
});

Console.WriteLine(fail == 0 ? "全部通过" : ("有 " + fail + " 项没通过"));
return fail == 0 ? 0 : 1;
