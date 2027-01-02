using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Quiddre.Unzip.Ui;

public partial class PasswordWindow : Window
{
    private string? _result;

    public PasswordWindow()
    {
        InitializeComponent();
        Opened += (_, _) => Pwd.Focus();
    }

    /// <summary>弹一次密码框；用户取消就返回 null，调用方据此放弃打开。</summary>
    public static async Task<string?> AskAsync(Window owner, string archiveName)
    {
        var w = new PasswordWindow();
        w.Hint.Text = "「" + archiveName + "」设了密码，输入后点解锁。";
        await w.ShowDialog(owner);
        return w._result;
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        _result = Pwd.Text;
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        _result = null;
        Close();
    }
}
