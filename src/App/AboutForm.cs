using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Quiddre.App;

/// <summary>
/// 关于窗口。除了版本与能力说明，这里也是网页版的入口：在线那份开浏览器，
/// 离线那份是随包发的 网页版.html（同一份单文件，双击也能开）。
/// 1.7.5 起改成跟主窗口同一套卡片 + 胶囊语言，深浅色跟随主窗口。
/// </summary>
public sealed class AboutForm : Form
{
    public const string WebUrl = "https://lzm-python.github.io/quiddre-unzip/";
    public const string OfflineName = "网页版.html";

    private readonly string _ver;
    private readonly Label _offlineNote = new();
    private readonly Card _cardWhat = new();
    private readonly Card _cardWeb = new();

    public AboutForm()
    {
        // 用本程序集自己的版本号，从本程序开、从别处调，显示的都是这一个
        var av = typeof(AboutForm).Assembly.GetName().Version;
        _ver = av == null ? Application.ProductVersion.Split('+')[0] : av.ToString(3);

        Text = "关于 Quiddre Unzip";
        ClientSize = new Size(560, 520);
        StartPosition = FormStartPosition.CenterParent;
        // FixedDialog 的标题栏不吃 DWM 沉浸式深色（一直是白的），换成 Sizable 再把尺寸锁死
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Ui.P.Bg;
        Font = Ui.F(9.5f);
        DoubleBuffered = true;

        // ===== 身份区 =====
        var head = new Panel { Bounds = new Rectangle(0, 0, 560, 96), BackColor = Ui.P.Bg };
        head.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var tile = new Rectangle(20, 24, 48, 48);
            Ui.GradientRound(g, tile, 14,
                Ui.IsDark ? Color.FromArgb(0x2A, 0x27, 0x48) : Color.FromArgb(0xED, 0xEC, 0xFE),
                Ui.IsDark ? Color.FromArgb(0x23, 0x28, 0x38) : Color.FromArgb(0xF9, 0xF7, 0xFF));
            Ui.StrokeRound(g, tile, 14, Ui.AccentLine);
            var logo = VectorIcons.Get("archive", 26, Ui.Accent);
            g.DrawImage(logo, tile.X + 11, tile.Y + 11, 26, 26);
        };

        var title = new Label
        {
            Text = "Quiddre Unzip " + _ver,
            Font = Ui.F(15f, FontStyle.Bold),
            ForeColor = Ui.Ink,
            AutoSize = true,
            Location = new Point(84, 24)
        };
        var sub = new Label
        {
            Text = "免安装解压工具 · 单文件 · 不含广告 · 不联网",
            Font = Ui.F(8.8f),
            ForeColor = Ui.Ink3,
            AutoSize = true,
            Location = new Point(85, 56)
        };
        head.Controls.Add(title);
        head.Controls.Add(sub);

        // ===== 卡一：能做什么 =====
        _cardWhat.Bounds = new Rectangle(20, 100, 520, 146);
        var whatTitle = new Label
        {
            Text = "能做什么",
            Font = Ui.F(10.5f, FontStyle.Bold),
            ForeColor = Ui.Ink,
            AutoSize = true,
            Location = new Point(16, 14)
        };
        _cardWhat.Controls.Add(whatTitle);
        AddSpec(_cardWhat, 44, "压缩", "ZIP / QUP / TAR / TAR.GZ / GZ，文件和文件夹都行");
        AddSpec(_cardWhat, 74, "解压", "常见 50+ 格式，含 7z 极限压缩的大包");
        AddSpec(_cardWhat, 104, "附加", "APK 应用信息、诊断报告、文件关联图标");

