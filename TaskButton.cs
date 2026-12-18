using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ScreenDock;

internal sealed class TaskButton : Form
{
    [ComImport, Guid("56FDF342-FD6D-11D0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList
    {
        void HrInit();
        void AddTab(nint window);
        void DeleteTab(nint window);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, nint key);
        void GetValue(nint key, nint value);
        void SetValue(ref PropertyKey key, ref PropertyValue value);
        void Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey { public Guid Format; public int Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Text;
    }

    [DllImport("shell32", PreserveSig = false)]
    private static extern void SHGetPropertyStoreForWindow(nint window, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("user32")] private static extern bool DestroyIcon(nint icon);

    public static void Original(nint handle, bool visible)
    {
        var type = Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11D0-958A-006097C9A090"), true)!;
        var taskbar = (ITaskbarList)Activator.CreateInstance(type)!;
        try
        {
            taskbar.HrInit();
            if (visible) taskbar.AddTab(handle); else taskbar.DeleteTab(handle);
        }
        finally { Marshal.ReleaseComObject(taskbar); }
    }

    private void Separate(int number)
    {
        var iid = typeof(IPropertyStore).GUID;
        SHGetPropertyStoreForWindow(Handle, ref iid, out var store);
        var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
        var value = new PropertyValue { Type = 31, Text = Marshal.StringToCoTaskMemUni($"ScreenDock.Window.Item{number}") };
        try { store.SetValue(ref key, ref value); store.Commit(); }
        finally { Marshal.FreeCoTaskMem(value.Text); Marshal.ReleaseComObject(store); }
    }

    private static Icon Badge(Candidate candidate, int number)
    {
        using var source = candidate.LoadIcon();
        using var image = new Bitmap(64, 64);
        using var graphics = Graphics.FromImage(image);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.DrawIcon(source, new Rectangle(0, 0, 58, 58));
        using var fill = new SolidBrush(Color.FromArgb(27, 54, 122));
        graphics.FillEllipse(Brushes.White, 27, 27, 37, 37);
        graphics.FillEllipse(fill, 29, 29, 33, 33);
        using var font = new Font("Segoe UI", number > 9 ? 18 : 24, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.DrawString(number.ToString(), font, Brushes.White, new RectangleF(27, 26, 37, 37), format);
        var handle = image.GetHicon();
        try { using var icon = Icon.FromHandle(handle); return (Icon)icon.Clone(); }
        finally { DestroyIcon(handle); }
    }

    private readonly Action recall;
    private readonly TaskPreview preview;
    private bool ready;
    protected override bool ShowWithoutActivation => true;
    public TaskButton(Candidate candidate, int number, Action recall)
    {
        this.recall = recall;
        Text = $"浮屏 {number}  ·  {candidate.DisplayTitle}";
        Icon = Badge(candidate, number);
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        Bounds = new Rectangle(0, 0, 1, 1);
        Opacity = 0;
        ShowInTaskbar = true;
        Separate(number);
        preview = new TaskPreview(candidate, Handle);
        Activated += (_, _) => RequestRecall();
        FormClosing += (_, args) =>
        {
            if (args.CloseReason != CloseReason.UserClosing) return;
            args.Cancel = true;
            RequestRecall();
        };
    }

    public void Present()
    {
        Show();
        ready = true;
    }

    public void RefreshPreview() => preview.Refresh();

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == TaskPreview.ThumbnailMessage && preview != null)
        {
            preview.Request(message.LParam);
            message.Result = 0;
            return;
        }
        base.WndProc(ref message);
    }

    private void RequestRecall()
    {
        if (!ready) return;
        ready = false;
        BeginInvoke(() => { if (!IsDisposed) recall(); });
    }

    protected override void Dispose(bool disposing)
    {
        ready = false;
        if (disposing && !IsDisposed)
        {
            preview?.Dispose();
            Icon?.Dispose();
        }
        base.Dispose(disposing);
    }
}
