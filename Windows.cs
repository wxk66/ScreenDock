using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ScreenDock;

internal sealed record Candidate(nint Handle, int Pid, string ProcessName, string Title)
{
    public string DisplayTitle => RenderBrowser.IsProbe(Title) ? "浮屏 · 绘制检测" : Title;
    public bool Browser => ProcessName.ToLowerInvariant() is "msedge" or "chrome" or "firefox" or "brave" or "vivaldi" or "opera" or "arc" or "360chrome" or "360se" or "browser" or "waterfox" or "floorp" or "zen";
    public override string ToString() => $"{ProcessName}   ·   {DisplayTitle}";

    public Icon LoadIcon()
    {
        try
        {
            using var process = Process.GetProcessById(Pid);
            if (process.MainModule?.FileName is string path && Icon.ExtractAssociatedIcon(path) is Icon icon) return icon;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or IOException) { }
        return (Icon)SystemIcons.Application.Clone();
    }
}

internal static class Windows
{
    private delegate bool WindowCallback(nint window, nint param);
    [DllImport("user32")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32")] private static extern nint GetWindow(nint window, int command);
    [DllImport("user32")] private static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder title, int size);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("user32")] private static extern bool GetWindowRect(nint window, out Bounds bounds);
    [DllImport("user32")] private static extern bool GetWindowPlacement(nint window, ref Placement placement);
    [DllImport("user32")] private static extern bool SetWindowPlacement(nint window, ref Placement placement);
    [DllImport("user32")] private static extern bool SetWindowPos(nint window, nint after, int left, int top, int width, int height, int flags);
    [DllImport("user32")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32")] internal static extern bool IsIconic(nint window);
    [DllImport("user32")] internal static extern bool IsZoomed(nint window);
    [DllImport("user32")] internal static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern bool IsHungAppWindow(nint window);

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle Rectangle => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int Length, Flags, Show;
        public Point Min, Max;
        public Bounds Normal;
    }

    public static int Pid(nint handle)
    {
        GetWindowThreadProcessId(handle, out int pid);
        return pid;
    }

    public static string Title(nint handle)
    {
        var title = new StringBuilder(512);
        GetWindowText(handle, title, title.Capacity);
        return title.ToString();
    }

    public static List<Candidate> List()
    {
        var windows = new List<Candidate>();
        EnumWindows((handle, data) =>
        {
            int pid = Pid(handle);
            if (pid == Environment.ProcessId || !IsWindowVisible(handle) || GetWindow(handle, 4) != 0 ||
                (GetWindowLongW(handle, -20) & 0x80) != 0 || (GetWindowLongW(handle, -16) & 0x40000) == 0 ||
                (DwmGetWindowAttribute(handle, 14, out int cloaked, 4) == 0 && cloaked != 0)) return true;
            string title = Title(handle);
            if (string.IsNullOrWhiteSpace(title)) return true;
            try
            {
                using var process = Process.GetProcessById(pid);
                windows.Add(new Candidate(handle, pid, process.ProcessName, title));
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return true;
        }, 0);
        return windows;
    }

    public static Rectangle Rect(nint handle) => GetWindowRect(handle, out var bounds) ? bounds.Rectangle : Rectangle.Empty;

    public static Home Capture(Candidate candidate)
    {
        var handle = candidate.Handle;
        var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (Pid(handle) != candidate.Pid || !GetWindowPlacement(handle, ref placement) || IsHungAppWindow(handle))
            throw new InvalidOperationException("窗口无响应或已关闭，请刷新列表。");
        var screen = Screen.FromHandle(handle);
        var normal = placement.Normal.Rectangle;
        normal.Offset(screen.WorkingArea.Left - screen.Bounds.Left, screen.WorkingArea.Top - screen.Bounds.Top);
        return new Home(handle, candidate.Pid, normal, IsZoomed(handle) || (IsIconic(handle) && (placement.Flags & 2) != 0));
    }

    public static void Move(nint handle, Rectangle area, bool maximize = false, bool activate = false)
    {
        if (IsIconic(handle) || IsZoomed(handle))
        {
            var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
            if (!GetWindowPlacement(handle, ref placement)) throw new InvalidOperationException("无法读取当前窗口位置。");
            placement.Flags = 4;
            placement.Show = 4;
            placement.Normal = new Bounds { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
            if (!SetWindowPlacement(handle, ref placement)) throw new InvalidOperationException("无法还原窗口大小。");
        }
        if (!SetWindowPos(handle, 0, area.Left, area.Top, area.Width, area.Height, 0x4050))
            throw new InvalidOperationException("窗口移动失败，请确认目标程序与浮屏具有相同权限。");
        if (maximize) ShowWindowAsync(handle, 3);
        if (activate) SetForegroundWindow(handle);
    }
}

internal sealed record Home(long Hwnd, int Pid, Rectangle Normal, bool Maximized)
{
    public bool Alive => Windows.Pid((nint)Hwnd) == Pid;
    public void Restore(bool activate)
    {
        if (!Alive) return;
        var work = Screen.PrimaryScreen!.WorkingArea;
        int width = Math.Clamp(Normal.Width, Math.Min(520, work.Width), work.Width);
        int height = Math.Clamp(Normal.Height, Math.Min(340, work.Height), work.Height);
        int left = Math.Clamp(Normal.Left, work.Left, work.Right - width);
        int top = Math.Clamp(Normal.Top, work.Top, work.Bottom - height);
        Windows.Move((nint)Hwnd, new Rectangle(left, top, width, height), Maximized, activate);
    }
}
