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
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args));
    }
}
