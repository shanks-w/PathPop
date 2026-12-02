using Microsoft.Win32;

namespace PathPop.Windows;

/// <summary>
/// Registers the `pathpop://` URL protocol in HKCU\Software\Classes (per-user, no admin required).
/// </summary>
internal static class UrlSchemeRegistrar
{
    private const string SchemeKeyPath = @"Software\Classes\pathpop";

    public static bool EnsureRegistered(out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                errorMessage = "无法获取当前可执行文件路径。";
                return false;
            }

            using var key = Registry.CurrentUser.CreateSubKey(SchemeKeyPath);
            if (key is null)
            {
                errorMessage = "无法写入 HKCU\\Software\\Classes\\pathpop。";
                return false;
            }

            key.SetValue(string.Empty, "URL:PathPop Protocol");
            key.SetValue("URL Protocol", string.Empty);

            using var defaultIcon = key.CreateSubKey("DefaultIcon");
            defaultIcon?.SetValue(string.Empty, $"\"{exePath}\",0");

            using var command = key.CreateSubKey(@"shell\open\command");
            command?.SetValue(string.Empty, $"\"{exePath}\" \"%1\"");
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }
}
