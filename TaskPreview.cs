using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace ScreenDock;

internal sealed class TaskPreview : IDisposable
{
    public const int ThumbnailMessage = 0x0323;
    private const int ForceIconicRepresentation = 7;
    private const int HasIconicBitmap = 10;
    private const int DisallowPeek = 11;
    private const int RenderFullContent = 2;

    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("dwmapi")] private static extern int DwmSetIconicThumbnail(nint window, nint bitmap, int flags);
    [DllImport("dwmapi")] private static extern int DwmInvalidateIconicBitmaps(nint window);
    [DllImport("user32")] private static extern bool PrintWindow(nint window, nint context, int flags);
    [DllImport("user32")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32")] private static extern nint GetAncestor(nint window, int flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint bitmap);

    private readonly Candidate source;
    private readonly nint proxy;
    private bool capturing;
    private bool disposed;
    private Size requested;

    public TaskPreview(Candidate source, nint proxy)
    {
        this.source = source;
        this.proxy = proxy;
        int enabled = 1;
        DwmSetWindowAttribute(proxy, ForceIconicRepresentation, ref enabled, sizeof(int));
        DwmSetWindowAttribute(proxy, HasIconicBitmap, ref enabled, sizeof(int));
        DwmSetWindowAttribute(proxy, DisallowPeek, ref enabled, sizeof(int));
    }

    public static bool OverTaskbar()
    {
        var root = GetAncestor(WindowFromPoint(Cursor.Position), 2);
        var name = new StringBuilder(64);
        GetClassName(root, name, name.Capacity);
        return name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    public void Refresh()
    {
        if (!disposed && !capturing) DwmInvalidateIconicBitmaps(proxy);
    }

    public async void Request(nint dimensions)
    {
        if (disposed) return;
        requested = new Size(Math.Min(1024, (int)(dimensions >> 16) & 0xffff), Math.Min(768, (int)dimensions & 0xffff));
        if (capturing || requested.Width == 0 || requested.Height == 0) return;
        capturing = true;
        var limit = requested;
        try
        {
            using var preview = await Task.Run(() => Capture(limit) ?? Placeholder(limit));
            if (disposed || requested != limit || Windows.Pid(source.Handle) != source.Pid) return;
            var bitmap = preview.GetHbitmap();
            try { DwmSetIconicThumbnail(proxy, bitmap, 0); }
            finally { DeleteObject(bitmap); }
        }
        catch (Exception exception) when (exception is ArgumentException or ExternalException or OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
        finally
        {
            capturing = false;
            if (requested != limit) Refresh();
        }
    }

    internal Bitmap? Capture(Size limit)
    {
        var bounds = Windows.Rect(source.Handle);
        if (bounds.Width <= 0 || bounds.Height <= 0 || (long)bounds.Width * bounds.Height > 16_777_216 ||
            Windows.Pid(source.Handle) != source.Pid || Windows.IsIconic(source.Handle)) return null;
        using var frame = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(frame))
        {
            var context = graphics.GetHdc();
            try { if (!PrintWindow(source.Handle, context, RenderFullContent)) return null; }
            finally { graphics.ReleaseHdc(context); }
        }
        double scale = Math.Min(1, Math.Min((double)limit.Width / bounds.Width, (double)limit.Height / bounds.Height));
        int width = Math.Max(1, (int)Math.Round(bounds.Width * scale));
        int height = Math.Max(1, (int)Math.Round(bounds.Height * scale));
        var image = new Bitmap(limit.Width, limit.Height);
        using var canvas = Graphics.FromImage(image);
        canvas.Clear(Color.FromArgb(22, 42, 61));
        canvas.DrawImage(frame, new Rectangle((limit.Width - width) / 2, (limit.Height - height) / 2, width, height));
        return image;
    }

    private static Bitmap Placeholder(Size limit)
    {
        var image = new Bitmap(Math.Min(280, limit.Width), Math.Min(150, limit.Height));
        using var graphics = Graphics.FromImage(image);
        graphics.Clear(Color.FromArgb(22, 42, 61));
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.DrawString("暂时无法预览", SystemFonts.MessageBoxFont!, Brushes.White, new Rectangle(Point.Empty, image.Size), format);
        return image;
    }

    public void Dispose()
    {
        disposed = true;
    }
}
