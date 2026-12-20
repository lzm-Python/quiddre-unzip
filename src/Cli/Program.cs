using System.Text;
using Quiddre.Core;
using Quiddre.Core.Formats.QuP;

namespace Quiddre.Cli;

internal static class Program
{
    private const string Head = "qup —— Quiddre 归档工具";
    private const string Ver = "1.0.0";

    private static int Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }

        if (args.Length == 0 || args[0] is "-h" or "--help" or "help" or "/?")
        {
            Help();
            return args.Length == 0 ? 2 : 0;
        }
        if (args[0] is "-v" or "--version" or "ver")
        {
            Console.WriteLine("qup " + Ver + "  (QUP1)");
            return 0;
        }

        string cmd = args[0].ToLowerInvariant();
        string[] rest = args.Skip(1).ToArray();
        try
        {
            return cmd switch
            {
                "c" or "compress" or "create" => Compress(rest),
                "x" or "extract" or "e" => Extract(rest),
                "l" or "list" => List(rest),
                "t" or "test" => Test(rest),
                "i" or "info" => Info(rest),
                _ => Unknown(cmd)
            };
        }
        catch (FileNotFoundException e) { return Fail("找不到文件：" + e.FileName); }
        catch (InvalidDataException e) { return Fail("包损坏或不是 QUP1：" + e.Message); }
        catch (Exception e) { return Fail(e.Message); }
    }

    private static int Unknown(string cmd)
    {
        Console.Error.WriteLine("不认识的命令：" + cmd);
        Help();
        return 2;
    }

    private static int Fail(string msg)
    {
        Console.Error.WriteLine("出错：" + msg);
        return 1;
    }

    private static void Help()
    {
        Console.WriteLine(Head + "  v" + Ver);
        Console.WriteLine();
        Console.WriteLine("  qup c <包.qup> <文件或目录...>   新建包（目录会连子树一起收进去）");
        Console.WriteLine("  qup l <包.qup>                    列出内容");
        Console.WriteLine("  qup x <包.qup> [目标目录]         解包，不给目录就解到包名同名文件夹");
        Console.WriteLine("  qup t <包.qup>                    校验每个块和每个文件");
        Console.WriteLine("  qup i <包.qup>                    看块表、压缩比、压缩方式分布");
        Console.WriteLine("  qup -v                            版本");
        Console.WriteLine();
        Console.WriteLine("格式规范见 QUP-SPEC.md；任何带 zlib 的平台都能实现读取端。");
        Console.WriteLine("© 2026 Quiddre (LZM). All Rights Reserved.");
    }

    private static int Compress(string[] args)
    {
        if (args.Length < 2) return Fail("用法：qup c <包.qup> <文件或目录...>");
        string outPath = Path.GetFullPath(args[0]);
        if (Directory.Exists(outPath)) return Fail("输出路径是个目录：" + outPath);

        using var w = new QuPWriter();
        for (int i = 1; i < args.Length; i++)
        {
            string src = args[i];
            if (Directory.Exists(src))
            {
                string root = Path.GetFullPath(src).TrimEnd(Path.DirectorySeparatorChar);
                string prefix = Path.GetFileName(root);
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(root, f).Replace('\\', '/');
                    w.Add(prefix + "/" + rel, File.ReadAllBytes(f));
                }
            }
            else if (File.Exists(src))
            {
                w.Add(Path.GetFileName(src), File.ReadAllBytes(src));
            }
            else return Fail("没有这个文件或目录：" + src);
        }
        if (w.Count == 0) return Fail("要压的东西是空的");

        long raw = w.TotalBytes;
        w.BuildTo(outPath);
        long packed = new FileInfo(outPath).Length;

        Console.WriteLine("已压缩 " + w.Count + " 个文件，" + Size(raw) + " → " + Size(packed) +
                          (raw > 0 ? "（" + (100.0 * packed / raw).ToString("0.0") + "%）" : ""));
        Console.WriteLine(outPath);
        return 0;
    }

    private static int Extract(string[] args)
    {
        if (args.Length < 1) return Fail("用法：qup x <包.qup> [目标目录]");
        string pack = Path.GetFullPath(args[0]);
        if (!File.Exists(pack)) return Fail("找不到包：" + pack);

        string dest = args.Length > 1
            ? Path.GetFullPath(args[1])
            : Path.Combine(Path.GetDirectoryName(pack) ?? ".", Path.GetFileNameWithoutExtension(pack));

        using var r = QuPReader.Open(pack);
        Directory.CreateDirectory(dest);

        int ok = 0, bad = 0;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fails = new List<string>();
        foreach (var e in r.Entries)
        {
            string rel = EntryPath.Sanitize(EntryPath.Unique(used, e.Name.Replace('\\', '/')));
            if (rel.Length == 0) { bad++; fails.Add(e.Name + " —— 文件名不合法"); continue; }
            try
            {
                string full = EntryPath.Combine(dest, rel);
                string? dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using (var fs = File.Create(full)) r.ExtractTo(e, fs);
                ok++;
            }
            catch (Exception ex)
            {
                bad++;
                fails.Add(e.Name + " —— " + ex.Message);
            }
        }

        Console.WriteLine("解出 " + ok + " 个文件到 " + dest + (bad > 0 ? "，失败 " + bad + " 个" : ""));
        if (fails.Count > 0)
        {
            string log = Path.Combine(dest, "解压失败清单.txt");
            File.WriteAllLines(log, fails, new UTF8Encoding(true));
            Console.WriteLine("失败清单：" + log);
            return 1;
        }
        return 0;
    }

    private static int List(string[] args)
    {
        if (args.Length < 1) return Fail("用法：qup l <包.qup>");
        string pack = Path.GetFullPath(args[0]);
        using var r = QuPReader.Open(pack);
        long total = 0;
        foreach (var e in r.Entries)
        {
            total += e.Size;
            Console.WriteLine(e.Size.ToString().PadLeft(12) + "  " + e.Name);
        }
        Console.WriteLine(new string('-', 20));
        Console.WriteLine(r.Entries.Count + " 个文件，" + Size(total) + "，" + r.BlockCount + " 块，" + Size(r.Length) + " 包体");
        return 0;
    }

    private static int Test(string[] args)
    {
        if (args.Length < 1) return Fail("用法：qup t <包.qup>");
        string pack = Path.GetFullPath(args[0]);
        using var r = QuPReader.Open(pack);
        long total = 0;
        int bad = 0;
        for (int i = 0; i < r.BlockCount; i++)
        {
            try { total += r.RawBlock(i).Length; }
            catch (Exception ex) { bad++; Console.WriteLine("第 " + (i + 1) + " 块：" + ex.Message); }
        }
        int fileBad = 0;
        foreach (var e in r.Entries)
        {
            try { r.ExtractTo(e, Stream.Null); }
            catch (Exception ex) { fileBad++; Console.WriteLine(e.Name + "：" + ex.Message); }
        }
        if (bad == 0 && fileBad == 0)
        {
            Console.WriteLine("校验通过：" + r.Entries.Count + " 个文件，" + r.BlockCount + " 块，" + Size(total));
            return 0;
        }
        Console.WriteLine("校验失败：坏块 " + bad + " 个，坏文件 " + fileBad + " 个");
        return 1;
    }

    private static int Info(string[] args)
    {
        if (args.Length < 1) return Fail("用法：qup i <包.qup>");
        string pack = Path.GetFullPath(args[0]);
        using var r = QuPReader.Open(pack);
        long raw = 0;
        int deflated = 0, stored = 0;
        foreach (var e in r.Entries)
        {
            raw += e.Size;
            if (e.Method == QuPFormat.MethodDeflate) deflated++; else stored++;
        }

        Console.WriteLine("QUP1  版本 1");
        Console.WriteLine("文件 " + r.Entries.Count + " 个，原始 " + Size(raw));
        Console.WriteLine("块 " + r.BlockCount + " 个，包体 " + Size(r.Length) +
                          (raw > 0 ? "，压缩到 " + (100.0 * r.Length / raw).ToString("0.0") + "%" : ""));
        Console.WriteLine("块大小上限 4 MiB，文件名 UTF-8，路径分隔符 /");
        Console.WriteLine("条目按压缩方式：DEFLATE " + deflated + " 条，原样存储 " + stored + " 条");
        return 0;
    }

    private static string Size(long n)
    {
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        double v = n;
        int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? n + " B" : v.ToString("0.##") + " " + u[i];
    }
}
