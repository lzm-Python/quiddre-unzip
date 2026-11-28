using System.Text;
using Quiddre.Core;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

string root = Path.Combine(Path.GetTempPath(), "quiddre-probe");
if (Directory.Exists(root)) Directory.Delete(root, true);
Directory.CreateDirectory(root);

string src = Path.Combine(root, "源文件");
Directory.CreateDirectory(Path.Combine(src, "中文目录"));
File.WriteAllText(Path.Combine(src, "你好.txt"), new string('中', 20000), Encoding.UTF8);
File.WriteAllText(Path.Combine(src, "中文目录", "测试.txt"), "abc" + new string('x', 5000));

var sw = System.Diagnostics.Stopwatch.StartNew();

void Check(string name, Action act)
{
    try { act(); Console.WriteLine($"PASS  {name}  ({sw.ElapsedMilliseconds}ms)"); }
    catch (Exception ex) { Console.WriteLine($"FAIL  {name}: {ex.Message}"); }
}

Check("创建 ZIP", () =>
{
    Creator.Create(new[] { src }, Path.Combine(root, "a.zip"), OutFormat.Zip, 2, null, default);
});

Check("读取 ZIP", () =>
{
    using var s = ArchiveSession.Open(Path.Combine(root, "a.zip"));
    Console.WriteLine($"      格式={s.FormatName} 条目={s.Items.Count}");
    foreach (var i in s.Items) Console.WriteLine($"      {i.Path}  {i.Size}");
});

Check("解压 ZIP", () =>
{
    using var s = ArchiveSession.Open(Path.Combine(root, "a.zip"));
    s.Extract(Path.Combine(root, "out-zip"), null, null, default);
    string f = Path.Combine(root, "out-zip", "源文件", "中文目录", "测试.txt");
    if (!File.Exists(f)) throw new Exception("文件没出来: " + f);
    if (new FileInfo(f).Length != 5003) throw new Exception("大小不对");
});

Check("创建 TAR.GZ", () =>
{
    Creator.Create(new[] { src }, Path.Combine(root, "a.tar.gz"), OutFormat.TarGz, 2, null, default);
});

Check("读取 TAR.GZ", () =>
{
    using var s = ArchiveSession.Open(Path.Combine(root, "a.tar.gz"));
    Console.WriteLine($"      格式={s.FormatName} 条目={s.Items.Count}");
});

Check("创建 GZ", () =>
{
    Creator.Create(new[] { Path.Combine(src, "你好.txt") }, Path.Combine(root, "a.gz"), OutFormat.Gz, 2, null, default);
});

Check("安全：路径穿越拦截", () =>
{
    try { Safety.Resolve(root, "../../evil.txt"); throw new Exception("居然放过了"); }
    catch (InvalidOperationException) { }
});

Check("解析真实 APK", () =>
{
    string apk = @"C:\Users\Administrator\Downloads\pavo_326106.apk";
    if (!File.Exists(apk)) { Console.WriteLine("      没有样本，跳过"); return; }
    var info = Quiddre.Core.Formats.ApkInspector.Inspect(apk);
    Console.WriteLine($"      包名={info.Package}");
    Console.WriteLine($"      版本={info.VersionName} ({info.VersionCode})");
    Console.WriteLine($"      名称={info.AppLabel}");
    Console.WriteLine($"      SDK={info.MinSdk}/{info.TargetSdk}  权限={info.Permissions.Count} 项");
    Console.WriteLine($"      入口={info.MainActivity}");
    if (info.Errors.Length > 0) Console.WriteLine("      提示=" + info.Errors);
    if (info.Package.Length == 0) throw new Exception("包名没解析出来");
});

Console.WriteLine("完成，输出在 " + root);
