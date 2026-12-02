using System.Runtime.InteropServices;
using PathPop.Core;

namespace PathPop.Windows;

internal sealed class Win32HotKeyBackend : IHotKeyBackend, IDisposable
{
    private const int HotKeyId = 0x5050; // "PP"
    private const int WmHotKey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private const int ErrorHotKeyAlreadyRegistered = 1409;

    private readonly MessageWindow _window;
    private bool _registered;
    private bool _disposed;

    public event Action? Pressed;

    public Win32HotKeyBackend()
    {
        _window = new MessageWindow(OnWmHotKey);
    }

    public void Register(HotKeyShortcut shortcut)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var modifiers = (uint)shortcut.Modifiers | ModNoRepeat;
        if (!RegisterHotKey(_window.Handle, HotKeyId, modifiers, shortcut.VirtualKey))
        {
            var err = Marshal.GetLastWin32Error();
            var detail = err == ErrorHotKeyAlreadyRegistered
                ? $"快捷键 {shortcut.DisplayName} 已被系统或其他应用占用（Win32 错误 {err}）。请换一个组合。"
                : $"无法注册快捷键 {shortcut.DisplayName}（Win32 错误 {err}）。";
            throw new HotKeyRegistrationException(HotKeyRegistrationErrorKind.RegisterFailed, detail, err);
        }

        _registered = true;
    }

    public void Unregister()
    {
        if (_disposed || !_registered)
        {
            return;
        }

        if (!UnregisterHotKey(_window.Handle, HotKeyId))
        {
            var err = Marshal.GetLastWin32Error();
            throw new HotKeyRegistrationException(
                HotKeyRegistrationErrorKind.UnregisterFailed,
                $"注销当前快捷键失败（Win32 错误 {err}）。",
                err);
        }

        _registered = false;
    }

    private void OnWmHotKey(int id)
    {
        if (id == HotKeyId)
        {
            Pressed?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_registered)
        {
            UnregisterHotKey(_window.Handle, HotKeyId);
            _registered = false;
        }

        _window.DestroyHandle();
        _disposed = true;
    }

    private sealed class MessageWindow : NativeWindow
    {
        private readonly Action<int> _onHotKey;

        public MessageWindow(Action<int> onHotKey)
        {
            _onHotKey = onHotKey;
            CreateHandle(new CreateParams
            {
                Caption = "PathPopHotKeyWindow"
            });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotKey)
            {
                _onHotKey((int)m.WParam);
                return;
            }

            base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);
}
