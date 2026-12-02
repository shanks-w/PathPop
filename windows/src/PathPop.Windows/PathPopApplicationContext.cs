using System.IO.Pipes;
using System.Text;
using PathPop.Core;

namespace PathPop.Windows;

internal sealed class PathPopApplicationContext : ApplicationContext
{
    private readonly SynchronizationContext _uiContext;
    private readonly JsonAppSettingsStore _settingsStore;
    private readonly Win32HotKeyBackend _hotKeyBackend;
    private readonly GlobalHotKeyController _hotKey;
    private readonly SelectedTextCoordinator _selectionCoordinator;
    private readonly NotifyIcon _trayIcon;
    private readonly Icon _icon;
    private readonly ToolStripMenuItem _shortcutDisplayItem;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _clipboardItem;
    private readonly ToolStripMenuItem _clipboardFallbackToggleItem;
    private readonly ToolStripMenuItem _registerSchemeItem;
    private readonly ToolStripMenuItem _quitItem;
    private readonly Queue<string> _pendingRevealUrls = new();
    private readonly CancellationTokenSource _pipeCts = new();

    private ShortcutSettingsForm? _shortcutForm;
    private bool _allowClipboardFallback;
    private bool _isBusy;
    private bool _isHandlingUrls;

    public PathPopApplicationContext(string? initialRevealUrl)
    {
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        var appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PathPop");
        _settingsStore = new JsonAppSettingsStore(Path.Combine(appDataDir, "settings.json"));
        var settings = _settingsStore.LoadSettings();
        _allowClipboardFallback = settings.AllowClipboardFallback;

        _hotKeyBackend = new Win32HotKeyBackend();
        _hotKey = new GlobalHotKeyController(_settingsStore, _hotKeyBackend);
        _hotKey.Pressed += OnHotKeyPressed;

        _selectionCoordinator = new SelectedTextCoordinator(
            new Win32ForegroundWindowProvider(),
            new UiaSelectedTextSource(),
            new ClipboardFallbackSource());

        _icon = TrayIconFactory.CreateTrayIcon();

        var menu = new ContextMenuStrip();
        _shortcutDisplayItem = new ToolStripMenuItem { Enabled = false };
        _settingsItem = new ToolStripMenuItem("设置快捷键…", null, (_, _) => ShowShortcutSettings());
        _clipboardItem = new ToolStripMenuItem("从剪贴板定位路径", null, (_, _) => RevealFromClipboard());
        _clipboardFallbackToggleItem = new ToolStripMenuItem("允许剪贴板兜底（不支持 UIA 的应用）")
        {
            CheckOnClick = true,
            Checked = _allowClipboardFallback
        };
        _clipboardFallbackToggleItem.CheckedChanged += (_, _) => OnClipboardFallbackToggled();
        _registerSchemeItem = new ToolStripMenuItem("注册 pathpop:// 协议", null, (_, _) => RegisterUrlScheme(showFeedback: true));
        _quitItem = new ToolStripMenuItem("退出 PathPop", null, (_, _) => ExitThread());

        menu.Items.Add(_shortcutDisplayItem);
        menu.Items.Add(_settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_clipboardItem);
        menu.Items.Add(_clipboardFallbackToggleItem);
        menu.Items.Add(_registerSchemeItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_quitItem);

        _trayIcon = new NotifyIcon
        {
            Icon = _icon,
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowShortcutSettings();

        // Register user-level pathpop:// URL scheme silently on startup.
        UrlSchemeRegistrar.EnsureRegistered(out _);

        string? hotKeyFailure = null;
        try
        {
            _hotKey.RegisterCurrent();
        }
        catch (HotKeyRegistrationException ex)
        {
            hotKeyFailure = ex.Detail;
        }

        RefreshShortcutDisplay();
        StartIpcPipeServer();

        if (!string.IsNullOrWhiteSpace(initialRevealUrl))
        {
            EnqueueRevealUrl(initialRevealUrl);
        }
        else if (hotKeyFailure is not null)
        {
            ShowAlert(
                "全局热键不可用",
                $"{hotKeyFailure}\n\n当前设置：{_hotKey.Shortcut.DisplayName}。请在托盘菜单中选择“设置快捷键…”重新录制或恢复默认。仍可使用“从剪贴板定位路径”。",
                MessageBoxIcon.Warning);
        }
    }

    private void RefreshShortcutDisplay()
    {
        var name = _hotKey.Shortcut.DisplayName;
        _shortcutDisplayItem.Text = _hotKey.IsRegistered
            ? $"定位选中文本：{name}"
            : $"快捷键不可用：{name}";

        var tooltip = _hotKey.IsRegistered
            ? $"PathPop · 选中路径后按 {name} 定位"
            : $"PathPop · 快捷键 {name} 不可用";
        // NotifyIcon.Text is limited to 63 chars on older Windows shells.
        _trayIcon.Text = tooltip.Length <= 63 ? tooltip : tooltip[..63];
    }

    private void OnHotKeyPressed()
    {
        if (_shortcutForm is { Visible: true, IsRecording: true })
        {
            _shortcutForm.RecordCurrentShortcutIfNeeded();
            return;
        }

        RevealSelection();
    }

    private void OnClipboardFallbackToggled()
    {
        _allowClipboardFallback = _clipboardFallbackToggleItem.Checked;
        var current = _settingsStore.LoadSettings();
        _settingsStore.SaveSettings(current with { AllowClipboardFallback = _allowClipboardFallback });
    }

    private void ShowShortcutSettings()
    {
        if (_isBusy)
        {
            return;
        }

        _shortcutForm ??= new ShortcutSettingsForm(_hotKey, RefreshShortcutDisplay);
        _shortcutForm.Present();
    }

    private void RegisterUrlScheme(bool showFeedback)
    {
        if (UrlSchemeRegistrar.EnsureRegistered(out var error))
        {
            if (showFeedback)
            {
                ShowAlert(
                    "协议已注册",
                    "已注册 pathpop:// 协议（仅当前用户，无需管理员权限）。\n\n支持通过 pathpop://reveal?path=... 在资源管理器中高亮定位本地文件。",
                    MessageBoxIcon.Information);
            }
        }
        else if (showFeedback)
        {
            ShowAlert("协议注册失败", $"无法注册 pathpop:// 协议：{error}", MessageBoxIcon.Warning);
        }
    }

    private void RevealSelection()
    {
        if (_isBusy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            var capture = _selectionCoordinator.Capture(_allowClipboardFallback);
            if (capture.IsSuccess && !string.IsNullOrEmpty(capture.Text))
            {
                RevealPathInText(capture.Text);
            }
            else
            {
                ShowCaptureFailure(capture.FailureKind ?? SelectionFailureKind.SelectionUnavailable);
            }
        }
        finally
        {
            SetBusy(false);
            ProcessPendingRevealUrls();
        }
    }

    private void RevealFromClipboard()
    {
        if (_isBusy)
        {
            return;
        }

        string? text = null;
        try
        {
            if (Clipboard.ContainsText())
            {
                text = Clipboard.GetText();
            }
        }
        catch
        {
            // Handled below
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            ShowAlert(
                "剪贴板没有文本",
                "请先复制一段包含本地路径的文字，再使用此菜单。\n\n解析路径：无。",
                MessageBoxIcon.Warning);
            return;
        }

        SetBusy(true);
        try
        {
            RevealPathInText(text);
        }
        finally
        {
            SetBusy(false);
            ProcessPendingRevealUrls();
        }
    }

    private void EnqueueRevealUrl(string url)
    {
        if (!url.StartsWith("pathpop://", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _pendingRevealUrls.Enqueue(url);
        ProcessPendingRevealUrls();
    }

    private void ProcessPendingRevealUrls()
    {
        if (_isBusy || _isHandlingUrls)
        {
            return;
        }

        _isHandlingUrls = true;
        try
        {
            while (_pendingRevealUrls.Count > 0)
            {
                var rawUrl = _pendingRevealUrls.Dequeue();
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var result = PathExtractor.ExtractFromRevealUrl(rawUrl, home, PathExists);
                if (result.FailureKind == PathExtractFailureKind.NoPathFound)
                {
                    ShowAlert("无效的 PathPop 链接", "请提供一个有效的本地路径。", MessageBoxIcon.Warning);
                }
                else
                {
                    PresentRevealResult(result);
                }
            }
        }
        finally
        {
            _isHandlingUrls = false;
        }
    }

    private void RevealPathInText(string text)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var result = PathExtractor.Extract(text, home, PathExists);
        PresentRevealResult(result, text);
    }

    private void PresentRevealResult(PathExtractResult result, string selectedText = "")
    {
        if (result.IsSuccess && !string.IsNullOrEmpty(result.Path))
        {
            RevealInExplorerOrAlert(result.Path);
            return;
        }

        switch (result.FailureKind)
        {
            case PathExtractFailureKind.ConfirmationRequired:
                ConfirmAndReveal(result.Candidates);
                break;

            case PathExtractFailureKind.EmptyText:
                ShowAlert("没有选中文本", "请选中包含本地路径的文字后重试。\n\n解析路径：无。", MessageBoxIcon.Warning);
                break;

            case PathExtractFailureKind.NoPathFound:
                var preview = selectedText.Length > 500 ? selectedText[..500] : selectedText;
                ShowAlert(
                    "没有找到本地路径",
                    $"支持盘符路径（如 C:\\... 或 C:/...）、~\\、%USERPROFILE%\\、本地 WSL 路径及 file:///C:/...。\n\n解析路径：无。\n选中文本：{preview}",
                    MessageBoxIcon.Warning);
                break;

            case PathExtractFailureKind.PathsDoNotExist:
                var shown = string.Join(Environment.NewLine, result.Candidates.Take(12));
                var extra = result.Candidates.Count > 12
                    ? $"{Environment.NewLine}（另有 {result.Candidates.Count - 12} 个候选未显示）"
                    : string.Empty;
                ShowAlert(
                    "路径不存在或无法访问",
                    $"未找到可定位的文件或文件夹，请确认路径和访问权限。\n\n解析出的路径（按尝试顺序）：\n{shown}{extra}",
                    MessageBoxIcon.Warning);
                break;
        }
    }

    private void ConfirmAndReveal(IReadOnlyList<string> candidates)
    {
        if (candidates.Count == 0)
        {
            return;
        }

        using var form = new PathConfirmationForm(candidates);
        if (form.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        var chosen = form.SelectedPath;
        if (!PathExists(chosen))
        {
            ShowAlert("路径已不存在或无法访问", chosen, MessageBoxIcon.Warning);
            return;
        }

        RevealInExplorerOrAlert(chosen);
    }

    private void RevealInExplorerOrAlert(string path)
    {
        if (!ExplorerRevealer.Reveal(path, out var error))
        {
            ShowAlert("无法在资源管理器中定位", $"{path}\n\n{error}", MessageBoxIcon.Warning);
        }
    }

    private void ShowCaptureFailure(SelectionFailureKind failure)
    {
        var (title, detail) = failure switch
        {
            SelectionFailureKind.FrontmostWindowChanged => (
                "选中文本所在窗口已切换",
                "请保持原窗口在前台，选中文字后重新按快捷键。"),
            SelectionFailureKind.SelectionUnavailable => (
                "当前应用不支持直接读取选中文字",
                "请手动复制路径后点击托盘菜单“从剪贴板定位路径”。\n\n也可以在托盘菜单中勾选“允许剪贴板兜底”，让 PathPop 在此类应用中自动备份并恢复剪贴板。"),
            SelectionFailureKind.ClipboardFallbackFailed => (
                "剪贴板兜底读取失败",
                "无法读取当前窗口选中的文本（若目标窗口以管理员权限运行，普通权限的 PathPop 无法向其发送按键）。请手动复制后使用“从剪贴板定位路径”。"),
            _ => (
                "没有选中文字",
                "请先选中包含完整路径的文字，再按快捷键；也可以手动复制后使用“从剪贴板定位路径”。")
        };

        ShowAlert(title, detail + "\n\n解析路径：无（未开始解析）。", MessageBoxIcon.Warning);
    }

    private void ShowAlert(string title, string detail, MessageBoxIcon icon)
    {
        MessageBox.Show(detail, $"PathPop · {title}", MessageBoxButtons.OK, icon);
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        _settingsItem.Enabled = !busy;
        _clipboardItem.Enabled = !busy;
        _clipboardFallbackToggleItem.Enabled = !busy;
        _registerSchemeItem.Enabled = !busy;
        _quitItem.Enabled = !busy;
    }

    private void StartIpcPipeServer()
    {
        _ = Task.Run(async () =>
        {
            while (!_pipeCts.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        Program.IpcPipeName,
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(_pipeCts.Token).ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var line = await reader.ReadLineAsync(_pipeCts.Token).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        _uiContext.Post(_ => EnqueueRevealUrl(line.Trim()), null);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(200).ConfigureAwait(false);
                }
            }
        });
    }

    private static bool PathExists(string path) => File.Exists(path) || Directory.Exists(path);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _pipeCts.Cancel();
            _pipeCts.Dispose();
            _hotKey.Unregister();
            _hotKeyBackend.Dispose();
            _shortcutForm?.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _icon.Dispose();
        }

        base.Dispose(disposing);
    }
}
