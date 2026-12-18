using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace ScreenDock;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args is ["--guard", var pipe])
        {
            Recovery.Watch(pipe);
            return;
        }
        using var instance = new Mutex(true, @"Local\ScreenDock.Main", out bool first);
        if (!first)
        {
            MessageBox.Show("浮屏已运行，请从任务栏打开。", "浮屏");
            return;
        }
        using var main = new Dashboard();
        Application.Run(main);
    }
}

internal sealed class Recovery : IDisposable
{
    private readonly AnonymousPipeServerStream server = new(PipeDirection.Out, HandleInheritability.Inheritable);
    private readonly StreamWriter writer;
    public Recovery()
    {
        using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--guard {server.GetClientHandleAsString()}")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true
        }) ?? throw new InvalidOperationException("无法启动窗口恢复进程。");
        server.DisposeLocalCopyOfClientHandle();
        writer = new StreamWriter(server) { AutoFlush = true };
    }
    public void Save(IEnumerable<Home> windows) => writer.WriteLine(JsonSerializer.Serialize(windows.ToArray()));
    public void Dispose()
    {
        try { writer.Dispose(); } catch (IOException) { }
        server.Dispose();
    }
    public static void Watch(string pipe)
    {
        Home[] windows = [];
        try
        {
            using var stream = new AnonymousPipeClientStream(PipeDirection.In, pipe);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is string line) windows = JsonSerializer.Deserialize<Home[]>(line) ?? [];
        }
        catch (Exception exception) when (exception is IOException or JsonException or ArgumentException) { }
        foreach (var window in windows.Where(item => item.Alive))
        {
            try { window.Restore(false); } catch (InvalidOperationException) { }
            try { TaskButton.Original((nint)window.Hwnd, true); } catch (System.Runtime.InteropServices.COMException) { }
        }
    }
}
