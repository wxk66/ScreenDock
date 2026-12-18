# ScreenDock

[简体中文](README.md) ｜ **English**

ScreenDock is a Windows desktop tool that parks application windows, such as browsers, on an extended display or off-screen so they keep running. Each hosted window gets its own taskbar icon. A single click on an icon recalls the window to your main screen, and minimizing it sends it back to its parking spot.

![Taskbar buttons](docs/button1.png) ![Hover preview](docs/preview1.png)

## Contents

- [Features](#features)
- [How it works](#how-it-works)
- [Parking locations](#parking-locations)
- [Requirements](#requirements)
- [Build and publish](#build-and-publish)
- [Quick start](#quick-start)
- [Taskbar preview](#taskbar-preview)
- [Keeping pages rendering](#keeping-pages-rendering)
- [Known limitations](#known-limitations)
- [Project layout](#project-layout)
- [Development and testing](#development-and-testing)

## Features

- **Multiple windows running in the foreground**: each window is hosted on its own, so they do not steal focus from each other and several pages can keep rendering at once.
- **Three parking locations**: a real extended display, off-screen parking (no driver required), or main-screen tiling.
- **Independent taskbar icons**: every hosted window appears as a separate taskbar item, using the application icon with a numbered badge to distinguish multiple windows of the same app.
- **Hover thumbnails**: rest the mouse on a numbered icon to see a live preview of the window.
- **One-click recall**: click a numbered icon to restore the window to the main screen with focus.
- **Auto-return on minimize**: when a recalled window is minimized, ScreenDock sends it back to its parking spot.
- **Rendering support**: "New hosted Edge" launches a separate browser profile with Chromium occlusion backgrounding disabled, reducing the chance that a covered page stops painting.
- **Crash recovery**: on normal or abnormal exit, ScreenDock tries to restore windows to their original positions and restore their taskbar buttons.

## How it works

- **Moving windows**: displays are enumerated through `Screen.AllScreens`, and target windows are moved with `SetWindowPos` / `SetWindowPlacement` into the chosen area, then tiled according to the window count.
- **Off-screen parking**: a region 128 pixels beyond the right edge of all monitors is used to move windows outside every `Screen.Bounds`. This does not change system display configuration and needs no virtual display driver.
- **Independent taskbar icons**: each hosted window gets a transparent proxy window whose own `System.AppUserModel.ID` (`ScreenDock.Window.ItemN`) is set via `SHGetPropertyStoreForWindow`, so it becomes a separate taskbar item. The original window's button is hidden with `ITaskbarList.DeleteTab` and restored with `AddTab` on recall.
- **Thumbnails**: DWM `HasIconicBitmap` together with `PrintWindow(PW_RENDERFULLCONTENT)` captures the window, and `DwmSetIconicThumbnail` feeds the system taskbar thumbnail.
- **Recall and return**: recall restores the original placement and activates the window with `SetForegroundWindow`. A timer detects minimized windows and moves them back to the parking spot.
- **Recovery guard**: the main process sends window snapshots over an anonymous pipe to a `--guard` child process of the same executable, which restores windows and taskbar buttons after the main process exits.
- **Single instance**: a `Local\ScreenDock.Main` mutex ensures only one manager runs.

## Parking locations

Choose one in the "Parking location" dropdown:

- **Extended display**: a connected physical or virtual extended display (such as spacedesk). Content is shown on that display, so make sure there are no other viewers.
- **Off-screen**: windows are moved beyond all monitors. No extra driver is needed, which suits machines without an extended display.
- **Main-screen tiling**: windows stay on the main screen and remain visible. This is for getting familiar with the controls; covered windows may still stop painting.

An optional "Virtual display options" menu can create a virtual display through an installed Parsec VDD (`vdd.exe`) or open the MttVDD installation notes.

## Requirements

- Windows 10/11 x64, Windows 11 recommended.
- .NET 10 SDK, needed only for building. The published build is a self-contained single file and needs no separate .NET installation.
- Optional: spacedesk or another extended display for real extended output; Parsec VDD `vdd.exe` for creating a virtual display.

## Build and publish

```powershell
dotnet build ScreenDock.csproj -c Release

dotnet publish ScreenDock.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -o dist
```

## Quick start

1. Start `ScreenDock.exe` and choose an extended display or "Off-screen" under "Parking location".
2. Use "New hosted Edge" to open a separate browser, or select an existing window from the list and click "Host selected window".
3. Click a numbered taskbar icon to recall the window, press `Ctrl+L` to open your target URL, and minimize it when done to send it back automatically.
4. Click "New hosted Edge" once per page you want to host, keeping the target tab as the active tab.
5. Click "Restore all" or close ScreenDock to end hosting. Exiting does not close browsers and does not remove displays.

## Taskbar preview

When the mouse rests on a numbered icon, Windows shows the window thumbnail, and ScreenDock requests a refresh every 200 milliseconds. The actual rate depends on Windows and the target app. Previews do not move or activate the browser. They are handled in memory and never written to screenshot files. Protected content, paused pages, or apps that do not support capture may show a black frame or "Preview unavailable". Under off-screen parking, previews may not appear because there is no composed frame to capture.

## Keeping pages rendering

Edge detects window occlusion and pauses painting by default (`WindowOcclusionEnabled`). "New hosted Edge" uses a separate profile directory `%LOCALAPPDATA%\ScreenDock\RenderEdge` and starts with `--disable-backgrounding-occluded-windows` and related flags so pages keep painting while covered. This separate profile does not reuse your existing browser logins, so sites usually require signing in again, and continuous rendering increases power use.

Browsers opened through "Host selected window" keep their original launch flags and may still be affected by occlusion pausing. There is no guarantee that every site keeps rendering after losing focus, during lock screen, or after browser sleep.

## Known limitations

- A desktop has only one input focus, so sites may still pause after checking `document.hasFocus()`.
- Locking the screen, turning off the display, or switching virtual desktops affects painting and timers.
- Taskbar previews may not appear under off-screen parking.
- Always-on-top windows, elevated windows, special full-screen windows, and apps that minimize to tray are not fully verified.
- If both the main process and the guard process are force-killed, window recovery is not guaranteed; use `Win + Shift + Left/Right Arrow` to move leftover windows back.

## Project layout

- `Dashboard.cs`: management UI.
- `Dock.cs`: hosting, recall, and layout.
- `Windows.cs`: Win32 window operations.
- `Displays.cs`: display enumeration, off-screen area, and virtual display CLI.
- `TaskButton.cs` / `TaskPreview.cs`: independent taskbar icons and thumbnails.
- `RenderBrowser.cs`: separate Edge launch.
- `Program.cs`: entry point, single instance, and recovery guard.
- `tools/`: verification scripts and local test page.
- `docs/`: usage notes and verification record.

## Development and testing

.NET 10 SDK and PowerShell are required. The verification scripts open local Edge test windows, so exit any running ScreenDock first.

```powershell
dotnet run --project tools/Disconnect.csproj -c Release -- --render --isolated
dotnet run --project tools/Disconnect.csproj -c Release -- --offscreen --isolated
dotnet run --project tools/Disconnect.csproj -c Release -- --dashboard
./tools/Probe.ps1 -Managed -Offscreen -Click -Maximized -Executable dist/ScreenDock.exe
```

See [`docs/AGENT_浮屏_20261213.md`](docs/AGENT_浮屏_20261213.md) for detailed usage and verification notes.

---

[简体中文版本](README.md)
