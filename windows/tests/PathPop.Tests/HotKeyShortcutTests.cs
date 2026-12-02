using System.Text.Json;
using PathPop.Core;
using Xunit;

namespace PathPop.Tests;

public sealed class HotKeyShortcutTests
{
    private sealed class InMemoryPreferences : IHotKeyPreferences
    {
        public HotKeyShortcut Stored { get; private set; } = HotKeyShortcut.Default;
        public int Writes { get; private set; }
        public HotKeyShortcut Load() => Stored;
        public void Save(HotKeyShortcut shortcut)
        {
            Stored = shortcut;
            Writes++;
        }
    }

    private sealed class FakeBackend : IHotKeyBackend
    {
        public event Action? Pressed;
        public List<string> Calls { get; } = [];
        public Queue<bool> RegisterSuccesses { get; } = new();
        public bool FailUnregister { get; set; }
        public HotKeyShortcut? Registered { get; private set; }

        public void Register(HotKeyShortcut shortcut)
        {
            Calls.Add($"register {shortcut.DisplayName}");
            var ok = RegisterSuccesses.Count == 0 || RegisterSuccesses.Dequeue();
            if (!ok)
            {
                throw new HotKeyRegistrationException(
                    HotKeyRegistrationErrorKind.RegisterFailed,
                    $"快捷键 {shortcut.DisplayName} 已被系统或其他应用占用（Win32 错误 1409）。",
                    1409);
            }

            Registered = shortcut;
        }

        public void Unregister()
        {
            Calls.Add("unregister");
            if (FailUnregister)
            {
                throw new HotKeyRegistrationException(
                    HotKeyRegistrationErrorKind.UnregisterFailed,
                    "注销失败",
                    5);
            }

            Registered = null;
        }

        public void TriggerPress() => Pressed?.Invoke();
    }

    [Fact]
    public void ValidatesShortcutsAndFormatsCanonicalOrder()
    {
        Assert.Equal("Ctrl+Alt+R", HotKeyShortcut.Default.DisplayName);
        Assert.Null(HotKeyShortcut.Default.Validate());

        var allMods = new HotKeyShortcut('P', HotKeyModifiers.Supported);
        Assert.Equal("Ctrl+Alt+Shift+Win+P", allMods.DisplayName);
        Assert.Null(allMods.Validate());

        Assert.Equal(HotKeyValidationError.MissingModifier, new HotKeyShortcut('R', HotKeyModifiers.None).Validate());
        Assert.Equal(HotKeyValidationError.ShiftOnly, new HotKeyShortcut('A', HotKeyModifiers.Shift).Validate());
        Assert.Equal(HotKeyValidationError.EscapeReserved, new HotKeyShortcut(HotKeyShortcut.VkEscape, HotKeyModifiers.Control).Validate());
        Assert.Equal(HotKeyValidationError.ModifierOnly, new HotKeyShortcut(HotKeyShortcut.VkControl, HotKeyModifiers.Control).Validate());
        Assert.Equal(HotKeyValidationError.UnsupportedKey, new HotKeyShortcut(0xFFFF, HotKeyModifiers.Control).Validate());

        // Common Windows shortcuts are reserved
        Assert.Equal(HotKeyValidationError.ReservedShortcut, new HotKeyShortcut('C', HotKeyModifiers.Control).Validate());
        Assert.Equal(HotKeyValidationError.ReservedShortcut, new HotKeyShortcut('V', HotKeyModifiers.Control).Validate());
        Assert.Equal(HotKeyValidationError.ReservedShortcut, new HotKeyShortcut(0x73 /* F4 */, HotKeyModifiers.Alt).Validate());
        Assert.Equal(HotKeyValidationError.ReservedShortcut, new HotKeyShortcut('L', HotKeyModifiers.Win).Validate());

        // Recording behavior
        Assert.Equal(HotKeyRecordingKind.Cancelled, HotKeyShortcut.EvaluateRecording(HotKeyShortcut.VkEscape, HotKeyModifiers.None).Kind);
        Assert.Equal(HotKeyRecordingKind.Ignored, HotKeyShortcut.EvaluateRecording(HotKeyShortcut.VkMenu, HotKeyModifiers.Alt).Kind);
        Assert.Equal(HotKeyRecordingKind.Invalid, HotKeyShortcut.EvaluateRecording('C', HotKeyModifiers.Control).Kind);
        var valid = HotKeyShortcut.EvaluateRecording('D', HotKeyModifiers.Alt);
        Assert.Equal(HotKeyRecordingKind.Shortcut, valid.Kind);
        Assert.Equal("Alt+D", valid.Shortcut!.DisplayName);
    }

    [Fact]
    public void DecodesInvalidJsonSafelyToDefault()
    {
        var custom = new HotKeyShortcut('D', HotKeyModifiers.Alt | HotKeyModifiers.Shift);
        Assert.Equal(custom, HotKeyShortcut.DecodeOrDefault(JsonSerializer.Serialize(custom)));

        var unsafeSaved = JsonSerializer.Serialize(new HotKeyShortcut('C', HotKeyModifiers.Control));
        Assert.Equal(HotKeyShortcut.Default, HotKeyShortcut.DecodeOrDefault(unsafeSaved));
        Assert.Equal(HotKeyShortcut.Default, HotKeyShortcut.DecodeOrDefault("not-json"));
        Assert.Equal(HotKeyShortcut.Default, HotKeyShortcut.DecodeOrDefault(null));
    }

    [Fact]
    public void RollsBackPreviousShortcutOnRegistrationConflict()
    {
        var prefs = new InMemoryPreferences();
        var backend = new FakeBackend();
        var controller = new GlobalHotKeyController(prefs, backend);

        controller.RegisterCurrent();
        Assert.True(controller.IsRegistered);
        Assert.Equal(HotKeyShortcut.Default, backend.Registered);
        Assert.Equal(0, prefs.Writes);

        var altD = new HotKeyShortcut('D', HotKeyModifiers.Alt);
        backend.Calls.Clear();
        controller.Register(altD);
        Assert.Equal(["unregister", "register Alt+D"], backend.Calls);
        Assert.Equal(altD, controller.Shortcut);
        Assert.Equal(1, prefs.Writes);

        // Same shortcut is a no-op
        backend.Calls.Clear();
        controller.Register(altD);
        Assert.Empty(backend.Calls);
        Assert.Equal(1, prefs.Writes);

        // Conflict triggers rollback to Alt+D
        var altF6 = new HotKeyShortcut(0x75 /* F6 */, HotKeyModifiers.Alt);
        backend.Calls.Clear();
        backend.RegisterSuccesses.Enqueue(false); // new shortcut fails
        backend.RegisterSuccesses.Enqueue(true);  // rollback succeeds

        var ex = Assert.Throws<HotKeyRegistrationException>(() => controller.Register(altF6));
        Assert.Contains("已恢复原快捷键 Alt+D", ex.Detail);
        Assert.Equal(["unregister", "register Alt+F6", "register Alt+D"], backend.Calls);
        Assert.True(controller.IsRegistered);
        Assert.Equal(altD, controller.Shortcut);
        Assert.Equal(altD, backend.Registered);
        Assert.Equal(1, prefs.Writes);

        var presses = 0;
        controller.Pressed += () => presses++;
        backend.TriggerPress();
        Assert.Equal(1, presses);
    }
}