        // ===== 卡二：网页版 =====
        _cardWeb.Bounds = new Rectangle(20, 256, 520, 200);
        var webTitle = new Label
        {
            Text = "网页版",
            Font = Ui.F(10.5f, FontStyle.Bold),
            ForeColor = Ui.Ink,
            AutoSize = true,
            Location = new Point(16, 14)
        };
        var webText = new Label
        {
            Text = "浏览器里把包拖进去就能看目录、看内容，也能整包拿出来；解压全在本机，不上传。\r\n" +
                   "认 ZIP / TAR / TAR.GZ / GZ / QUP，7Z 与 RAR 这类回桌面版。需要 Chrome 103+ 或 Edge 110+。",
            Font = Ui.F(8.8f),
            ForeColor = Ui.Ink2,
            Location = new Point(16, 42),
            Size = new Size(488, 56)
        };

        var online = new FlatButton("打开网页版", "open", FlatButton.Kind.Primary) { Height = 34 };
        online.Location = new Point(16, 102);
        online.Click += (_, _) => OpenUrl(WebUrl);

        var offline = new FlatButton("离线网页版", "file", FlatButton.Kind.Soft) { Height = 34 };
        offline.Location = new Point(16 + online.Width + 10, 102);
        offline.Click += (_, _) => OpenOffline();

        var urlNote = new Label
        {
            Text = WebUrl.Replace("https://", ""),
            Font = Ui.F(8.5f),
            ForeColor = Ui.Accent,
            AutoSize = true,
            Location = new Point(16, 148)
        };

        _offlineNote.Font = Ui.F(8.5f);
        _offlineNote.ForeColor = Ui.Ink3;
        _offlineNote.Bounds = new Rectangle(16, 170, 488, 20);

        _cardWeb.Controls.AddRange(new Control[] { webTitle, webText, online, offline, urlNote, _offlineNote });

        // ===== 脚栏 =====
        var footLine = new Panel { Bounds = new Rectangle(20, 468, 520, 1), BackColor = Ui.P.Line };
        var copyright = new Label
        {
            Text = "© 2026 Quiddre (LZM). 永久免费，30 年不闭源。",
            Font = Ui.F(8.5f),
            ForeColor = Ui.Ink3,
            AutoSize = true,
            Location = new Point(20, 482)
        };
        var close = new FlatButton("关闭", null, FlatButton.Kind.Ghost, 84) { Height = 34 };
        close.Location = new Point(560 - 20 - 84, 474);
        close.Click += (_, _) => Close();

        Controls.AddRange(new Control[] { head, _cardWhat, _cardWeb, footLine, copyright, close });

        // FlatButton 不是 IButtonControl，Esc / 回车自己接
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter) { e.Handled = true; Close(); } };

        // 尺寸锁死，看起来还是对话框，但标题栏走 DWM 深色
        MaximumSize = Size;
        MinimumSize = Size;

        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        Shown += (_, _) => ApplyNativeTheme();
        RefreshOfflineNote();
    }

    /// <summary>一行能力说明：左边一枚主色胶囊标签，右边一句灰字。</summary>
    private static void AddSpec(Card host, int y, string tag, string text)
    {
        var badge = new SpecBadge(tag) { Bounds = new Rectangle(16, y + 1, 44, 22) };
        var desc = new Label
        {
            Text = text,
            Font = Ui.F(8.8f),
            ForeColor = Ui.Ink2,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft,
            Bounds = new Rectangle(70, y, 432, 24)
        };
        host.Controls.Add(badge);
        host.Controls.Add(desc);
    }

    /// <summary>主色胶囊小标签，用来标“压缩 / 解压 / 附加”。</summary>
    private sealed class SpecBadge : Control
    {
        public SpecBadge(string text)
        {
            Text = text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Ui.F(8.2f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Ui.FillRound(g, r, Height / 2, Ui.AccentSoft);
            TextRenderer.DrawText(g, Text, Font, r, Ui.Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private void ApplyNativeTheme()
    {
        try
        {
            int on = Ui.IsDark ? 1 : 0;
            DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));
        }
        catch { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyNativeTheme();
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
