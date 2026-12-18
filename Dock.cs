namespace ScreenDock;

internal sealed class Entry(Candidate source, int number, Home home)
{
    public Candidate Source { get; private set; } = source;
    public int Number { get; } = number;
    public Home Home { get; set; } = home;
    public TaskButton? Button { get; set; }
    public bool Parked => Button != null;
    public nint Handle => Source.Handle;
    public long CheckAfter { get; set; }
    public Rectangle Tile { get; set; }
    public bool UpdateTitle()
    {
        if (!Home.Alive) return false;
        string title = Windows.Title(Handle);
        if (string.IsNullOrWhiteSpace(title) || Source.Title == title) return false;
        string previous = Source.DisplayTitle;
        Source = Source with { Title = title };
        if (previous == Source.DisplayTitle) return false;
        if (Button != null) Button.Text = $"浮屏 {Number}  ·  {Source.DisplayTitle}";
        return true;
    }
    public override string ToString() => $"{Number:00}      {(Parked ? "托管中" : "已召回")}      {Source.DisplayTitle}";
}

internal sealed class Dock : IDisposable
{
    public List<Entry> Entries { get; } = [];
    public Display? Target { get; private set; }
    public event Action? Changed;
    public event Action<string>? Error;
    private Recovery? recovery;

    public void Add(Candidate candidate, Display target)
    {
        if (Entries.Any(item => item.Handle == candidate.Handle)) return;
        if (Entries.Count != 0 && Target != target) throw new InvalidOperationException("请先结束现有托管。");
        var entry = new Entry(candidate, Enumerable.Range(1, Entries.Count + 1).First(number => Entries.All(item => item.Number != number)), Windows.Capture(candidate));
        Target = target;
        Entries.Add(entry);
        try { Park(entry); }
        catch { Entries.Remove(entry); throw; }
    }

    private void Save() => recovery?.Save(Entries.Where(item => item.Parked).Select(item => item.Home));

    public void Park(Entry entry)
    {
        if (entry.Parked || !entry.Home.Alive) return;
        Target!.Tiles(Entries.Count(item => item.Parked) + 1);
        entry.Home = Windows.Capture(entry.Source);
        recovery ??= new Recovery();
        entry.Button = new TaskButton(entry.Source, entry.Number, () =>
        {
            try { Recall(entry); }
            catch (Exception exception) { Error?.Invoke(exception.Message); }
        });
        try
        {
            Save();
            entry.Button.Present();
            Layout();
            TaskButton.Original(entry.Handle, false);
        }
        catch
        {
            Release(entry, false);
            Save();
            throw;
        }
        Changed?.Invoke();
    }

    private void Layout()
    {
        var parked = Entries.Where(item => item.Parked && item.Home.Alive).ToArray();
        if (parked.Length == 0) return;
        var tiles = Target!.Tiles(parked.Length);
        for (int index = 0; index < parked.Length; index++)
        {
            var entry = parked[index];
            entry.Tile = tiles[index];
            Windows.Move(entry.Handle, entry.Tile);
            entry.CheckAfter = Environment.TickCount64 + 850;
        }
    }

    private static void Release(Entry entry, bool activate)
    {
        if (!entry.Parked) return;
        if (entry.Home.Alive)
        {
            entry.Home.Restore(activate);
            TaskButton.Original(entry.Handle, true);
        }
        entry.Button!.Dispose();
        entry.Button = null;
        entry.CheckAfter = Environment.TickCount64 + 500;
    }

    public void Recall(Entry entry)
    {
        if (!entry.Parked) return;
        Release(entry, true);
        Save();
        Layout();
        Changed?.Invoke();
    }

    public void Stop(Entry entry)
    {
        Release(entry, false);
        Entries.Remove(entry);
        Save();
        Layout();
        Changed?.Invoke();
    }

    public void StopAll()
    {
        foreach (var entry in Entries.ToArray())
        {
            try { Release(entry, false); Entries.Remove(entry); }
            catch (Exception exception) { Error?.Invoke(exception.Message); }
        }
        if (Entries.Count == 0) Target = null;
        Save();
        Changed?.Invoke();
    }

    public void Tick(Display[] displays)
    {
        if (Entries.Count == 0) return;
        var current = displays.FirstOrDefault(item => item.Device == Target!.Device && item.Trial == Target.Trial);
        if (current == null)
        {
            StopAll();
            Error?.Invoke("托管屏已断开或变为主屏，已请求将窗口送回主屏。");
            return;
        }
        if (current != Target)
        {
            Target = current;
            try { Layout(); } catch { StopAll(); throw; }
        }
        bool preview = TaskPreview.OverTaskbar();
        foreach (var entry in Entries.ToArray())
        {
            if (!entry.Home.Alive) { Stop(entry); continue; }
            if (preview) entry.Button?.RefreshPreview();
            if (Environment.TickCount64 < entry.CheckAfter) continue;
            if (!entry.Parked)
            {
                if (Windows.IsIconic(entry.Handle))
                {
                    try { Park(entry); }
                    catch { Stop(entry); throw; }
                }
                continue;
            }
            if (Windows.IsIconic(entry.Handle))
            {
                Windows.Move(entry.Handle, entry.Tile);
                entry.CheckAfter = Environment.TickCount64 + 800;
                continue;
            }
            var actual = Windows.Rect(entry.Handle);
            bool onTarget = actual.Width > 0 && actual.Height > 0 &&
                current.Area.Contains(new Point(actual.Left + actual.Width / 2, actual.Top + actual.Height / 2));
            if (current.Offscreen && onTarget)
                onTarget = !Screen.AllScreens.Any(screen => screen.Bounds.IntersectsWith(actual));
            if (!onTarget)
            {
                Stop(entry);
                Error?.Invoke(current.Offscreen ? "窗口未能留在屏幕之外，已恢复至主屏。" : "窗口未留在托管屏，已结束该窗口的托管。");
            }
        }
    }

    public void Dispose()
    {
        try { StopAll(); } finally { recovery?.Dispose(); }
    }
}
