using Avalonia;

namespace Quiddre.Unzip.Ui;

internal static class Program
{
    /// <summary>命令行参数留一份，截图脚本和"双击关联打开的包"都靠它。</summary>
    public static string[] Args = Array.Empty<string>();

    [STAThread]
    public static void Main(string[] args)
    {
        Args = args;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
