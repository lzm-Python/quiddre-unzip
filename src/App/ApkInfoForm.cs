using System.Drawing;
using System.Windows.Forms;
using Quiddre.Core.Formats;

namespace Quiddre.App;

public sealed class ApkInfoForm : Form
{
    public ApkInfoForm(ApkInfo info)
    {
        Text = "APK 应用信息";
        Width = 620;
        Height = 560;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 9F);

        var box = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            Text = Build(info)
        };

        var close = new Button { Text = "关闭", Dock = DockStyle.Bottom, Height = 38, DialogResult = DialogResult.OK };
        Controls.Add(box);
        Controls.Add(close);
        AcceptButton = close;
    }

    private static string Build(ApkInfo i)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("应用名称：" + (i.AppLabel.Length > 0 ? i.AppLabel : "（未解析）"));
        sb.AppendLine("包名：" + i.Package);
        sb.AppendLine("版本：" + i.VersionName + "（versionCode " + i.VersionCode + "）");
        sb.AppendLine("最低系统：" + (i.MinSdk.Length > 0 ? "API " + i.MinSdk : "未声明") +
                      "    目标系统：" + (i.TargetSdk.Length > 0 ? "API " + i.TargetSdk : "未声明"));
        sb.AppendLine("入口 Activity：" + i.MainActivity);
        sb.AppendLine();
        sb.AppendLine($"权限（{i.Permissions.Count} 项）：");
        foreach (var p in i.Permissions) sb.AppendLine("    " + p.Replace("android.permission.", ""));
        if (i.Features.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"硬件特性（{i.Features.Count} 项）：");
            foreach (var f in i.Features) sb.AppendLine("    " + f);
        }
        if (i.Errors.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("解析提示：" + i.Errors);
        }
        return sb.ToString();
    }
}
