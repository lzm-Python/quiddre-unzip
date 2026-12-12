using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Quiddre.Core;

namespace Quiddre.App;

public sealed class CreateForm : Form
{
    private readonly ListBox _files = new();
    private readonly ComboBox _format = new();
    private readonly ComboBox _level = new();
    private readonly TextBox _out = new();
    private readonly Label _hint = new();
    private readonly Button _start = new();
    private CancellationTokenSource? _cts;

    public CreateForm() : this(null) { }

    public CreateForm(IEnumerable<string>? initial)
    {
        Text = "新建压缩包";
        Width = 720;
        Height = 480;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 9F);

        var top = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 8, 12, 0) };
        var btnFile = new Button { Text = "添加文件", Left = 12, Top = 8, Width = 90 };
        var btnDir = new Button { Text = "添加文件夹", Left = 110, Top = 8, Width = 100 };
        var btnDel = new Button { Text = "移除", Left = 218, Top = 8, Width = 70 };
        top.Controls.AddRange(new Control[] { btnFile, btnDir, btnDel });

        _files.Dock = DockStyle.Fill;
        _files.IntegralHeight = false;
        _files.SelectionMode = SelectionMode.MultiExtended;

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 128, Padding = new Padding(12, 6, 12, 8) };
        var l1 = new Label { Text = "格式", Left = 12, Top = 10, Width = 40 };
        _format.Left = 56; _format.Top = 6; _format.Width = 160; _format.DropDownStyle = ComboBoxStyle.DropDownList;
        _format.Items.AddRange(new object[] { "ZIP（兼容优先）", "QUP（自家格式，更小）", "TAR.GZ（Linux）", "TAR（不压缩）", "GZ（单文件）" });
        _format.SelectedIndex = 0;

        var l2 = new Label { Text = "级别", Left = 236, Top = 10, Width = 40 };
        _level.Left = 280; _level.Top = 6; _level.Width = 160; _level.DropDownStyle = ComboBoxStyle.DropDownList;
        _level.Items.AddRange(new object[] { "仅存储（最快）", "快速", "标准", "极限（最小）" });
        _level.SelectedIndex = 2;

        var l3 = new Label { Text = "输出", Left = 12, Top = 46, Width = 40 };
        _out.Left = 56; _out.Top = 42; _out.Width = 520;
        var browse = new Button { Text = "浏览", Left = 584, Top = 40, Width = 90 };

        _start.Text = "开始压缩";
        _start.Left = 470; _start.Top = 80; _start.Width = 100; _start.Height = 32;
        var cancel = new Button { Text = "取消", Left = 584, Top = 80, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };

        _hint.Left = 12; _hint.Top = 84; _hint.Width = 440; _hint.ForeColor = Color.DimGray;

        bottom.Controls.AddRange(new Control[] { l1, _format, l2, _level, l3, _out, browse, _start, cancel, _hint });

        Controls.Add(_files);
        Controls.Add(top);
        Controls.Add(bottom);
        Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 6 });

        if (initial != null)
            foreach (var p in initial)
                if (!_files.Items.Contains(p)) _files.Items.Add(p);

        btnFile.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Multiselect = true, Title = "选择文件" };
            if (dlg.ShowDialog(this) == DialogResult.OK)
                foreach (var f in dlg.FileNames) _files.Items.Add(f);
        };
        btnDir.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "选一个文件夹，里面的东西会连目录一起打包",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = false
            };
            if (dlg.ShowDialog(this) == DialogResult.OK) _files.Items.Add(dlg.SelectedPath);
        };
        btnDel.Click += (_, _) =>
        {
            for (int i = _files.SelectedIndices.Count - 1; i >= 0; i--) _files.Items.RemoveAt(_files.SelectedIndices[i]);
        };
        browse.Click += (_, _) =>
        {
            string ext = _format.SelectedIndex switch { 1 => ".qup", 2 => ".tar.gz", 3 => ".tar", 4 => ".gz", _ => ".zip" };
            using var dlg = new SaveFileDialog { Filter = $"压缩包|*{ext}", FileName = "新建压缩包" + ext };
            if (dlg.ShowDialog(this) == DialogResult.OK) _out.Text = dlg.FileName;
        };
        _start.Click += (_, _) => Start();
    }

    private void Start()
    {
        if (_files.Items.Count == 0) { MessageBox.Show(this, "先添加要压缩的文件或文件夹。", "Quiddre Unzip"); return; }
        if (_out.Text.Trim().Length == 0) { MessageBox.Show(this, "先选择输出路径。", "Quiddre Unzip"); return; }

        OutFormat fmt = _format.SelectedIndex switch
        {
            1 => OutFormat.QuP,
            2 => OutFormat.TarGz,
            3 => OutFormat.Tar,
            4 => OutFormat.Gz,
            _ => OutFormat.Zip
        };
        if (fmt == OutFormat.Gz && _files.Items.Count != 1)
        {
            MessageBox.Show(this, "GZ 只能压缩单个文件。", "Quiddre Unzip");
            return;
        }

        var paths = _files.Items.Cast<object>().Select(o => o.ToString()!).ToList();
        int level = _level.SelectedIndex;
        string outFile = _out.Text.Trim();

        _start.Enabled = false;
        _hint.Text = "正在压缩…";
        _cts = new CancellationTokenSource();

        var progress = new Progress<ProgressInfo>(p => _hint.Text = $"{p.Percent}%  {p.Current}");
        Task.Run(() =>
        {
            try
            {
                Creator.Create(paths, outFile, fmt, level, progress, _cts.Token);
                BeginInvoke(() =>
                {
                    _hint.Text = "完成";
                    MessageBox.Show(this, "压缩完成：" + outFile, "Quiddre Unzip");
                    DialogResult = DialogResult.OK;
                    Close();
                });
            }
            catch (Exception ex)
            {
                BeginInvoke(() =>
                {
                    _hint.Text = "失败";
                    _start.Enabled = true;
                    MessageBox.Show(this, ex.Message, "Quiddre Unzip", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
            }
        });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cts?.Cancel();
        base.OnFormClosing(e);
    }
}
