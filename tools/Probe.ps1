param([switch]$Managed, [switch]$Crash, [switch]$Click, [switch]$Preview, [switch]$Maximized, [switch]$Offscreen, [string]$Executable = 'dist/ScreenDock.exe')
$ErrorActionPreference = 'Stop'
if ($Managed -and (Get-Process ScreenDock -ErrorAction SilentlyContinue)) { throw '请先正常退出正在运行的浮屏。' }
Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public class ProbeWindow {
    delegate bool Callback(IntPtr window, IntPtr data);
    [DllImport("user32")] static extern bool EnumWindows(Callback callback, IntPtr data);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr handle, StringBuilder name, int length);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr handle, IntPtr after, int left, int top, int width, int height, int flags);
    [DllImport("user32")] public static extern bool ShowWindowAsync(IntPtr handle, int command);
    [DllImport("user32")] public static extern bool PostMessage(IntPtr handle,int msg,IntPtr param,IntPtr data);
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32")] public static extern bool IsIconic(IntPtr handle);
    [DllImport("user32")] public static extern bool IsZoomed(IntPtr handle);
    [DllImport("user32",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string className, string name);
    [DllImport("user32")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32")] public static extern bool GetPhysicalCursorPos(out System.Drawing.Point point);
    [DllImport("user32")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] public static extern IntPtr SendMessage(IntPtr handle, int msg, IntPtr param, IntPtr data);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr window, out System.Drawing.Rectangle bounds);
    public static System.Drawing.Rectangle Bounds(IntPtr window) {
        GetWindowRect(window, out var rect);
        return System.Drawing.Rectangle.FromLTRB(rect.X,rect.Y,rect.Width,rect.Height);
    }
    public static string Title(IntPtr handle) {
        var text = new StringBuilder(512);
        GetWindowText(handle, text, text.Capacity);
        return text.ToString();
    }
    public static IntPtr Find(string prefix) {
        IntPtr match = IntPtr.Zero;
        EnumWindows((window, data) => {
            if (!Title(window).StartsWith(prefix)) return true;
            match = window;
            return false;
        }, IntPtr.Zero);
        return match;
    }
}
'@
Add-Type -AssemblyName System.Windows.Forms
$screen = [System.Windows.Forms.Screen]::AllScreens | Where-Object { !$_.Primary } | Select-Object -First 1
if (!$screen) { $screen = [System.Windows.Forms.Screen]::PrimaryScreen }
$edge = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe').'(default)'
$page = [uri]::new((Resolve-Path (Join-Path $PSScriptRoot 'visibility.html')).Path).AbsoluteUri
$before = [ProbeWindow]::GetForegroundWindow()
$handles = @()
$tag = [guid]::NewGuid().ToString('N').Substring(0,8)
$app = $null
function Get-ProbeScreen($handle) {
    [System.Windows.Forms.Screen]::FromHandle($handle).DeviceName
}
function Test-ProbePosition($handle) {
    if (!$Offscreen) { return (Get-ProbeScreen $handle) -eq $screen.DeviceName }
    $previousDpi = [ProbeWindow]::SetThreadDpiAwarenessContext(-4)
    try {
        $bounds = [ProbeWindow]::Bounds($handle)
        if ($bounds.Width -le 0 -or $bounds.Height -le 0) { return $false }
        foreach ($display in [System.Windows.Forms.Screen]::AllScreens) {
            if ($display.Bounds.IntersectsWith($bounds)) { return $false }
        }
        return $true
    } finally { [void][ProbeWindow]::SetThreadDpiAwarenessContext($previousDpi) }
}
function Get-ProbeControls($parent) {
    $parent.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
}
function Invoke-ProbeTaskbar {
    $taskbar = [System.Windows.Automation.AutomationElement]::FromHandle([ProbeWindow]::FindWindow('Shell_TrayWnd',$null))
    $items = @(Get-ProbeControls $taskbar)
    $buttons = @($items | Where-Object { $_.Current.AutomationId -like 'Appid: ScreenDock.Window.Item*' })
    $buttons | ForEach-Object { $_.Current.AutomationId }
    if ($buttons.Count -ne 2) { throw "独立任务栏按钮数异常 $($buttons.Count)" }
    $button = $buttons | Where-Object { $_.Current.AutomationId -eq 'Appid: ScreenDock.Window.Item1' } | Select-Object -First 1
    if (!$Click -and !$Preview) {
        $proxy = [ProbeWindow]::Find("浮屏 1  ·  ScreenProbe#$tag-0 ")
        if ($proxy -eq [IntPtr]::Zero) { throw '未找到编号窗口' }
        if (![ProbeWindow]::SetForegroundWindow($proxy)) { [void][ProbeWindow]::SendMessage($proxy,6,1,0) }
        return
    }
    $previousDpi = [ProbeWindow]::SetThreadDpiAwarenessContext(-4)
    $position = [System.Windows.Forms.Cursor]::Position
    try {
        $area = $button.Current.BoundingRectangle
        $point = [System.Windows.Point]::new($area.X+$area.Width/2,$area.Y+$area.Height/2)
        $primary = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
        [ProbeWindow]::mouse_event(0x8001,[uint32](($point.X+0.5)*65536/$primary.Width),[uint32](($point.Y+0.5)*65536/$primary.Height),0,0)
        if ($Preview) {
            $focus = [ProbeWindow]::GetForegroundWindow()
            $bounds = [ProbeWindow]::Bounds($handles[0])
            Start-Sleep -Milliseconds 1600
            "悬停目标 $area 光标 $([System.Windows.Forms.Cursor]::Position)"
            $popup = [Drawing.Rectangle]::new(($point.X-170),($area.Y-320),340,320)
            foreach ($sample in 1,2) {
                $bitmap = [Drawing.Bitmap]::new($popup.Width,$popup.Height)
                $graphics = [Drawing.Graphics]::FromImage($bitmap)
                try {
                    $graphics.CopyFromScreen($popup.Location,[Drawing.Point]::Empty,$popup.Size)
                    $bitmap.Save((Join-Path $PSScriptRoot "preview$sample.png"))
                } finally {
                    $graphics.Dispose()
                    $bitmap.Dispose()
                }
                Start-Sleep -Milliseconds 740
            }
            if ($focus -ne [ProbeWindow]::GetForegroundWindow() -or $bounds -ne [ProbeWindow]::Bounds($handles[0])) { throw '悬停改变了焦点或窗口位置' }
            '悬停未改变焦点和窗口位置'
        } else { Start-Sleep -Milliseconds 80 }
        $under = [System.Windows.Automation.AutomationElement]::FromPoint($point)
        "命中 $($under.Current.ClassName) 目标 $area 光标 $([System.Windows.Forms.Cursor]::Position)"
        $actual = [Drawing.Point]::Empty
        if (![ProbeWindow]::GetPhysicalCursorPos([ref]$actual) -or !$area.Contains($actual.X,$actual.Y) -or !$button.Current.BoundingRectangle.Contains($point) -or $button.Current.AutomationId -ne 'Appid: ScreenDock.Window.Item1' -or $under.Current.ProcessId -ne $taskbar.Current.ProcessId) { throw "按钮位置改变 $actual" }
        [ProbeWindow]::mouse_event(6,0,0,0,0)
    } finally {
        [System.Windows.Forms.Cursor]::Position = $position
        [void][ProbeWindow]::SetThreadDpiAwarenessContext($previousDpi)
    }
}
try {
    foreach ($index in 0,1) {
        $token = "$tag-$index"
        $start = [Diagnostics.ProcessStartInfo]::new($edge)
        if ($Offscreen) {
            $start.ArgumentList.Add("--user-data-dir=$(Join-Path $env:LOCALAPPDATA 'ScreenDock\ProbeEdge')")
            $start.ArgumentList.Add('--no-first-run')
            $start.ArgumentList.Add('--disable-backgrounding-occluded-windows')
        }
        $start.ArgumentList.Add('--new-window')
        $start.ArgumentList.Add('--inprivate')
        $start.ArgumentList.Add("$page#$token")
        [Diagnostics.Process]::Start($start).Dispose()
        for ($attempt=0; $attempt -lt 60; $attempt++) {
            Start-Sleep -Milliseconds 200
            $handle = [ProbeWindow]::Find("ScreenProbe#$token ")
            if ($handle -ne [IntPtr]::Zero) { break }
        }
        if ($handle -eq [IntPtr]::Zero) { throw '未找到检测窗口' }
        $handles += $handle
        [void][ProbeWindow]::ShowWindowAsync($handle,9)
        Start-Sleep -Milliseconds 300
        $work = if ($Managed) { [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea } else { $screen.WorkingArea }
        $width = [int]($work.Width / 2)
        [void][ProbeWindow]::SetWindowPos($handle,0,($work.X+$width*$index),$work.Y,$width,$work.Height,0x4010)
    }
    if ($Managed) {
        if ($Maximized) { [void][ProbeWindow]::ShowWindowAsync($handles[0],3); Start-Sleep -Milliseconds 600 }
        Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
        $app = [Diagnostics.Process]::Start((Resolve-Path $Executable).Path)
        [void]$app.WaitForInputIdle(12000)
        Start-Sleep -Milliseconds 1200
        $app.Refresh()
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $combo = Get-ProbeControls $root | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ComboBox } | Select-Object -First 1
        $expand = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        $expand.Expand()
        $name = if ($Offscreen) { '屏外托管*' } elseif ($screen.Primary) { '主屏平铺体验*' } else { "扩展屏 $($screen.DeviceName.Substring(11)) *" }
        $location = Get-ProbeControls $root | Where-Object { $_.Current.Name -like $name -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem } | Select-Object -First 1
        if (!$location) { throw "无法选择托管位置 $name" }
        $location.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $expand.Collapse()
        foreach ($index in 0,1) {
            $controls = Get-ProbeControls $root
            $item = $controls | Where-Object { $_.Current.Name -like "*ScreenProbe#$tag-$index *" } | Select-Object -First 1
            if (!$item) { $controls | Where-Object { $_.Current.Name -notlike '*·*' -and $_.Current.ControlType.ProgrammaticName -ne 'ControlType.ListItem' } | ForEach-Object { $_.Current.Name }; throw '找不到测试项' }
            $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            $action = $controls | Where-Object { $_.Current.Name -like '托管所选*' } | Select-Object -First 1
            "按钮可用 $($action.Current.IsEnabled) 句柄 $($action.Current.NativeWindowHandle)"
            [void][ProbeWindow]::SendMessage($action.Current.NativeWindowHandle,245,0,0)
            Start-Sleep -Milliseconds 1100
            Get-ProbeControls $root | Where-Object { $_.Current.Name -match '个托管中' } | ForEach-Object { $_.Current.Name }
        }
    } elseif (!$screen.Primary) { [void][ProbeWindow]::SetForegroundWindow($before) }
    $frameCounts = @{}
    foreach ($sample in 1,2) {
        Start-Sleep -Seconds 2
        foreach ($handle in $handles) {
            $title = [ProbeWindow]::Title($handle)
            "$(Get-ProbeScreen $handle) $title"
            if ($title -notmatch ' visible focus=\w+ frames=(\d+)') { throw '测试页已隐藏或失去帧数信息' }
            if ($frameCounts.ContainsKey($handle) -and [int]$Matches[1] -le $frameCounts[$handle]) { throw '网页动画停绘' }
            $frameCounts[$handle] = [int]$Matches[1]
            if ($Managed -and (!(Test-ProbePosition $handle) -or [ProbeWindow]::IsZoomed($handle))) { throw '窗口未移动到托管位置' }
        }
    }
    if ($Managed) {
        Invoke-ProbeTaskbar
        Start-Sleep -Milliseconds 900
        if ((Get-ProbeScreen $handles[0]) -ne [System.Windows.Forms.Screen]::PrimaryScreen.DeviceName) { throw '召回失败' }
        if ([ProbeWindow]::GetForegroundWindow() -ne $handles[0]) { throw '召回后窗口未取得焦点' }
        '召回后窗口取得焦点'
        if ($Maximized -and ![ProbeWindow]::IsZoomed($handles[0])) { throw '最大化未恢复' }
        [void][ProbeWindow]::ShowWindowAsync($handles[0],6)
        Start-Sleep -Milliseconds 1700
        if ([ProbeWindow]::IsIconic($handles[0]) -or [ProbeWindow]::IsZoomed($handles[0]) -or !(Test-ProbePosition $handles[0])) {
            Get-ProbeControls $root | Where-Object { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Text' } | ForEach-Object { $_.Current.Name }
            throw "最小化送回失败 $(Get-ProbeScreen $handles[0]) minimized=$([ProbeWindow]::IsIconic($handles[0])) zoomed=$([ProbeWindow]::IsZoomed($handles[0]))"
        }
        $returnedTitle = [ProbeWindow]::Title($handles[0])
        Start-Sleep -Seconds 2
        $afterTitle = [ProbeWindow]::Title($handles[0])
        if ($afterTitle -eq $returnedTitle -or $afterTitle -notmatch ' visible focus=\w+ frames=\d+') { throw '送回后网页停绘' }
        '最小化送回通过'
        if ($Crash) { $app.Kill() } else { [void]$app.CloseMainWindow() }
        if (!$app.WaitForExit(4000)) { throw '未退出' }
        Start-Sleep -Milliseconds 1300
        foreach ($handle in $handles) {
            if ((Get-ProbeScreen $handle) -ne [System.Windows.Forms.Screen]::PrimaryScreen.DeviceName) { throw '退出恢复失败' }
        }
        '退出恢复通过'
    }
} finally {
    if ($app -and !$app.HasExited) { [void]$app.CloseMainWindow() }
    foreach ($handle in $handles) {
        if ([ProbeWindow]::Title($handle).StartsWith("ScreenProbe#$tag-")) { [void][ProbeWindow]::PostMessage($handle,16,0,0) }
    }
}
