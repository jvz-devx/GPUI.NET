using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Compare;

namespace CompareAvalonia;

/// <summary>One grid row. Cell text is formatted when the binding reads it, as Gpx formats a cell when it renders.</summary>
public sealed class OrderRow(Orders data, int key)
{
    public int Key => key;
    public string Number => data.Number(key);
    public string Customer => data.Customer[key];
    public string Region => Orders.Regions[data.Region[key]];
    public string Qty => data.Qty[key].ToString(CultureInfo.InvariantCulture);
    public string Price => data.Price(key);
    public string Total => data.Total(key);
    public string Status => Orders.Statuses[data.Status[key]];
}

public sealed partial class MainWindow : Window
{
    readonly Orders _data = new();
    readonly OrderRow[] _rows;
    string _filter = "";
    int _count;
    int _frames;

    public MainWindow()
    {
        InitializeComponent();
        _rows = new OrderRow[Orders.Count];
        for (int i = 0; i < Orders.Count; i++) _rows[i] = new OrderRow(_data, i);
        ApplyFilter("");
        FilterBox.TextChanged += (_, _) => ApplyFilter(FilterBox.Text ?? "");
        Grid.SelectionChanged += (_, _) => UpdateStatus();
        AnimateBox.IsChecked = Bench.AnimateAtStart;
        Busy.IsIndeterminate = Bench.AnimateAtStart;
        AnimateBox.IsCheckedChanged += (_, _) => Busy.IsIndeterminate = AnimateBox.IsChecked == true;
        Opened += (_, _) => OnOpened();
    }

    void ApplyFilter(string text)
    {
        text = text.Trim();
        if (text == _filter && Grid.ItemsSource is not null) return;
        _filter = text;
        var keys = _data.Filter(text);
        var visible = new List<OrderRow>(keys.Count);
        foreach (int k in keys) visible.Add(_rows[k]);
        _count = visible.Count;
        Grid.ItemsSource = visible;
        UpdateStatus();
    }

    void UpdateStatus() =>
        Status.Text = $"{_count:N0} rows · {Grid.SelectedItems.Count:N0} selected · filter: {(_filter.Length == 0 ? "(none)" : _filter)}";

    void OnOpened()
    {
        Bench.Mark("OPENED", $"\"backend\":\"{Program.Backend}\"");
        var compositor = ElementComposition.GetElementVisual(this)?.Compositor;
        if (compositor is null) { Bench.Mark("ERROR", "\"what\":\"no compositor\""); return; }
        // Rendered completes on the render thread after the batch committed now has been rendered and presented.
        compositor.RequestCompositionBatchCommitAsync().Rendered.ContinueWith(_ =>
        {
            Bench.MarkFirstFrame("avalonia", Program.Backend);
            Dispatcher.UIThread.Post(AfterFirstFrame);
        }, TaskScheduler.Default);
    }

    void AfterFirstFrame()
    {
        if (Bench.ExitAfterFirstFrame) { Quit(); return; }
        if (!Bench.Scripted) return;
        DispatcherTimer.RunOnce(() =>
        {
            Bench.StartWorkload();
            if (Bench.Workload == "idle") DispatcherTimer.RunOnce(Finish, TimeSpan.FromSeconds(Bench.Seconds));
            else RequestAnimationFrame(OnFrame);
        }, TimeSpan.FromSeconds(Bench.SettleSeconds));
    }

    // CMP_TRACE_FRAMES=1 (macOS and Windows, where no external present hook exists): the time each frame's composition batch
    // finished rendering on the render thread, i.e. after its present call. Written as CMP_FRAMES at the end.
    readonly List<long> _rendered = [];
    object? _lastBatch;

    void TraceFrame()
    {
        var batch = ElementComposition.GetElementVisual(this)?.Compositor.RequestCompositionBatchCommitAsync();
        if (batch is null || ReferenceEquals(batch, _lastBatch)) return;
        _lastBatch = batch;
        batch.Rendered.ContinueWith(_ => { long t = Bench.NowNs(); lock (_rendered) _rendered.Add(t); }, TaskScheduler.Default);
    }

