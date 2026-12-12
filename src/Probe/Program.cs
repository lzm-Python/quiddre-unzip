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
Directory.CreateDirectory(Path.Combine(src, "空文件夹"));   // 空目录也要能打进去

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

Check("QUP：创建包", () =>
{
    using var w = new Quiddre.Core.Formats.QuP.QuPWriter();
    w.AddDirectory(src);
    w.Add("随机的.bin", Rand(200_000));
    w.Add("空.txt", Array.Empty<byte>());
    w.BuildTo(Path.Combine(root, "csharp.qup"));
    try { File.Copy(Path.Combine(root, "csharp.qup"), @"C:\Users\Administrator\AppData\Local\Temp\qzw-test\fromcs.qup", true); } catch { }
});
Check("QUP：级别 0 = 只存不压", () =>
{
    string p = Path.Combine(root, "store.qup");
    Creator.Create(new[] { Path.Combine(src, "你好.txt") }, p, OutFormat.QuP, 0, null, default);
    var r = Quiddre.Core.Formats.QuP.QuPReader.Open(p);
    foreach (var e in r.Entries)
        if (e.Method != Quiddre.Core.Formats.QuP.QuPFormat.MethodStore) throw new Exception("应该全 store，实际 method=" + e.Method);
    var d = r.Read(r.Entries[0]);
    if (d.Length != 60003) throw new Exception("大小不对");
    Console.WriteLine($"      只存不压：{new FileInfo(p).Length} B，method 全是 0");
});

Check("QUP：读回自查", () =>
{
    var r = Quiddre.Core.Formats.QuP.QuPReader.Open(Path.Combine(root, "csharp.qup"));
    Console.WriteLine($"      块数={r.BlockCount} 条目={r.Entries.Count}");
    foreach (var e in r.Entries)
    {
        var d = r.Read(e);
        Console.WriteLine($"      {e.Name}  {d.Length} B  method={e.Method}  crc={(r.Verify(e, d) ? "ok" : "BAD")}");
        if (!r.Verify(e, d)) throw new Exception("校验失败 " + e.Name);
    }
    var empty = r.Entries.First(x => x.Name == "空.txt");
    if (r.Read(empty).Length != 0) throw new Exception("空文件读出来不对");
});

Check("QUP：中文与跨块", () =>
{
    using var w = new Quiddre.Core.Formats.QuP.QuPWriter();
    var big = new byte[9 * 1024 * 1024];
    for (int i = 0; i < big.Length; i++) big[i] = (byte)((i % 1000 < 700) ? (i % 13) : ((i * 7) & 0xFF));
    w.Add("中文目录/深层/跨块.bin", big);
    w.Add("中文目录/小.txt", Encoding.UTF8.GetBytes("你好世界"));
    w.BuildTo(Path.Combine(root, "big.qup"));
    var r = Quiddre.Core.Formats.QuP.QuPReader.Open(Path.Combine(root, "big.qup"));
    if (r.BlockCount < 2) throw new Exception("9MB 应该切成多块，实际 " + r.BlockCount);
    var b = r.Read(r.Entries.First(x => x.Name.EndsWith("跨块.bin")));
    for (int i = 0; i < big.Length; i++) if (b[i] != big[i]) throw new Exception("跨块内容第 " + i + " 字节不一致");
    Console.WriteLine($"      块数={r.BlockCount}  9MB 往返一致");
});

Check("QUP：读 JS 造的包（跨实现）", () =>
{
    string p = @"C:\Users\Administrator\AppData\Local\Temp\qzw-test\fromjs.qup";
    if (!File.Exists(p)) { Console.WriteLine("      没有 js 造的样本，跳过"); return; }
    var r = Quiddre.Core.Formats.QuP.QuPReader.Open(p);
    Console.WriteLine($"      块数={r.BlockCount} 条目={r.Entries.Count}");
    foreach (var e in r.Entries)
    {
        var d = r.Read(e);
        Console.WriteLine($"      {e.Name}  {d.Length} B  method={e.Method}  crc={(r.Verify(e, d) ? "ok" : "BAD")}");
        if (!r.Verify(e, d)) throw new Exception("校验失败 " + e.Name);
    }
    var noise = r.Entries.First(x => x.Name == "pure-noise.bin");
    if (r.Read(noise).Length != 500000) throw new Exception("噪声文件长度不对");
    var txt = r.Entries.First(x => x.Name == "说明.txt");
    if (Encoding.UTF8.GetString(r.Read(txt)).IndexOf("跨实现测试") < 0) throw new Exception("中文内容不对");
});

Check("QUP：桌面版创建 → 打开 → 解压", () =>
{
    string qup = Path.Combine(root, "out.qup");
    Creator.Create(new[] { src }, qup, OutFormat.QuP, 2, null, default);
    using var s = ArchiveOpener.Open(qup);
    Console.WriteLine($"      格式={s.FormatName} 条目={s.Items.Count} 体积={new FileInfo(qup).Length} B");
    foreach (var i in s.Items.Where(x => x.Path.Contains("测试")).OrderBy(x => x.Path))
        Console.WriteLine($"      {i.Path}  {i.Size} B");
    s.Extract(Path.Combine(root, "out-qup"), null, null, default);
    string f = Path.Combine(root, "out-qup", "源文件", "中文目录", "测试.txt");
    if (!File.Exists(f)) throw new Exception("没解出来: " + f);
    if (new FileInfo(f).Length != 5003) throw new Exception("大小不对");
    if (!File.Exists(Path.Combine(root, "out-qup", "源文件", "你好.txt"))) throw new Exception("中文文件名丢了");
});

Check("QUP：按魔数认出来（改扩展名也不怕）", () =>
{
    string masq = Path.Combine(root, "伪装.bin");
    File.Copy(Path.Combine(root, "out.qup"), masq, true);
    var fmt = FormatDb.Resolve(masq);
    if (fmt.Kind != ReaderKind.QuP) throw new Exception("没认出来，认成了 " + fmt.Name);
    using var s = ArchiveOpener.Open(masq);
    if (s.Items.Count == 0) throw new Exception("打不开");
});

Console.WriteLine("完成，输出在 " + root);

static byte[] Rand(int n)
{
    var b = new byte[n];
    uint s = 1234567;
    for (int i = 0; i < n; i++)
    {
        s += 0x6D2B79F5u;
        uint t = s;
        t = (t ^ (t >> 15)) * (t | 1);
        t ^= t + (t ^ (t >> 7)) * (t | 61);
        b[i] = (byte)((t ^ (t >> 14)) & 0xFF);
    }
    return b;
}
