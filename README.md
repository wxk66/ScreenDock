# 浮屏 ScreenDock

浮屏是一款 Windows 桌面工具，把浏览器等应用的窗口放到扩展屏或屏幕之外保持运行，并在任务栏为每个窗口提供独立图标。单击图标即可把对应窗口召回主屏，最小化后自动送回托管位置。

## 功能

- 托管窗口到已连接的扩展屏，或使用「屏外托管」把窗口移出所有显示器，无需安装虚拟显示驱动。
- 每个托管窗口在任务栏拥有独立图标，图标取自程序文件并叠加编号角标，便于区分同一应用的多个窗口。
- 悬停编号图标显示窗口缩略图，单击图标召回原窗口到主屏。
- 召回后最小化窗口，浮屏自动把它送回托管位置。
- 「新建并托管 Edge」用独立浏览器配置打开窗口，并关闭 Chromium 的遮挡停绘，让页面在被遮挡时继续绘制。
- 托管后实时显示检测页帧数，方便判断网页是否仍在渲染。
- 管理程序退出或异常退出时尝试把窗口恢复原位。

## 环境要求

- Windows 10/11 x64，建议 Windows 11。
- .NET 10 SDK，仅构建时需要。发布包为自包含单文件，运行时无需单独安装 .NET。
- 可选：spacedesk 或其他扩展屏用于真实扩展显示；Parsec VDD 的 `vdd.exe` 可用于创建虚拟屏。

## 构建

```powershell
dotnet build ScreenDock.csproj -c Release
dotnet publish ScreenDock.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o dist
```

## 使用

1. 启动 `ScreenDock.exe`，在「托管位置」选择扩展屏或「屏外托管」。
2. 用「新建并托管 Edge」打开独立浏览器，或从列表中选择已有窗口后点「托管所选窗口」。
3. 单击任务栏编号图标召回窗口，编辑完成后最小化即送回托管位置。
4. 点「全部恢复」或关闭浮屏结束托管。

## 已知限制

- 同一桌面只有一个输入焦点，网页仍可能自行检查焦点后暂停，锁屏或关闭显示器也会影响绘制。
- 屏外托管下任务栏预览可能因缺少合成画面而无法显示。
- 顶置窗口、管理员权限窗口、特殊全屏窗口、最小化到托盘的应用未全面验证。
- 具体使用与验证记录见 `docs/AGENT_浮屏_20261213.md`。

## 目录结构

- `Dashboard.cs`：管理界面。
- `Dock.cs`：托管、召回与布局。
- `Windows.cs`：Win32 窗口操作。
- `Displays.cs`：显示器枚举与虚拟屏命令行。
- `TaskButton.cs` / `TaskPreview.cs`：任务栏独立图标与缩略图。
- `RenderBrowser.cs`：独立 Edge 启动。
- `tools/`：验证脚本与本地测试页。
