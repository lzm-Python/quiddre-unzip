using System.Text;
using System.Windows.Forms;
using Quiddre.Core;

namespace Quiddre.App;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Tools.Ensure7z();

        int sheet = Array.IndexOf(args, "--iconsheet");
        if (sheet >= 0)
        {
            string outFile = sheet + 1 < args.Length
                ? args[sheet + 1]
                : System.IO.Path.Combine(System.IO.Path.GetTempPath(), "iconsheet.png");
            IconSheet.Save(outFile);
            return;
        }

        int cand = Array.IndexOf(args, "--iconcand");
        if (cand >= 0)
        {
            string outFile = cand + 1 < args.Length
                ? args[cand + 1]
                : System.IO.Path.Combine(System.IO.Path.GetTempPath(), "iconcand.png");
            IconCandidates.Save(outFile);
            return;
        }

        int ico = Array.IndexOf(args, "--exportico");
        if (ico >= 0)
        {
            string outFile = ico + 1 < args.Length ? args[ico + 1] : FileIcons.IconPath;
            FileIcons.SaveIco(outFile);
            return;
        }

        int assoc = Array.IndexOf(args, "--assoc");
        if (assoc >= 0)
        {
            bool remove = assoc + 1 < args.Length && args[assoc + 1].Equals("remove", StringComparison.OrdinalIgnoreCase);
            if (remove)
            {
                FileIcons.Remove();
                File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quiddre-assoc.log"), "removed" + Environment.NewLine);
                return;
            }
            var log = FileIcons.Install();
            File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quiddre-assoc.log"),
                string.Join(Environment.NewLine, log) + Environment.NewLine);
            return;
        }

        // 截图/自动化用：--panel create|about 直接拉起单个子窗口，--dark 强制深色
        int panel = Array.IndexOf(args, "--panel");
        if (panel >= 0 && panel + 1 < args.Length)
        {
            string which = args[panel + 1].ToLowerInvariant();
            if (which is "create" or "about")
            {
                ApplicationConfiguration.Initialize();
                Ui.SetDark(Array.IndexOf(args, "--dark") >= 0
                    || (Array.IndexOf(args, "--light") < 0 && Settings.Theme == "dark"));

                Form f;
                if (which == "create")
                {
                    var srcs = new List<string>();
                    for (int i = panel + 2; i < args.Length; i++)
                        if (File.Exists(args[i]) || Directory.Exists(args[i])) srcs.Add(args[i]);
                    var cf = new CreateForm(srcs);
                    cf.AutoStart = Array.IndexOf(args, "--autostart") >= 0;
                    int fmt = Array.IndexOf(args, "--fmt");
                    if (fmt >= 0 && fmt + 1 < args.Length && int.TryParse(args[fmt + 1], out int fi)) cf.FmtIndex = fi;
                    // 密码与分卷要在格式之后设：换格式会走 SyncCapability 把这两项清空
                    int pwd = Array.IndexOf(args, "--pwd");
                    if (pwd >= 0 && pwd + 1 < args.Length) cf.Pwd = args[pwd + 1];
                    int vol = Array.IndexOf(args, "--vol");
                    if (vol >= 0 && vol + 1 < args.Length && int.TryParse(args[vol + 1], out int vi)) cf.VolIndex = vi;
                    f = cf;
                }
                else
                {
                    f = new AboutForm();
                    // 单独拉起给截图用：不挂任务栏的话脚本按 MainWindowHandle 找不到它
                    f.ShowInTaskbar = true;
                }
                Application.Run(f);
                return;
            }
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args));
    }
}
