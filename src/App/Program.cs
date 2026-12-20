using System.Text;
using System.Windows.Forms;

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

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args));
    }
}
