using System.Runtime.InteropServices;
using PathPop.Core;

namespace PathPop.Windows;

/// <summary>
/// Settings dialog for recording, validating, and saving the global hotkey.
/// </summary>
internal sealed class ShortcutSettingsForm : Form
{
    private readonly GlobalHotKeyController _hotKey;
    private readonly Action _onChanged;
    private readonly Label _shortcutLabel;
    private readonly Label _statusLabel;
    private readonly Button _recordButton;

    public bool IsRecording { get; private set; }

    public ShortcutSettingsForm(GlobalHotKeyController hotKey, Action onChanged)
    {
        _hotKey = hotKey;
        _onChanged = onChanged;

        Text = "PathPop · 设置快捷键";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;
        ClientSize = new Size(460, 250);
        Font = new Font("Microsoft YaHei UI", 9.5f);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20),
            ColumnCount = 1,
            RowCount = 5
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var title = new Label
        {
            Text = "定位选中文本的全局快捷键",
            Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        };

        _shortcutLabel = new Label
        {
            Text = _hotKey.Shortcut.DisplayName,
            Font = new Font("Segoe UI", 20f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8)
        };

        var help = new Label
        {
            Text = "至少包含 Ctrl / Alt / Win 中的一个修饰键，可搭配 Shift。复制、粘贴、关闭等常用组合不可用。按 Esc 取消录制。",
            AutoSize = true,
            MaximumSize = new Size(416, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 0, 0, 8)
        };

        _statusLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(416, 0),
            MinimumSize = new Size(0, 32),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 0, 0, 8)
        };

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            WrapContents = false
        };

        _recordButton = new Button
        {
            Text = "录制",
            AutoSize = true,
            Padding = new Padding(10, 4, 10, 4)
        };
        _recordButton.Click += (_, _) => ToggleRecording();

        var restoreButton = new Button
        {
            Text = "恢复默认",
            AutoSize = true,
            Padding = new Padding(10, 4, 10, 4),
            Margin = new Padding(8, 0, 0, 0)
        };
        restoreButton.Click += (_, _) => ApplyShortcut(HotKeyShortcut.Default);

        var doneButton = new Button
        {
            Text = "完成",
            AutoSize = true,
            Padding = new Padding(12, 4, 12, 4),
            Margin = new Padding(120, 0, 0, 0)
        };
        doneButton.Click += (_, _) =>
        {
            CancelRecording();
            Hide();
        };

        buttonPanel.Controls.Add(_recordButton);
        buttonPanel.Controls.Add(restoreButton);
        buttonPanel.Controls.Add(doneButton);

        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(_shortcutLabel, 0, 1);
        layout.Controls.Add(help, 0, 2);
        layout.Controls.Add(_statusLabel, 0, 3);
        layout.Controls.Add(buttonPanel, 0, 4);

        Controls.Add(layout);

        FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                CancelRecording();
                Hide();
            }
        };

        Deactivate += (_, _) => CancelRecording();
        RefreshDisplay();
        SetStatus(IdleMessage);
    }

    public void Present()
    {
        RefreshDisplay();
        if (!IsRecording)
        {
            SetStatus(IdleMessage);
        }

        if (!Visible)
        {
            Show();
        }

        Activate();
        BringToFront();
    }

    public void RecordCurrentShortcutIfNeeded()
    {
        if (IsRecording && Visible)
        {
            ApplyShortcut(_hotKey.Shortcut);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!IsRecording)
        {
            return base.ProcessCmdKey(ref msg, keyData);
        }

        var keyCode = (uint)(keyData & Keys.KeyCode);
        var modifiers = HotKeyModifiers.None;
        if ((keyData & Keys.Control) != 0) modifiers |= HotKeyModifiers.Control;
        if ((keyData & Keys.Alt) != 0) modifiers |= HotKeyModifiers.Alt;
        if ((keyData & Keys.Shift) != 0) modifiers |= HotKeyModifiers.Shift;
        if (IsKeyDown(HotKeyShortcut.VkLWin) || IsKeyDown(HotKeyShortcut.VkRWin))
        {
            modifiers |= HotKeyModifiers.Win;
        }

        var result = HotKeyShortcut.EvaluateRecording(keyCode, modifiers);
        switch (result.Kind)
        {
            case HotKeyRecordingKind.Cancelled:
                CancelRecording();
                break;
            case HotKeyRecordingKind.Ignored:
                break;
            case HotKeyRecordingKind.Invalid:
                SetStatus(HotKeyShortcut.GetValidationDetail(result.Error!.Value), isError: true);
                break;
            case HotKeyRecordingKind.Shortcut:
                ApplyShortcut(result.Shortcut!);
                break;
        }

        return true;
    }

    private string IdleMessage => _hotKey.IsRegistered
        ? "点击“录制”，按下组合键后立即保存。"
        : "当前快捷键未注册，请重新录制或恢复默认。";

    private void ToggleRecording()
    {
        if (IsRecording)
        {
            CancelRecording();
            return;
        }

        IsRecording = true;
        _recordButton.Text = "取消录制";
        SetStatus("正在录制… 请按下组合键，或按 Esc 取消。");
    }

    private void StopRecording()
    {
        IsRecording = false;
        _recordButton.Text = "录制";
    }

    private void CancelRecording()
    {
        if (!IsRecording)
        {
            return;
        }

        StopRecording();
        SetStatus("已取消录制，快捷键未更改。");
    }

    private void ApplyShortcut(HotKeyShortcut shortcut)
    {
        StopRecording();
        try
        {
            _hotKey.Register(shortcut);
            SetStatus($"已保存 {_hotKey.Shortcut.DisplayName}，立即生效。");
        }
        catch (HotKeyRegistrationException ex)
        {
            SetStatus(
                _hotKey.IsRegistered
                    ? "未能更改快捷键，原快捷键仍可使用。"
                    : "全局快捷键不可用，请重新录制或恢复默认。",
                isError: true);
            MessageBox.Show(this, ex.Detail, "PathPop · 快捷键设置失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        RefreshDisplay();
        _onChanged();
    }

    private void RefreshDisplay()
    {
        _shortcutLabel.Text = _hotKey.Shortcut.DisplayName;
    }

    private void SetStatus(string text, bool isError = false)
    {
        _statusLabel.Text = text;
        _statusLabel.ForeColor = isError ? Color.Firebrick : SystemColors.GrayText;
    }

    private static bool IsKeyDown(uint vk) => (GetAsyncKeyState((int)vk) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
