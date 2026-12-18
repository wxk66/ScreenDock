# 浮屏 ScreenDock

**简体中文** ｜ [English](README.en.md)

浮屏是一款 Windows 桌面工具，把浏览器等应用的窗口托管到扩展屏或屏幕之外保持运行，并在任务栏为每个窗口提供独立图标。单击图标即可把对应窗口召回主屏，最小化后自动送回托管位置。

![任务栏独立图标](docs/button1.png) ![悬停预览](docs/preview1.png)

## 目录

- [功能特性](#功能特性)
- [工作原理](#工作原理)
- [托管位置](#托管位置)
- [环境要求](#环境要求)
- [构建与发布](#构建与发布)
- [快速开始](#快速开始)
- [任务栏预览](#任务栏预览)
- [浏览器持续绘制](#浏览器持续绘制)
- [已知限制](#已知限制)
- [目录结构](#目录结构)
- [开发与测试](#开发与测试)

## 功能特性

- **多窗口前台运行**：把每个窗口作为独立窗口托管，互不抢焦点，多个网页可同时保持绘制。
- **三种托管位置**：真实扩展屏、屏外托管（无需驱动）、主屏平铺体验。
- **任务栏独立图标**：每个托管窗口在任务栏单独成项，图标取自应用文件并叠加编号角标，便于区分同一程序的多个窗口。
- **悬停缩略图**：鼠标停在编号图标上显示窗口实时预览。
- **一键召回**：单击编号图标把窗口还原到主屏并取得焦点。
- **最小化自动送回**：召回后的窗口最小化时，浮屏自动把它送回托管位置。
- **持续绘制支持**：「新建并托管 Edge」使用独立浏览器配置并关闭 Chromium 遮挡停绘，降低被遮挡后停止渲染的概率。
- **异常恢复**：管理程序正常或异常退出时，尽力把窗口恢复原位并还原任务栏按钮。

## 工作原理

- **窗口移动**：通过 `Screen.AllScreens` 枚举显示器，用 `SetWindowPos` / `SetWindowPlacement` 把目标窗口移动到所选区域，并按窗口数量平铺。
- **屏外托管**：在现有所有显示器最右侧再向右偏移 128 像素生成一个屏幕外区域，把窗口移出所有 `Screen.Bounds`。此方式不修改系统显示配置，也不依赖虚拟显示驱动。
- **任务栏独立图标**：为每个托管窗口创建一个透明代理窗口，通过 `SHGetPropertyStoreForWindow` 设置独立的 `System.AppUserModel.ID`（`ScreenDock.Window.ItemN`），使其在任务栏单独成项；再用 `ITaskbarList.DeleteTab` 隐藏原窗口的任务栏按钮，召回时用 `AddTab` 恢复。
- **缩略图**：用 DWM 的 `HasIconicBitmap` 与 `PrintWindow(PW_RENDERFULLCONTENT)` 抓取原窗口画面，再通过 `DwmSetIconicThumbnail` 交给系统任务栏缩略图显示。
- **召回与送回**：召回时还原原始位置并 `SetForegroundWindow` 激活；定时器检测到窗口被最小化，则重新移动回托管位置。
- **恢复守护**：主进程通过匿名管道把窗口快照传给同一程序的 `--guard` 子进程，主进程退出后由守护进程恢复窗口与任务栏按钮。
- **单实例**：使用 `Local\ScreenDock.Main` 互斥量保证只运行一个管理实例。

## 托管位置

在「托管位置」下拉框中选择：

- **扩展屏**：已连接的实体或虚拟扩展屏（如 spacedesk）。内容会显示在该屏上，请确认没有其他观看者。
- **屏外托管**：窗口移到所有显示器之外，无需额外驱动，适合本机无扩展屏的场景。
- **主屏平铺体验**：窗口仍在主屏并保持可见，仅用于熟悉操作；主屏上被其他窗口遮挡时仍可能停绘。

另有可选的「虚拟屏选项」，可通过已安装的 Parsec VDD（`vdd.exe`）创建虚拟屏，或跳转查看 MttVDD 安装说明。

## 环境要求

- Windows 10/11 x64，建议 Windows 11。
- .NET 10 SDK，仅构建时需要；发布包为自包含单文件，运行时无需单独安装 .NET。
- 可选：spacedesk 或其他扩展屏用于真实扩展显示；Parsec VDD 的 `vdd.exe` 用于创建虚拟屏。

## 构建与发布

```powershell
dotnet build ScreenDock.csproj -c Release

dotnet publish ScreenDock.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -o dist
```

## 快速开始

1. 启动 `ScreenDock.exe`，在「托管位置」选择扩展屏或「屏外托管」。
2. 用「新建并托管 Edge」打开独立浏览器，或从列表中选择已有窗口后点「托管所选窗口」。
3. 单击任务栏编号图标召回窗口，按 `Ctrl+L` 打开目标网址，编辑完成后最小化即自动送回托管位置。
4. 每个需要托管的网页单独点一次「新建并托管 Edge」，保持目标标签页为当前选中标签。
5. 点「全部恢复」或关闭浮屏结束托管。退出不会关闭浏览器，也不会自动移除显示器。

## 任务栏预览

鼠标停留在编号图标上时，Windows 显示对应窗口缩略图，浮屏每 200 毫秒请求刷新，实际频率取决于系统与目标应用。预览不会移动或激活浏览器。预览在内存中处理，不写入截图文件；受保护内容、停止绘制的页面或不支持截图的应用可能显示黑屏或「暂时无法预览」。屏外托管下，任务栏预览可能因缺少合成画面而无法显示。

## 浏览器持续绘制

Edge 默认会检测窗口遮挡并暂停绘制（`WindowOcclusionEnabled`）。「新建并托管 Edge」使用独立配置目录 `%LOCALAPPDATA%\ScreenDock\RenderEdge`，并以 `--disable-backgrounding-occluded-windows` 等参数启动，让页面在被遮挡时继续绘制。该独立配置不沿用你原有浏览器的登录状态，需要重新登录；持续绘制也会增加功耗。

通过「托管所选窗口」接入的已有浏览器保留原有启动参数，仍可能受遮挡停绘影响。无法保证所有网站在失焦、锁屏或浏览器休眠后继续绘制。

## 已知限制

- 同一桌面只有一个输入焦点，网页仍可能检查 `document.hasFocus()` 后暂停。
- 锁屏、关闭显示器或切换虚拟桌面会影响绘制与计时器。
- 屏外托管时任务栏预览可能无法显示。
- 顶置窗口、管理员权限窗口、特殊全屏窗口、最小化到托盘的应用未全面验证。
- 主进程与守护进程若同时被强制结束，无法保证窗口恢复，可用 `Win + Shift + 左/右方向键` 把遗留窗口移回。

## 目录结构

- `Dashboard.cs`：管理界面。
- `Dock.cs`：托管、召回与布局。
- `Windows.cs`：Win32 窗口操作。
- `Displays.cs`：显示器枚举、屏外区域与虚拟屏命令行。
- `TaskButton.cs` / `TaskPreview.cs`：任务栏独立图标与缩略图。
- `RenderBrowser.cs`：独立 Edge 启动。
- `Program.cs`：入口、单实例与恢复守护。
- `tools/`：验证脚本与本地测试页。
- `docs/`：使用说明与验证记录。

## 开发与测试

需要 .NET 10 SDK 和 PowerShell。验证脚本会打开本地 Edge 测试窗口，运行前请先退出正在运行的浮屏。

```powershell
dotnet run --project tools/Disconnect.csproj -c Release -- --render --isolated
dotnet run --project tools/Disconnect.csproj -c Release -- --offscreen --isolated
dotnet run --project tools/Disconnect.csproj -c Release -- --dashboard
./tools/Probe.ps1 -Managed -Offscreen -Click -Maximized -Executable dist/ScreenDock.exe
```

详细使用与验证记录见 [`docs/AGENT_浮屏_20261213.md`](docs/AGENT_浮屏_20261213.md)。

---

[English version](README.en.md)
