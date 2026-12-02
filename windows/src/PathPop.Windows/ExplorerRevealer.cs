using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PathPop.Windows;

/// <summary>
/// Reveals and highlights a local file or folder in Windows Explorer without opening or executing it.
/// Uses Shell32 SHOpenFolderAndSelectItems so existing Explorer windows are reused cleanly.
/// </summary>
internal static class ExplorerRevealer
{
    public static bool Reveal(string fullPath, out string? errorMessage)
    {
        errorMessage = null;
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            errorMessage = "路径为空。";
            return false;
        }

        // Root drive (e.g. C:\) has no parent folder to select inside; open Explorer at root.
        if (fullPath.Length == 3 && char.IsAsciiLetter(fullPath[0]) && fullPath[1] == ':' && fullPath[2] == '\\')
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{fullPath}\"",
                    UseShellExecute = false
                });
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        nint pidl = nint.Zero;
        try
        {
            var hr = SHParseDisplayName(fullPath, nint.Zero, out pidl, 0, out _);
            if (hr != 0 || pidl == nint.Zero)
            {
                // Fallback to explorer.exe /select,"path" without ShellExecute (never opens/runs the target file).
                return RevealViaExplorerSelect(fullPath, out errorMessage);
            }

            hr = SHOpenFolderAndSelectItems(pidl, 0, nint.Zero, 0);
            if (hr != 0)
            {
                return RevealViaExplorerSelect(fullPath, out errorMessage);
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
        finally
        {
            if (pidl != nint.Zero)
            {
                ILFree(pidl);
            }
        }
    }

    private static bool RevealViaExplorerSelect(string fullPath, out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            // Never pass the file directly as FileName; always invoke explorer.exe with /select,
            // so .bat / .exe / .ps1 files are strictly highlighted and never executed.
            var psi = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{fullPath.Replace("\"", string.Empty)}\"",
                UseShellExecute = false
            };
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszName,
        nint pbc,
        out nint ppidl,
        uint sfgaoIn,
        out uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(
        nint pidlFolder,
        uint cidl,
        nint apidl,
        uint dwFlags);

    [DllImport("shell32.dll")]
    private static extern void ILFree(nint pidl);
}
