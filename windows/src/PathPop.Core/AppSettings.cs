using System.Text.Json;

namespace PathPop.Core;

public sealed record AppSettingsData(
    HotKeyShortcut Shortcut,
    bool AllowClipboardFallback = false)
{
    public static readonly AppSettingsData Default = new(HotKeyShortcut.Default, AllowClipboardFallback: false);
}

public interface IAppSettingsStore : IHotKeyPreferences
{
    AppSettingsData LoadSettings();
    void SaveSettings(AppSettingsData settings);
}

public sealed class JsonAppSettingsStore : IAppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;

    public JsonAppSettingsStore(string filePath)
    {
        _filePath = filePath;
    }

    public AppSettingsData LoadSettings()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return AppSettingsData.Default;
            }

            var json = File.ReadAllText(_filePath);
            var parsed = JsonSerializer.Deserialize<AppSettingsData>(json, JsonOptions);
            if (parsed is null)
            {
                return AppSettingsData.Default;
            }

            var shortcut = parsed.Shortcut is not null && parsed.Shortcut.Validate() is null
                ? parsed.Shortcut
                : HotKeyShortcut.Default;

            return new AppSettingsData(shortcut, parsed.AllowClipboardFallback);
        }
        catch
        {
            return AppSettingsData.Default;
        }
    }

    public void SaveSettings(AppSettingsData settings)
    {
        var safeShortcut = settings.Shortcut.Validate() is null
            ? settings.Shortcut
            : HotKeyShortcut.Default;
        var safeSettings = new AppSettingsData(safeShortcut, settings.AllowClipboardFallback);

        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(safeSettings, JsonOptions);
        File.WriteAllText(_filePath, json);
    }

    public HotKeyShortcut Load() => LoadSettings().Shortcut;

    public void Save(HotKeyShortcut shortcut)
    {
        if (shortcut.Validate() is not null)
        {
            return;
        }

        var current = LoadSettings();
        SaveSettings(current with { Shortcut = shortcut });
    }
}
