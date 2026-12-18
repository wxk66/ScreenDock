using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ScreenDock;

internal static class RenderProbe
{
    [DllImport("user32")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32")] private static extern bool PostMessageW(nint window, int message, nint param, nint data);

    private static void Pump(int milliseconds, Action? tick = null)
    {
        long until = Environment.TickCount64 + milliseconds;
        do
        {
            Application.DoEvents();
            tick?.Invoke();
            Thread.Sleep(100);
        } while (Environment.TickCount64 < until);
    }

    private static int ChangedPixels(Bitmap before, Bitmap after)
    {
        int changed = 0;
        for (int row = before.Height / 3; row < before.Height; row += 2)
        for (int column = 0; column < before.Width; column += 2)
        {
            if (before.GetPixel(column, row) != after.GetPixel(column, row)) changed++;
        }
        return changed;
    }

    public static int DashboardTest()
    {
        var initial = Windows.List().Select(item => item.Handle).ToHashSet();
        var previous = Windows.GetForegroundWindow();
        using var dashboard = new Dashboard();
        var probes = new List<Candidate>();
        try
        {
            dashboard.Show();
            Pump(500);
            var launch = dashboard.Controls.OfType<Button>().Single(button => button.Text == "新建并托管 Edge");
            for (int number = 1; number <= 2; number++)
            {
                launch.PerformClick();
                for (int retry = 0; retry < 110; retry++)
                {
                    Pump(200);
                    var candidate = Windows.List().FirstOrDefault(item => !initial.Contains(item.Handle) && item.ProcessName == "msedge" && item.DisplayTitle == "浮屏 · 绘制检测");
                    if (candidate != null) { probes.Add(candidate); initial.Add(candidate.Handle); }
                    if (launch.Enabled && probes.Count == number) break;
                }
                if (probes.Count != number || !dashboard.Controls.OfType<Label>().Any(label => label.Text.StartsWith($"{number} 个托管中"))) throw new Exception("自动托管失败");
            }
            dashboard.Activate();
            Pump(1000);
            var last = new int[2];
            for (int sample = 0; sample < 6; sample++)
            {
                Pump(2000);
                for (int index = 0; index < 2; index++)
                {
                    var title = Windows.Title(probes[index].Handle);
                    var match = Regex.Match(title, @" visible focus=(true|false) frames=(\d+)");
                    if (!match.Success || int.Parse(match.Groups[2].Value) <= last[index]) throw new Exception("双窗口停绘");
                    last[index] = int.Parse(match.Groups[2].Value);
                }
                Console.WriteLine($"双窗口 {last[0]} / {last[1]}   {dashboard.Controls.OfType<Label>().Single(label => label.Text.StartsWith("检测页")).Text}");
            }
            dashboard.Controls.OfType<Button>().Single(button => button.Text == "召回主屏").PerformClick();
            Pump(1200);
            ShowWindowAsync(probes.Last().Handle, 6);
            Pump(1800);
            if (!dashboard.Controls.OfType<Label>().Any(label => label.Text.StartsWith("2 个托管中"))) throw new Exception("最小化送回失败");
            var returned = Windows.Title(probes.Last().Handle);
            Pump(2200);
            var after = Windows.Title(probes.Last().Handle);
            if (after == returned || !after.Contains(" visible ")) throw new Exception("送回后停绘");
            Console.WriteLine("双窗口送回通过");
            return 0;
        }
        finally
        {
            dashboard.Close();
            foreach (var probe in probes)
            {
                if (Windows.Title(probe.Handle).StartsWith(probe.Title.Split(' ')[0] + " ")) PostMessageW(probe.Handle, 16, 0, 0);
            }
            Windows.SetForegroundWindow(previous);
        }
    }

    public static int Run(bool isolated, bool offscreen = false)
    {
        var page = new Uri(Path.GetFullPath("tools/visibility.html"));
        string tag = Guid.NewGuid().ToString("N");
        string prefix = $"ScreenProbe#{tag} ";
        var previous = Windows.GetForegroundWindow();
        if (isolated) prefix = RenderBrowser.Open(true);
        else Process.Start(new ProcessStartInfo(RenderBrowser.EdgePath) { ArgumentList = { "--new-window", "--inprivate", $"{page.AbsoluteUri}#{tag}" } })?.Dispose();
        Candidate? candidate = null;
        for (int retry = 0; retry < 100 && candidate == null; retry++)
        {
            Pump(150);
            candidate = Windows.List().FirstOrDefault(item => item.ProcessName == "msedge" && item.Title.StartsWith(prefix));
        }
        if (candidate == null) throw new Exception("未找到测试页");
        var handle = candidate.Handle;
        int failures = 0;
        try
        {
            var displays = Display.Available().Where(display => display.Offscreen == offscreen);
            foreach (var screen in displays.OrderByDescending(item => item.Trial))
            {
                Console.WriteLine($"{screen.Device} {screen.Area}");
                var target = screen with { Area = new Rectangle(screen.Area.Left + 32, screen.Area.Top + 32, 850, 560) };
                using var dock = new Dock();
                dock.Error += Console.WriteLine;
                void Tick() => dock.Tick([target]);
                int Read(out string state)
                {
                    for (int attempt = 0; attempt < 8 && Windows.Pid(handle) == candidate.Pid; attempt++)
                    {
                        var title = Windows.Title(handle);
                        if (title.StartsWith(prefix, StringComparison.Ordinal))
                        {
                            var match = Regex.Match(title, @"(visible|hidden) focus=(true|false) frames=(\d+)");
                            if (match.Success)
                            {
                                state = match.Groups[1].Value;
                                return int.Parse(match.Groups[3].Value);
                            }
                        }
                        Pump(120, Tick);
                    }
                    throw new Exception($"读不到测试页帧数。同一进程 {Windows.Pid(handle) == candidate.Pid}，最小化 {Windows.IsIconic(handle)}，窗口位置 {Windows.Rect(handle)}");
                }
                using var proxy = new Form();
                using var preview = new TaskPreview(candidate, proxy.Handle);
                void Measure(string label, bool expectFrames)
                {
                    Pump(1600, Tick);
                    var start = Read(out var initial);
                    using var before = preview.Capture(new Size(425, 280)) ?? throw new Exception("无法获取第一张预览");
                    Pump(2200, Tick);
                    var end = Read(out var final);
                    using var after = preview.Capture(new Size(425, 280)) ?? throw new Exception("无法获取第二张预览");
                    int changes = ChangedPixels(before, after);
                    Console.WriteLine($"{label} {initial} {start} -> {final} {end} 变化采样点 {changes} {Windows.Rect(handle)}");
                    if (expectFrames && (final != "visible" || end <= start || changes == 0)) failures++;
                    if (offscreen && Screen.AllScreens.Any(display => display.Bounds.IntersectsWith(Windows.Rect(handle)))) failures++;
                }
                Windows.Move(handle, target.Area);
                Measure("仅移动", isolated);
                dock.Add(candidate, target);
                Measure("托管", true);
                if (!offscreen)
                {
                    using var cover = new Form { StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None,
                        Bounds = Rectangle.Inflate(target.Area, 10, 10), Text = "遮挡测试", BackColor = Color.SlateGray };
                    cover.Show();
                    Measure("遮挡", !target.Trial || isolated);
                    cover.Hide();
                    Measure("移开遮挡", true);
                }
                dock.Recall(dock.Entries.Single());
                Pump(900, Tick);
                if (!Screen.PrimaryScreen!.Bounds.IntersectsWith(Windows.Rect(handle))) failures++;
                if (!ShowWindowAsync(handle, 6)) throw new Exception("无法最小化测试窗口");
                Measure("最小化送回", true);
                if (!dock.Entries.Single().Parked || Windows.IsIconic(handle)) failures++;
            }
        }
        finally
        {
            if (Windows.Title(handle).StartsWith(prefix)) PostMessageW(handle, 16, 0, 0);
            Windows.SetForegroundWindow(previous);
        }
        return failures == 0 ? 0 : 1;
    }
}
