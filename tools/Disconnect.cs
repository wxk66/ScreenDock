namespace ScreenDock;

internal static class Disconnect
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args is ["--guard", var pipe])
        {
            Recovery.Watch(pipe);
            return 0;
        }
        if (args is ["--render"] or ["--render", "--isolated"]) return RenderProbe.Run(args.Length == 2);
        if (args is ["--offscreen"] or ["--offscreen", "--isolated"]) return RenderProbe.Run(args.Length == 2, offscreen: true);
        if (args is ["--dashboard"]) return RenderProbe.DashboardTest();
        using var window = new Form { Text = "浮屏断屏验证", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(100, 100, 720, 450) };
        using var dock = new Dock();
        window.Show();
        Application.DoEvents();
        var before = Windows.Rect(window.Handle);
        var primary = Screen.PrimaryScreen!.WorkingArea;
        var target = new Display("Simulated", new Rectangle(primary.Left + 10, primary.Top + 10, 650, 400), false);
        var candidate = new Candidate(window.Handle, Environment.ProcessId, "Disconnect", window.Text);
        dock.Add(candidate, target);
        Application.DoEvents();
        if (Windows.Rect(window.Handle) != target.Area || !dock.Entries.Single().Parked) return 1;
        string? message = null;
        dock.Error += text => message = text;
        dock.Tick(Display.Available());
        Application.DoEvents();
        Console.WriteLine($"{message} 原位置 {before} 当前位置 {Windows.Rect(window.Handle)}");
        return dock.Entries.Count == 0 && message != null && Windows.Rect(window.Handle) == before ? 0 : 2;
    }
}
