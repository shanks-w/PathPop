# PathPop for Windows

**Agent 给出路径，你一键在资源管理器中高亮找到文件。**

这是 [PathPop](../README.md) 的 Windows 原生托盘版本（C# / .NET 8 WinForms），保持与 macOS 版一致的核心原则：**只定位并高亮，不打开或执行文件**（`.bat` / `.ps1` / `.exe` 同样只高亮，确认后由你手动回车或双击运行）。

## 功能特性

- **系统托盘常驻**：无主窗口、不占任务栏，默认全局快捷键 `Ctrl+Alt+R`，支持自定义录制。
- **支持 Windows 常见路径格式**：
  - 盘符路径：`C:\Users\...\file.txt`、`D:/project/app.ts`
  - 用户目录：`~\Documents\...`、`%USERPROFILE%\Downloads\...`
  - 本地 WSL 路径：`\\wsl$\Ubuntu\...`、`\\wsl.localhost\Ubuntu\...`
  - 本地文件链接：`file:///C:/Users/...`、`file://localhost/C:/...`
  - 外层引号/括号与 `:行号` / `:行号:列号` / `(行号,列号)` 后缀（去掉后缀或从整段文字推测时会先弹窗确认）
- **优先不改写剪贴板**：默认通过 Windows UI Automation 直接读取前台选中文本，无需授权；遇到不支持 UIA 的应用（如部分浏览器或 Electron 窗口）时，既可以手动复制后点击托盘「从剪贴板定位路径」，也可以在托盘菜单按需勾选「允许剪贴板兜底」（自动备份 → `Ctrl+C` → 恢复剪贴板）。
- **支持 `pathpop://reveal?path=...` 协议**：启动时自动在当前用户注册表 `HKCU\Software\Classes\pathpop` 注册（无需管理员权限），方便 T3 Code、浏览器或其他客户端一键唤起定位。
- **单实例 + IPC 转发**：重复点击协议链接时自动转发给已运行的 PathPop 实例。

## 从源码构建与测试

要求：.NET 8 SDK。

```powershell
# 运行单元测试（Windows / macOS / Linux 均可）
dotnet test windows/tests/PathPop.Tests/PathPop.Tests.csproj

# 在 Windows 上直接运行
dotnet run --project windows/src/PathPop.Windows/PathPop.Windows.csproj

# 发布单文件自包含 exe（无需用户预装 .NET）
dotnet publish windows/src/PathPop.Windows/PathPop.Windows.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o windows/dist/win-x64
```

也可以通过 GitHub Actions 工作流 [`.github/workflows/windows-build.yml`](../.github/workflows/windows-build.yml) 自动在 `windows-latest` 上跑测试并打包 `PathPop-win-x64.exe` 和 `PathPop-win-arm64.exe`。

## 安全与限制说明

- 未代码签名的 `.exe` 首次运行可能触发 Windows Defender SmartScreen 提示，确认来源后点击「更多信息 → 仍要运行」即可。
- 若前台窗口以**管理员权限**运行（如管理员 PowerShell），受 Windows UIPI 隔离限制，普通权限的 PathPop 无法对其使用剪贴板兜底，请手动复制后使用托盘「从剪贴板定位路径」。
- 仅支持本机路径（含本机 WSL），不支持相对路径或远程 SMB 共享路径。
