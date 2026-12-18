using System.Diagnostics;

namespace ScreenDock;

internal sealed class Dashboard : Form
{
    private static readonly Color Ink = Color.FromArgb(22, 42, 61);
    private static readonly Color Muted = Color.FromArgb(77, 98, 115);
    private static readonly Color Ocean = Color.FromArgb(0, 108, 103);
    private static readonly Color Paper = Color.FromArgb(242, 247, 248);
    private readonly Dock dock = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 200 };
    private readonly ComboBox screens = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
    private readonly CheckBox browsers = new() { Text = "只看浏览器", Checked = true, ForeColor = Muted };
    private readonly ListBox choices = MakeList();
    private readonly ListBox hosted = MakeList();
    private readonly Label status = new() { AutoEllipsis = true, ForeColor = Ocean };
    private readonly Label count = new() { ForeColor = Muted, TextAlign = ContentAlignment.MiddleRight };
    private readonly Label guide = new() { ForeColor = Muted };
    private readonly Button add, toggle, stop, clear, create, remove, launch;
    private readonly Label frames = new() { ForeColor = Ocean, AutoEllipsis = true };
    private string? pendingProbe;
    private long launchDeadline;
    private string? lastSample;
    private long lastChange;
    private Display[] displays = [];
    private (VirtualDisplay Cli, int Index, string Device)? created;
    private bool busy;
    private bool ending;
    private int ticks;

    public Dashboard()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 10);
        Text = "浮屏 · 窗口管理";
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Paper;
        ForeColor = Ink;
        ClientSize = new Size(820, 594);
        MinimumSize = Size;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        var header = Place(new Panel { BackColor = Ink }, 0, 0, 820, 84);
        header.Paint += (_, paint) =>
        {
            using var line = new Pen(Color.FromArgb(103, 229, 201), 2.4f);
            paint.Graphics.ScaleTransform(DeviceDpi / 96f, DeviceDpi / 96f);
            paint.Graphics.DrawRectangle(line, 30, 27, 32, 22);
            paint.Graphics.DrawLine(line, 40, 55, 52, 55);
            paint.Graphics.DrawLine(line, 46, 50, 46, 55);
            paint.Graphics.FillRectangle(Brushes.White, 48, 35, 19, 13);
        };
        header.Controls.Add(new Label { Text = "浮屏", Font = new Font(Font.FontFamily, 18, FontStyle.Bold), ForeColor = Color.White, Bounds = new Rectangle(82, 22, 100, 42) });
        header.Controls.Add(new Label { Text = "悬停编号图标看预览，单击召回，最小化后自动送回。", ForeColor = Color.FromArgb(203, 224, 231), TextAlign = ContentAlignment.MiddleRight, Bounds = new Rectangle(228, 20, 564, 44) });
        Heading("托管位置", 28, 109);
        Place(screens, 133, 108, 304, 32);
        create = ActionButton("虚拟屏选项", 452, 103, 140, ShowDisplayOptions);
        remove = ActionButton("移除", 602, 103, 76, async () => await ManageDisplay(true));
        ActionButton("显示设置", 688, 103, 104, () => Open("ms-settings:display"));
        Place(guide, 28, 155, 550, 35);
        launch = ActionButton("新建并托管 Edge", 602, 150, 190, LaunchEdge, true);
        Heading("可用窗口", 28, 200);
        Place(browsers, 179, 195, 122, 33);
        ActionButton("刷新", 310, 193, 84, RefreshChoices);
        Heading("已管理", 426, 200);
        Place(count, 610, 193, 182, 36);
        Place(choices, 28, 241, 366, 215);
        Place(hosted, 426, 241, 366, 215);
        add = ActionButton("托管所选窗口  →", 28, 472, 366, AddSelected, true);
        toggle = ActionButton("召回主屏", 426, 472, 124, Toggle, true);
        stop = ActionButton("结束托管", 562, 472, 108, () => { if (Selected != null) dock.Stop(Selected); });
        clear = ActionButton("全部恢复", 682, 472, 110, dock.StopAll);
        Place(status, 28, 523, 765, 36);
        Place(frames, 28, 559, 765, 32);
        screens.SelectedIndexChanged += (_, _) => UpdateButtons();
        browsers.CheckedChanged += (_, _) => RefreshChoices();
        choices.SelectedIndexChanged += (_, _) => UpdateButtons();
        hosted.SelectedIndexChanged += (_, _) => UpdateButtons();
        choices.DoubleClick += (_, _) => Run(AddSelected);
        hosted.DoubleClick += (_, _) => Run(Toggle);
        dock.Error += Fail;
        dock.Changed += RefreshEntries;
        timer.Tick += (_, _) => Run(Tick);
        Shown += (_, _) =>
        {
            RefreshDisplays();
            RefreshEntries();
            Info("网页停绘时，点「新建并托管 Edge」。独立配置不沿用原浏览器登录状态，持续绘制会增加功耗。");
            timer.Start();
        };
        FormClosing += (_, args) =>
        {
            if (busy && args.CloseReason == CloseReason.UserClosing) { args.Cancel = true; return; }
            ending = true;
            timer.Stop();
            dock.Changed -= RefreshEntries;
            dock.Dispose();
            timer.Dispose();
        };
        ResumeLayout();
    }

    private static ListBox MakeList()
    {
        var list = new ListBox { BorderStyle = BorderStyle.None, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 43 };
        list.DpiChangedAfterParent += (_, _) => list.ItemHeight = 43 * list.DeviceDpi / 96;
        list.DrawItem += (_, args) =>
        {
            if (args.Index < 0 || args.Index >= list.Items.Count) return;
            bool selected = (args.State & DrawItemState.Selected) != 0;
            using var fill = new SolidBrush(selected ? Color.FromArgb(213, 241, 236) : Color.White);
            args.Graphics.FillRectangle(fill, args.Bounds);
            var area = Rectangle.Inflate(args.Bounds, -12, 0);
            TextRenderer.DrawText(args.Graphics, list.Items[args.Index]?.ToString(), list.Font, area, selected ? Ocean : Ink,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        return list;
    }

    private TControl Place<TControl>(TControl control, int left, int top, int width, int height) where TControl : Control
    {
        control.SetBounds(left, top, width, height);
        Controls.Add(control);
        return control;
    }

    private void Heading(string text, int left, int top) => Place(new Label { Text = text, Font = new Font(Font.FontFamily, 11, FontStyle.Bold) }, left, top, 104, 30);

    private Button ActionButton(string text, int left, int top, int width, Action action, bool primary = false)
    {
        var button = Place(new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = primary ? Ocean : Color.White,
            ForeColor = primary ? Color.White : Ink, Cursor = Cursors.Hand }, left, top, width, 38);
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => Run(action);
        return button;
    }

    private Entry? Selected => hosted.SelectedItem as Entry;
    private Display? Target => screens.SelectedItem as Display;
    private void Run(Action action)
    {
        try { action(); } catch (Exception exception) { Fail(exception.Message); }
    }
    private void Info(string message) { status.ForeColor = Ocean; status.Text = message; }
    private void Fail(string message) { status.ForeColor = Color.Firebrick; status.Text = message; }
    private static void Open(string location) => Process.Start(new ProcessStartInfo(location) { UseShellExecute = true });

    private void AddSelected()
    {
        if (busy || choices.SelectedItem is not Candidate candidate || Target == null) return;
        dock.Add(candidate, Target);
        Info("已托管现有窗口。若网页停绘，使用「新建并托管 Edge」打开独立浏览器，再在里面打开目标网页。");
    }

    private void LaunchEdge()
    {
        if (busy || pendingProbe != null || Target == null) return;
        Target.Tiles(dock.Entries.Count(item => item.Parked) + 1);
        pendingProbe = RenderBrowser.Open();
        launchDeadline = Environment.TickCount64 + 20000;
        Info("正在打开独立 Edge，检测页加载完成后自动托管。请保持该页打开。");
        UpdateButtons();
    }

    private void FindProbe()
    {
        if (pendingProbe == null) return;
        var candidate = Windows.List().FirstOrDefault(item => item.ProcessName == "msedge" && item.Title.StartsWith(pendingProbe, StringComparison.Ordinal));
        if (candidate == null && Environment.TickCount64 < launchDeadline) return;
        pendingProbe = null;
        UpdateButtons();
        if (candidate == null || Target == null)
        {
            Fail("未找到绘制检测页。请完成 Edge 首次启动设置，再刷新并手动托管新窗口。");
            return;
        }
        dock.Add(candidate, Target);
        hosted.SelectedItem = dock.Entries.First(item => item.Handle == candidate.Handle);
        Info("已托管独立 Edge。点击编号图标召回，在地址栏打开目标网页，再最小化送回。");
    }

    private void UpdateFrames()
    {
        foreach (var entry in dock.Entries)
            if (entry.UpdateTitle()) hosted.Invalidate();
        var match = RenderBrowser.ProbeTitle.Match(Selected?.Source.Title ?? "");
        if (!match.Success)
        {
            lastSample = null;
            frames.Text = "";
            return;
        }
        if (lastSample != match.Value)
        {
            lastSample = match.Value;
            lastChange = Environment.TickCount64;
        }
        bool stalled = Environment.TickCount64 - lastChange > 2500;
        string state = match.Groups[2].Value == "hidden" ? "页面已隐藏" : "页面可见";
        frames.ForeColor = stalled ? Color.Firebrick : Ocean;
        frames.Text = $"检测页   ·   {state}   ·   {match.Groups[3].Value} 帧   ·   {(stalled ? "帧数停止更新，请检查屏幕连接与遮挡" : "观察帧数是否持续增加")}";
    }

    private void Toggle()
    {
        if (Selected is not Entry entry) return;
        if (entry.Parked) dock.Recall(entry); else dock.Park(entry);
    }

    private void UpdateButtons()
    {
        screens.Enabled = !busy && pendingProbe == null && dock.Entries.Count == 0;
        launch.Enabled = !busy && pendingProbe == null && Target != null;
        add.Enabled = !busy && choices.SelectedItem != null && Target != null;
        toggle.Enabled = stop.Enabled = Selected != null;
        toggle.Text = Selected?.Parked == false ? "送回托管" : "召回主屏";
        clear.Enabled = dock.Entries.Count != 0;
        create.Enabled = screens.Enabled && created == null;
        remove.Enabled = screens.Enabled && created != null && created.Value.Device == Target?.Device;
        guide.Text = Target switch
        {
            { Offscreen: true } => "窗口会移到所有屏幕之外。建议使用右侧的新建 Edge。",
            { Trial: true } => "主屏平铺时窗口仍可见，普通浏览器被遮住后可能停绘。",
            _ => "扩展屏的观看者可见托管内容。新建 Edge 使用独立配置。"
        };
    }

    private void RefreshChoices()
    {
        var handle = (choices.SelectedItem as Candidate)?.Handle;
        choices.BeginUpdate();
        choices.Items.Clear();
        foreach (var candidate in Windows.List().Where(item => (!browsers.Checked || item.Browser) && dock.Entries.All(entry => entry.Handle != item.Handle)))
        {
            choices.Items.Add(candidate);
            if (candidate.Handle == handle) choices.SelectedItem = candidate;
        }
        if (choices.Items.Count > 0 && choices.SelectedIndex < 0) choices.SelectedIndex = 0;
        choices.EndUpdate();
        UpdateButtons();
    }

    private void RefreshEntries()
    {
        var selected = Selected;
        hosted.BeginUpdate();
        hosted.Items.Clear();
        hosted.Items.AddRange(dock.Entries.ToArray());
        if (selected != null && dock.Entries.Contains(selected)) hosted.SelectedItem = selected;
        else if (hosted.Items.Count > 0) hosted.SelectedIndex = hosted.Items.Count - 1;
        hosted.EndUpdate();
        count.Text = $"{dock.Entries.Count(item => item.Parked)} 个托管中  /  共 {dock.Entries.Count} 个";
        if (dock.Entries.Count == 0) Info("当前没有托管窗口。");
        else if (dock.Entries.All(item => !item.Parked)) Info("已全部召回。最小化窗口会自动送回，点击「全部恢复」可结束管理。");
        else Info("点击编号图标召回，最小化自动送回。关闭浮屏会恢复所有窗口。");
        RefreshChoices();
    }

    private void RefreshDisplays(string? desired = null)
    {
        var current = Display.Available();
        if (desired == null && displays.SequenceEqual(current)) return;
        if (pendingProbe != null && !current.Contains(Target))
        {
            pendingProbe = null;
            Fail("屏幕已变化，已取消新窗口的自动托管。请确认目标屏后手动托管。");
        }
        desired ??= dock.Entries.Count > 0 ? dock.Target?.Device : Target?.Trial == false ? Target.Device : null;
        displays = current;
        screens.Items.Clear();
        screens.Items.AddRange(current);
        if (current.Length > 0) screens.SelectedIndex = Math.Max(0, Array.FindIndex(current, item => item.Device == desired));
        UpdateButtons();
    }

    private void Tick()
    {
        if (ending) return;
        if (++ticks % 5 == 0) RefreshDisplays();
        dock.Tick(displays);
        if (ticks % 2 == 0)
        {
            FindProbe();
            UpdateFrames();
        }
    }

    private void ShowDisplayOptions()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("用已安装的 Parsec VDD 创建", null, async (_, _) => await ManageDisplay(false));
        menu.Items.Add("查看 MttVDD 安装说明", null, (_, _) => Run(() => Open("https://v4.gh-proxy.org/https://github.com/VirtualDrivers/Virtual-Display-Driver/releases")));
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(create, new Point(0, create.Height));
    }

    private async Task ManageDisplay(bool deleting)
    {
        if (busy || dock.Entries.Count > 0) return;
        busy = true;
        UpdateButtons();
        try
        {
            if (deleting && created is { } owned)
            {
                if (MessageBox.Show(this, "移除此虚拟屏会改变桌面布局。请先移走其他窗口。继续吗？", "移除虚拟屏", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                await owned.Cli.Remove(owned.Index, owned.Device);
                created = null;
                Info("已发送移除请求。");
                return;
            }
            var path = VirtualDisplay.FindCli();
            if (path == null)
            {
                var answer = MessageBox.Show(this, "创建独立虚拟屏需要 Parsec VDD 驱动和 vdd.exe。也可直接连接已有的 spacedesk 扩展屏。\n\n是  ·  打开 Parsec VDD 下载页\n否  ·  手动选择已安装的 vdd.exe\n取消  ·  返回管理界面", "未找到 vdd.exe", MessageBoxButtons.YesNoCancel);
                if (answer == DialogResult.Yes) { Open("https://github.com/nomi-san/parsec-vdd/releases"); return; }
                if (answer != DialogResult.No) return;
                using var file = new OpenFileDialog { Filter = "Parsec VDD CLI|vdd.exe", CheckFileExists = true };
                if (file.ShowDialog(this) != DialogResult.OK) return;
                path = file.FileName;
            }
            if (MessageBox.Show(this, $"将运行 {path} 创建扩展屏，桌面布局可能发生变化。仅在信任此文件时继续。\n\n退出时保留该屏，若不再需要，请在退出前点击移除。", "创建虚拟屏", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            Info("正在等待 Windows 识别新屏幕…");
            var cli = new VirtualDisplay(path);
            var added = await cli.Create();
            created = (cli, added.Index, added.Device);
            RefreshDisplays(added.Device);
            Info("已选中新虚拟屏。结束全部托管后，可点击移除。");
        }
        catch (Exception exception) { Fail(exception.Message); }
        finally { busy = false; UpdateButtons(); }
    }
}
