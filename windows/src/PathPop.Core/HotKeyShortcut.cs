using System.Text.Json;

namespace PathPop.Core;

[Flags]
public enum HotKeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,     // MOD_ALT
    Control = 0x0002, // MOD_CONTROL
    Shift = 0x0004,   // MOD_SHIFT
    Win = 0x0008,     // MOD_WIN
    Supported = Alt | Control | Shift | Win
}

public enum HotKeyValidationError
{
    MissingModifier,
    ModifierOnly,
    EscapeReserved,
    UnsupportedKey,
    UnsupportedModifiers,
    ShiftOnly,
    ReservedShortcut
}

public enum HotKeyRecordingKind
{
    Cancelled,
    Ignored,
    Invalid,
    Shortcut
}

public sealed record HotKeyRecordingResult(
    HotKeyRecordingKind Kind,
    HotKeyShortcut? Shortcut = null,
    HotKeyValidationError? Error = null)
{
    public static HotKeyRecordingResult Cancelled() => new(HotKeyRecordingKind.Cancelled);
    public static HotKeyRecordingResult Ignored() => new(HotKeyRecordingKind.Ignored);
    public static HotKeyRecordingResult Invalid(HotKeyValidationError error) => new(HotKeyRecordingKind.Invalid, Error: error);
    public static HotKeyRecordingResult FromShortcut(HotKeyShortcut shortcut) => new(HotKeyRecordingKind.Shortcut, Shortcut: shortcut);
}

/// <summary>
/// Pure Windows virtual-key shortcut model and validator (no Win32, registry, or UI access).
/// </summary>
public sealed record HotKeyShortcut(uint VirtualKey, HotKeyModifiers Modifiers)
{
    // Windows Virtual-Key constants
    public const uint VkBack = 0x08;
    public const uint VkTab = 0x09;
    public const uint VkReturn = 0x0D;
    public const uint VkShift = 0x10;
    public const uint VkControl = 0x11;
    public const uint VkMenu = 0x12; // Alt
    public const uint VkEscape = 0x1B;
    public const uint VkSpace = 0x20;
    public const uint VkPageUp = 0x21;
    public const uint VkPageDown = 0x22;
    public const uint VkEnd = 0x23;
    public const uint VkHome = 0x24;
    public const uint VkLeft = 0x25;
    public const uint VkUp = 0x26;
    public const uint VkRight = 0x27;
    public const uint VkDown = 0x28;
    public const uint VkInsert = 0x2D;
    public const uint VkDelete = 0x2E;
    public const uint VkLWin = 0x5B;
    public const uint VkRWin = 0x5C;
    public const uint VkLShift = 0xA0;
    public const uint VkRShift = 0xA1;
    public const uint VkLControl = 0xA2;
    public const uint VkRControl = 0xA3;
    public const uint VkLMenu = 0xA4;
    public const uint VkRMenu = 0xA5;

    public static readonly HotKeyShortcut Default = new('R', HotKeyModifiers.Control | HotKeyModifiers.Alt);

    private static readonly HashSet<uint> ModifierVirtualKeys =
    [
        VkShift, VkControl, VkMenu, VkLWin, VkRWin,
        VkLShift, VkRShift, VkLControl, VkRControl, VkLMenu, VkRMenu
    ];

    private static readonly Dictionary<uint, string> KeyNames = BuildKeyNames();
    private static readonly HashSet<HotKeyShortcut> ReservedShortcuts = BuildReservedShortcuts();

    public HotKeyValidationError? Validate()
    {
        if (VirtualKey == VkEscape) return HotKeyValidationError.EscapeReserved;
        if (ModifierVirtualKeys.Contains(VirtualKey)) return HotKeyValidationError.ModifierOnly;
        if (Modifiers == HotKeyModifiers.None) return HotKeyValidationError.MissingModifier;
        if ((Modifiers & ~HotKeyModifiers.Supported) != 0) return HotKeyValidationError.UnsupportedModifiers;
        if (!KeyNames.ContainsKey(VirtualKey)) return HotKeyValidationError.UnsupportedKey;
        if (Modifiers == HotKeyModifiers.Shift) return HotKeyValidationError.ShiftOnly;
        if (ReservedShortcuts.Contains(this)) return HotKeyValidationError.ReservedShortcut;
        return null;
    }

