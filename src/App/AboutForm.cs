using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Quiddre.App;

/// <summary>
/// 关于窗口。除了版本与能力说明，这里也是网页版的入口：在线那份开浏览器，
/// 离线那份是随包发的 网页版.html（同一份单文件，双击也能开）。
/// </summary>
public sealed class AboutForm : Form
{
    public const string WebUrl = "https://lzm-python.github.io/quiddre-unzip/";
    public const string OfflineName = "网页版.html";

    private readonly string _ver;
    private readonly Label _offlineNote = new();

    public AboutForm()
    {
        // 用本程序集自己的版本号，从本程序开、从别处调，显示的都是这一个
        var av = typeof(AboutForm).Assembly.GetName().Version;
        _ver = av == null ? Application.ProductVersion.Split('+')[0] : av.ToString(3);
        Text = "关于 Quiddre Unzip";
        ClientSize = new Size(468, 392);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Color.White;
        Font = Ui.F(9f);

        var title = new Label
        {
            Text = "Quiddre Unzip " + _ver,
            Font = Ui.F(13f, FontStyle.Bold),
            ForeColor = Ui.Ink,
            Left = 20, Top = 18, Width = 420, Height = 28
        };
        var sub = new Label
        {
            Text = "免安装解压工具 · 单文件 · 不含广告",
            ForeColor = Ui.Ink3,
            Left = 20, Top = 48, Width = 420, Height = 20
        };
        var body = new Label
        {
            Text = "压缩：ZIP、QUP、TAR、TAR.GZ、GZ（文件、文件夹都行）\r\n" +
                   "解压：常见 50+ 格式，含 7z 极限压缩的大包\r\n" +
                   "附加：APK 应用信息解析、诊断报告、文件关联图标",
            ForeColor = Ui.Ink2,
            Left = 20, Top = 78, Width = 428, Height = 62
        };
        var rule = new Panel { Left = 20, Top = 148, Width = 428, Height = 1, BackColor = Ui.Line };

        var webTitle = new Label
        {
            Text = "网页版",
            Font = Ui.F(10f, FontStyle.Bold),
            ForeColor = Ui.Ink,
            Left = 20, Top = 162, Width = 200, Height = 22
        };
        var webText = new Label
        {
            Text = "浏览器里把包拖进去就能看目录、看内容，也能整包拿出来；解压全在本机，不上传。\r\n" +
                   "认 ZIP / TAR / TAR.GZ / GZ / QUP，7Z 与 RAR 这类回桌面版。需要 Chrome 103+ 或 Edge 110+。",
            ForeColor = Ui.Ink2,
            Left = 20, Top = 186, Width = 428, Height = 44
        };

        var online = new FlatButton("打开网页版", "open", FlatButton.Kind.Primary);
        online.Left = 20; online.Top = 240;
        online.Click += (_, _) => OpenUrl(WebUrl);

        var offline = new FlatButton("离线网页版", "file", FlatButton.Kind.Soft);
        offline.Left = 20 + online.Width + 8; offline.Top = 240;
        offline.Click += (_, _) => OpenOffline();

        var urlNote = new Label
        {
            Text = "在线地址：" + WebUrl.Replace("https://", "") + "（浏览器里打开即可用）",
            ForeColor = Ui.Accent,
            Left = 20, Top = 280, Width = 428, Height = 20
        };

        _offlineNote.ForeColor = Ui.Ink3;
        _offlineNote.Left = 20; _offlineNote.Top = 302; _offlineNote.Width = 428; _offlineNote.Height = 20;

        var close = new FlatButton("关闭", null, FlatButton.Kind.Ghost);
        close.Left = ClientSize.Width - close.Width - 20; close.Top = 336;
        close.Click += (_, _) => Close();

        var foot = new Label
        {
            Text = "© 2026 Quiddre (LZM). 永久免费，30 年不闭源。",
            ForeColor = Ui.Ink3,
            Left = 20, Top = 348, Width = 300, Height = 20
        };

        Controls.AddRange(new Control[] { title, sub, body, rule, webTitle, webText, online, offline, urlNote, _offlineNote, foot, close });
        // FlatButton 不是 IButtonControl，Esc / 回车自己接
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter) { e.Handled = true; Close(); } };

        RefreshOfflineNote();
    }

    private void RefreshOfflineNote()
    {
        string? p = FindOffline();
        _offlineNote.Text = p != null
            ? "离线那份就在程序目录里：" + Path.GetFileName(p)
            : "这份安装没带 " + OfflineName + "，只放在线那份。";
    }

    /// <summary>程序目录里找 网页版.html；没有就返回 null。</summary>
    public static string? FindOffline()
    {
        string[] dirs = { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
        foreach (var d in dirs)
        {
            try
            {
                string p = Path.Combine(d, OfflineName);
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }

    private void OpenOffline()
    {
        string? p = FindOffline();
        if (p == null)
        {
            MessageBox.Show(this,
                "程序目录里没找到 " + OfflineName + "。\n\n" +
                "这一份安装可能只发布了主程序；用上面的“打开网页版”走在线那份，效果一样。",
                "离线网页版", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        OpenUrl(p);
    }

    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "打不开：" + ex.Message, "关于 Quiddre Unzip",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