    // CMP_TRACE_SAMPLES=1: Avalonia's Wayland backend runs RequestAnimationFrame about every 0.25 ms and every call gets a new
    // composition batch, so most samples never reach the screen. Each batch records its sample and the time the render thread
    // processed it (CompositionBatch.Processed completes synchronously there, before that thread renders and swaps), so
    // tools/latency.py can pair a presented frame with the newest batch processed before its commit.
    object? _sampleBatch;
    long[]? _sampleEntry;
    readonly List<long[]> _batches = [];

    void NoteSample(long now)
    {
        Bench.NoteSample(now);
        var batch = ElementComposition.GetElementVisual(this)?.Compositor.RequestCompositionBatchCommitAsync();
        if (batch is null) return;
        if (ReferenceEquals(batch, _sampleBatch)) { _sampleEntry![0] = now; return; }
        var entry = new long[] { now, 0 };
        lock (_batches) _batches.Add(entry);
        batch.Processed.ContinueWith(_ => Volatile.Write(ref entry[1], Bench.NowNs()), TaskContinuationOptions.ExecuteSynchronously);
        _sampleBatch = batch;
        _sampleEntry = entry;
    }

    void OnFrame(TimeSpan _)
    {
        long now = Bench.NowNs();
        double t = Bench.WorkloadSeconds(now);
        _frames++;
        if (Bench.TraceSamples) NoteSample(now);
        if (Bench.TraceFrames) TraceFrame();
        switch (Bench.Workload)
        {
            case "scroll": ScrollTo(Bench.ScrollY(t)); break;
            case "type":
                string text = Bench.TypedText(t);
                if (FilterBox.Text != text) FilterBox.Text = text;
                break;
            case "resize":
                var (w, h) = Bench.SizeAt(t);
                if (Width != w || Height != h) { Width = w; Height = h; }
                break;
            default: Bench.Mark("ERROR", $"\"what\":\"unknown workload {Bench.Workload}\""); Quit(); return;
        }
        if (Bench.WorkloadFinished(now)) Finish();
        else RequestAnimationFrame(OnFrame);
    }

    // DataGrid has no public pixel-offset API. Scroll it the way a touchpad or touch pan does: a scroll gesture event carrying
    // the pixel delta from the offset applied so far to the target offset.
    double _scrolled;
    DataGridRowsPresenter? _rowsPresenter;
    bool _reportedUnhandled;
    void ScrollTo(double y)
    {
        double delta = y - _scrolled;
        if (delta == 0) return;
        _rowsPresenter ??= Grid.GetVisualDescendants().OfType<DataGridRowsPresenter>().FirstOrDefault();
        if (_rowsPresenter is null) return;
        var e = new Avalonia.Input.ScrollGestureEventArgs(1, new Vector(0, delta));
        _rowsPresenter.RaiseEvent(e);
        if (!e.Handled && !_reportedUnhandled) { _reportedUnhandled = true; Bench.Mark("ERROR", "\"what\":\"scroll gesture not handled\""); }
        _scrolled = y;
    }

    int FirstVisibleRow()
    {
        int first = -1;
        foreach (var row in Grid.GetVisualDescendants().OfType<DataGridRow>())
            if (row.IsVisible && row.DataContext is OrderRow r && (first < 0 || r.Key < first)) first = r.Key;
        return first;
    }

    void Finish()
    {
        Bench.MarkDone($"\"framework\":\"avalonia\",\"frames_requested\":{_frames},\"first_visible_row\":{FirstVisibleRow()},\"rows\":{_count},\"filter\":\"{_filter}\",\"width\":{Bounds.Width:F0},\"height\":{Bounds.Height:F0}");
        if (Bench.TraceSamples)
            lock (_batches) Bench.Mark("BATCHES", "\"sample_processed_ns\":[" + string.Join(",", _batches.Where(e => e[1] != 0).Select(e => $"[{e[0]},{e[1]}]")) + "]");
        if (Bench.TraceFrames) lock (_rendered) Bench.Mark("FRAMES", "\"rendered_ns\":[" + string.Join(",", _rendered) + "]");
        Quit();
    }

    static void Quit() => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
}
