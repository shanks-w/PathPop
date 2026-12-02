namespace PathPop.Core;

public interface IHotKeyBackend
{
    event Action? Pressed;
    void Register(HotKeyShortcut shortcut);
    void Unregister();
}

public interface IHotKeyPreferences
{
    HotKeyShortcut Load();
    void Save(HotKeyShortcut shortcut);
}

public enum HotKeyRegistrationErrorKind
{
    InvalidShortcut,
    RegisterFailed,
    UnregisterFailed,
    RollbackFailed
}

public sealed class HotKeyRegistrationException : Exception
{
    public HotKeyRegistrationErrorKind Kind { get; }
    public int Win32ErrorCode { get; }
    public string Detail { get; }

    public HotKeyRegistrationException(HotKeyRegistrationErrorKind kind, string detail, int win32ErrorCode = 0)
        : base(detail)
    {
        Kind = kind;
        Detail = detail;
        Win32ErrorCode = win32ErrorCode;
    }
}

/// <summary>
/// Transactional global hotkey controller matching macOS PathPop's rollback guarantees.
/// </summary>
public sealed class GlobalHotKeyController
{
    private readonly IHotKeyPreferences _preferences;
    private readonly IHotKeyBackend _backend;

    public HotKeyShortcut Shortcut { get; private set; }
    public bool IsRegistered { get; private set; }
    public event Action? Pressed;

    public GlobalHotKeyController(IHotKeyPreferences preferences, IHotKeyBackend backend)
    {
        _preferences = preferences;
        _backend = backend;
        Shortcut = preferences.Load();
        _backend.Pressed += () => Pressed?.Invoke();
    }

    public void RegisterCurrent()
    {
        var validationError = Shortcut.Validate();
        if (validationError is not null)
        {
            Shortcut = HotKeyShortcut.Default;
        }

        if (IsRegistered)
        {
            return;
        }

        _backend.Register(Shortcut);
        IsRegistered = true;
    }

    public void Register(HotKeyShortcut next)
    {
        var validationError = next.Validate();
        if (validationError is not null)
        {
            throw new HotKeyRegistrationException(
                HotKeyRegistrationErrorKind.InvalidShortcut,
                HotKeyShortcut.GetValidationDetail(validationError.Value));
        }

        if (IsRegistered && Shortcut == next)
        {
            return;
        }

        var previous = Shortcut;
        var wasRegistered = IsRegistered;

        if (wasRegistered)
        {
            try
            {
                _backend.Unregister();
                IsRegistered = false;
            }
            catch (HotKeyRegistrationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new HotKeyRegistrationException(
                    HotKeyRegistrationErrorKind.UnregisterFailed,
                    $"注销原快捷键 {previous.DisplayName} 失败：{ex.Message}");
            }
        }

        try
        {
            _backend.Register(next);
            Shortcut = next;
            IsRegistered = true;
            _preferences.Save(next);
        }
        catch (HotKeyRegistrationException regEx)
        {
            if (wasRegistered)
            {
                try
                {
                    _backend.Register(previous);
                    Shortcut = previous;
                    IsRegistered = true;
                }
                catch (HotKeyRegistrationException rollbackEx)
                {
                    IsRegistered = false;
                    throw new HotKeyRegistrationException(
                        HotKeyRegistrationErrorKind.RollbackFailed,
                        $"{regEx.Detail}\n\n尝试恢复原快捷键 {previous.DisplayName} 也失败：{rollbackEx.Detail}",
                        rollbackEx.Win32ErrorCode);
                }

                throw new HotKeyRegistrationException(
                    HotKeyRegistrationErrorKind.RegisterFailed,
                    $"{regEx.Detail}\n\n已恢复原快捷键 {previous.DisplayName}。",
                    regEx.Win32ErrorCode);
            }

            throw;
        }
    }

    public void Unregister()
    {
        if (!IsRegistered)
        {
            return;
        }

        _backend.Unregister();
        IsRegistered = false;
    }
}
