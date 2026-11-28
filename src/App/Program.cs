using System.Text;
using System.Windows.Forms;

namespace Quiddre.App;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Tools.Ensure7za();
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
