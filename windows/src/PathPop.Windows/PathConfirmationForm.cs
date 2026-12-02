namespace PathPop.Windows;

/// <summary>
/// Confirmation dialog shown when PathPop infers a path from a sentence, strips a line suffix,
/// or finds multiple existing candidates. Displays the full untruncated path before revealing.
/// </summary>
internal sealed class PathConfirmationForm : Form
{
    private readonly IReadOnlyList<string> _paths;
    private readonly ComboBox _comboBox;
    private readonly TextBox _fullPathBox;

    public string SelectedPath => _paths[Math.Max(0, _comboBox.SelectedIndex)];

    public PathConfirmationForm(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            throw new ArgumentException("Candidate list must not be empty.", nameof(paths));
        }

        _paths = paths;

        Text = "PathPop";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ShowInTaskbar = false;
        ClientSize = new Size(560, paths.Count > 1 ? 268 : 232);
        Font = new Font("Microsoft YaHei UI", 9.5f);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18),
            ColumnCount = 1,
            RowCount = 5,
            AutoSize = false
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var heading = new Label
        {
            Text = paths.Count > 1 ? "请选择要定位的路径" : "请确认要定位的路径",
            Font = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4)
        };

        var subtitle = new Label
        {
            Text = "以下是根据输入推测的本地路径。确认后只会在资源管理器中高亮定位，不会打开或运行文件。",
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 0, 0, 10)
        };

        _comboBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Top,
            Visible = paths.Count > 1,
            Margin = new Padding(0, 0, 0, 8)
        };
        foreach (var p in paths)
        {
            _comboBox.Items.Add(p);
        }
        _comboBox.SelectedIndex = 0;

        _fullPathBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            Height = 90,
            BackColor = SystemColors.Window,
            Font = new Font("Consolas", 9.5f),
            Text = paths[0]
        };

        _comboBox.SelectedIndexChanged += (_, _) =>
        {
            _fullPathBox.Text = SelectedPath;
        };

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Margin = new Padding(0, 12, 0, 0)
        };

        var confirmButton = new Button
        {
            Text = "在资源管理器中定位",
            DialogResult = DialogResult.OK,
            AutoSize = true,
            Padding = new Padding(10, 4, 10, 4)
        };

        var cancelButton = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            AutoSize = true,
            Padding = new Padding(10, 4, 10, 4),
            Margin = new Padding(0, 0, 8, 0)
        };

        buttonPanel.Controls.Add(confirmButton);
        buttonPanel.Controls.Add(cancelButton);

        AcceptButton = confirmButton;
        CancelButton = cancelButton;

        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(subtitle, 0, 1);
        layout.Controls.Add(_comboBox, 0, 2);
        layout.Controls.Add(_fullPathBox, 0, 3);
        layout.Controls.Add(buttonPanel, 0, 4);

        Controls.Add(layout);
    }
}