    public string DisplayName
    {
        get
        {
            var parts = new List<string>(5);
            if (Modifiers.HasFlag(HotKeyModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(HotKeyModifiers.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(HotKeyModifiers.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(HotKeyModifiers.Win)) parts.Add("Win");
            parts.Add(KeyNames.TryGetValue(VirtualKey, out var name) ? name : $"Key 0x{VirtualKey:X2}");
            return string.Join("+", parts);
        }
    }

    public static string GetValidationDetail(HotKeyValidationError error) => error switch
    {
        HotKeyValidationError.MissingModifier => "请至少同时按住一个修饰键：Ctrl、Alt 或 Win，也可搭配 Shift。",
        HotKeyValidationError.ModifierOnly => "请在修饰键之外，再按一个字母、数字或其他按键。",
        HotKeyValidationError.EscapeReserved => "Esc 用于取消录制，不能用作快捷键。",
        HotKeyValidationError.UnsupportedKey => "暂不支持这个按键，请选择字母、数字、功能键或方向键。",
        HotKeyValidationError.UnsupportedModifiers => "快捷键修饰键仅支持 Ctrl、Alt、Shift 和 Win。",
        HotKeyValidationError.ShiftOnly => "不能只用 Shift 搭配另一个按键，以免影响打字或选择文字。请加入 Ctrl、Alt 或 Win。",
        HotKeyValidationError.ReservedShortcut => "这个组合用于常用的编辑或系统操作，不能设为全局定位键。请换一个组合，例如 Ctrl+Alt+R。",
        _ => "快捷键无效。"
    };

    public static HotKeyRecordingResult EvaluateRecording(uint virtualKey, HotKeyModifiers modifiers)
    {
        if (virtualKey == VkEscape) return HotKeyRecordingResult.Cancelled();
        if (ModifierVirtualKeys.Contains(virtualKey)) return HotKeyRecordingResult.Ignored();

        var shortcut = new HotKeyShortcut(virtualKey, modifiers);
        var error = shortcut.Validate();
        return error is not null
            ? HotKeyRecordingResult.Invalid(error.Value)
            : HotKeyRecordingResult.FromShortcut(shortcut);
    }

    public static HotKeyShortcut DecodeOrDefault(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Default;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<HotKeyShortcut>(json);
            if (parsed is not null && parsed.Validate() is null)
            {
                return parsed;
            }
        }
        catch (JsonException)
        {
            // Fall through to default
        }

        return Default;
    }

    private static Dictionary<uint, string> BuildKeyNames()
    {
        var map = new Dictionary<uint, string>
        {
            [VkBack] = "Backspace",
            [VkTab] = "Tab",
            [VkReturn] = "Enter",
            [VkSpace] = "Space",
            [VkPageUp] = "Page Up",
            [VkPageDown] = "Page Down",
            [VkEnd] = "End",
            [VkHome] = "Home",
            [VkLeft] = "←",
            [VkUp] = "↑",
            [VkRight] = "→",
            [VkDown] = "↓",
            [VkInsert] = "Insert",
            [VkDelete] = "Delete",
            [0xBA] = ";",
            [0xBB] = "=",
            [0xBC] = ",",
            [0xBD] = "-",
            [0xBE] = ".",
            [0xBF] = "/",
            [0xC0] = "`",
            [0xDB] = "[",
            [0xDC] = "\\",
            [0xDD] = "]",
            [0xDE] = "'"
        };

        for (uint c = '0'; c <= '9'; c++) map[c] = ((char)c).ToString();
        for (uint c = 'A'; c <= 'Z'; c++) map[c] = ((char)c).ToString();
        for (uint f = 0; f < 24; f++) map[0x70 + f] = $"F{f + 1}";
        for (uint n = 0; n <= 9; n++) map[0x60 + n] = $"Num {n}";

        return map;
    }

    private static HashSet<HotKeyShortcut> BuildReservedShortcuts()
    {
        var set = new HashSet<HotKeyShortcut>();

        uint[] ctrlCommon =
        [
            'A', 'C', 'X', 'V', 'Z', 'Y', 'S', 'O', 'N', 'F', 'H', 'P', 'W', 'T',
            VkTab, VkSpace, VkBack, VkDelete
        ];

        foreach (var vk in ctrlCommon)
        {
            set.Add(new HotKeyShortcut(vk, HotKeyModifiers.Control));
        }

        uint[] ctrlShiftCommon = ['V', 'Z', 'N', 'T', 'S', 'C', VkTab, VkEscape];
        foreach (var vk in ctrlShiftCommon)
        {
            set.Add(new HotKeyShortcut(vk, HotKeyModifiers.Control | HotKeyModifiers.Shift));
        }

        // Alt system shortcuts
        set.Add(new HotKeyShortcut(0x73 /* F4 */, HotKeyModifiers.Alt));
        set.Add(new HotKeyShortcut(VkTab, HotKeyModifiers.Alt));
        set.Add(new HotKeyShortcut(VkSpace, HotKeyModifiers.Alt));

        // Win system shortcuts
        uint[] winCommon = ['L', 'D', 'E', 'R', 'V', 'I', 'S', 'X', VkTab, VkSpace];
        foreach (var vk in winCommon)
        {
            set.Add(new HotKeyShortcut(vk, HotKeyModifiers.Win));
        }

        return set;
    }
}
