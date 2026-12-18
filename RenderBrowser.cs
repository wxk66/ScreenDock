using Microsoft.Win32;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ScreenDock;

internal static class RenderBrowser
{
    private const string EdgeKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe";
    public static readonly Regex ProbeTitle = new(@"^ScreenProbe#([a-f0-9]{32}) (visible|hidden) focus=(?:true|false) frames=(\d+)");
    public static bool IsProbe(string title) => title.StartsWith("ScreenProbe#", StringComparison.Ordinal) && ProbeTitle.IsMatch(title);

    public static string EdgePath => Registry.GetValue(EdgeKey, "", null) is string path && File.Exists(path)
        ? path : throw new InvalidOperationException("未找到 Microsoft Edge，请检查是否已安装。");

    public static string Open(bool testing = false)
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenDock");
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, testing ? "test.html" : "visibility.html");
        using (var input = typeof(RenderBrowser).Assembly.GetManifestResourceStream("visibility.html")!)
        using (var output = File.Create(file)) input.CopyTo(output);
        string tag = Guid.NewGuid().ToString("N");
        string profile = Path.Combine(root, testing ? "ProbeEdge" : "RenderEdge");
        var start = new ProcessStartInfo(EdgePath)
        {
            ArgumentList = { $"--user-data-dir={profile}", "--no-first-run", "--disable-backgrounding-occluded-windows",
                "--new-window", $"{new Uri(file).AbsoluteUri}#{tag}" }
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动 Edge。");
        return $"ScreenProbe#{tag} ";
    }
}
