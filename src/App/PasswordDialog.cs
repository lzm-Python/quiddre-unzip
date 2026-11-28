using System.Drawing;
using System.Windows.Forms;

namespace Quiddre.App;

public sealed class PasswordDialog : Form
{
    private readonly TextBox _box = new();

    private PasswordDialog(string fileName)
    {
        Text = "需要密码";
        Width = 420;
        Height = 170;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Microsoft YaHei UI", 9F);

        var tip = new Label
        {
            Text = $"{fileName}\n这个压缩包已加密，请输入密码：",
            Left = 16, Top = 12, Width = 380, Height = 48
        };
        _box.Left = 16; _box.Top = 64; _box.Width = 372;
        _box.UseSystemPasswordChar = true;

        var ok = new Button { Text = "确定", Left = 220, Top = 98, Width = 80, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", Left = 308, Top = 98, Width = 80, DialogResult = DialogResult.Cancel };

        Controls.AddRange(new Control[] { tip, _box, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;
    }

    public static string? Ask(IWin32Window owner, string fileName)
    {
        using var dlg = new PasswordDialog(fileName);
        return dlg.ShowDialog(owner) == DialogResult.OK ? dlg._box.Text : null;
    }
}
