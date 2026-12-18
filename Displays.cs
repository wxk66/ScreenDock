using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ScreenDock;

internal sealed record Display(string Device, Rectangle Area, bool Trial, bool Offscreen = false)
{
    public static Display[] Available()
    {
        var screens = Screen.AllScreens;
        var physical = screens.OrderBy(screen => screen.Primary)
            .Select(screen => new Display(screen.DeviceName, screen.WorkingArea, screen.Primary)).ToArray();
        var primary = physical.FirstOrDefault(display => display.Trial);
        if (primary == null) return physical;
        var offscreen = primary.Area;
        offscreen.X = screens.Max(screen => screen.Bounds.Right) + 128;
        return [.. physical.Where(display => !display.Trial), new Display("Offscreen", offscreen, false, true), primary];
    }

    public override string ToString()
    {
        if (Offscreen) return "屏外托管（无需虚拟屏）";
        if (Trial) return "主屏平铺体验（窗口仍可见）";
        return $"扩展屏 {Device.Replace(@"\\.\DISPLAY", "")}    {Area.Width} × {Area.Height}";
    }

    public Rectangle[] Tiles(int count)
    {
        if (count == 0) return [];
        var candidates = Enumerable.Range(1, count).Select(columns => new
        {
            Columns = columns,
            Rows = (count + columns - 1) / columns
        }).Where(grid => Area.Width / grid.Columns >= 520 && Area.Height / grid.Rows >= 340);
        var best = candidates.MinBy(grid => Math.Abs(Math.Log((double)Area.Width * grid.Rows / (Area.Height * grid.Columns) / 1.55))
            + (grid.Columns * grid.Rows - count) * 0.22);
        if (best == null) throw new InvalidOperationException("屏幕空间不足，请减少托管窗口或提高扩展屏分辨率。");
        return Enumerable.Range(0, count).Select(index =>
        {
            int row = index / best.Columns, column = index % best.Columns;
            int columns = Math.Min(best.Columns, count - row * best.Columns);
            return Rectangle.FromLTRB(Area.Left + column * Area.Width / columns, Area.Top + row * Area.Height / best.Rows,
                Area.Left + (column + 1) * Area.Width / columns, Area.Top + (row + 1) * Area.Height / best.Rows);
        }).ToArray();
    }
}

internal sealed class VirtualDisplay(string executable)
{
    public static string? FindCli() => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
        .Select(folder => folder.Trim(' ', '"')).Where(Path.IsPathFullyQualified)
        .Select(folder => Path.Combine(folder, "vdd.exe")).FirstOrDefault(File.Exists);

    private async Task<(int Code, string Text)> Run(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(executable, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        }) ?? throw new InvalidOperationException("无法启动 vdd.exe。");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(); throw new TimeoutException("VDD 响应超时，请检查驱动及显示设置。"); }
        return (process.ExitCode, await output + "\n" + await errors);
    }

    private async Task<string?> Device(int index)
    {
        var result = await Run("list");
        if (result.Code <= 0) return null;
        var match = Regex.Match(result.Text, @$"Index:\s*{index}\s+-\s*Device:\s*(\\\\\.\\DISPLAY\d+)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    public async Task<(int Index, string Device)> Create()
    {
        var status = await Run("version");
        if (status.Code != 0 || !status.Text.Contains("Parsec", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请先启动 ParsecDisplay 并检查 Parsec VDD 驱动状态。");
        var existing = Display.Available();
        var added = await Run("add");
        if (added.Code is < 0 or > 15 || !added.Text.Contains("Added a virtual display", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("创建失败，请确认 ParsecDisplay 正在运行并且驱动可用。");
        for (int attempt = 0; attempt < 12; attempt++)
        {
            await Task.Delay(500);
            var device = await Device(added.Code);
            if (device != null && existing.All(item => item.Device != device) && Display.Available().Any(item => item.Device == device && !item.Trial))
                return (added.Code, device);
        }
        throw new InvalidOperationException($"VDD 已返回编号 {added.Code}，但未识别到对应扩展屏。请在 Windows 中切换到扩展模式，或在 ParsecDisplay 中移除它。");
    }

    public async Task Remove(int index, string device)
    {
        if (await Device(index) != device || !Display.Available().Any(item => !item.Trial && item.Device == device))
            throw new InvalidOperationException("显示器标识已变化，已取消移除。请在 ParsecDisplay 中核对。");
        if ((await Run($"remove {index}")).Code != 0) throw new InvalidOperationException("移除失败，请检查 ParsecDisplay。");
    }
}
