using Gpx;
using Gpx.Components;

namespace WorkbenchExample;

// Actions (GPUI: actions!(workbench, [...])). Key bindings are in Program.cs; the palette lists the same commands.
public sealed record OpenPalette : IAction;
public sealed record ShowOrders : IAction;
public sealed record ShowSurface : IAction;
public sealed record ToggleSidebar : IAction;
public sealed record WidenSidebar : IAction;
public sealed record NarrowSidebar : IAction;
public sealed record FocusFilter : IAction;

/// <summary>Emitted by <see cref="WorkbenchState"/> after every change (the sidebar log subscribes to it).</summary>
public sealed record WorkbenchEvent(string What);

/// <summary>100,000 synthetic orders, generated deterministically. Rows are identified by their index (the grid's row key).</summary>
public sealed class Orders
{
    public const int Count = 100_000;
    static readonly string[] s_names = ["Northwind", "Contoso", "Fabrikam", "Tailspin", "Woodgrove", "Litware", "Proseware", "Adatum", "Wingtip", "Fourth Coffee"];
    static readonly string[] s_kinds = ["Traders", "Labs", "Foods", "Systems", "Supply", "Studio", "Partners", "Retail"];
    public static readonly string[] Regions = ["EMEA", "APAC", "AMER", "LATAM"];
    public static readonly string[] Statuses = ["open", "paid", "shipped", "returned"];

    public readonly string[] Customer = new string[Count];
    public readonly int[] Region = new int[Count];
    public readonly int[] Qty = new int[Count];
    public readonly int[] PriceCents = new int[Count];
    public readonly int[] Status = new int[Count];

    public Orders()
    {
        uint x = 2463534242;
        uint Next() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
        for (int i = 0; i < Count; i++)
        {
            Customer[i] = $"{s_names[Next() % s_names.Length]} {s_kinds[Next() % s_kinds.Length]} {i % 997 + 1}";
            Region[i] = (int)(Next() % Regions.Length);
            Qty[i] = 1 + (int)(Next() % 250);
            PriceCents[i] = 199 + (int)(Next() % 99_800);
            Status[i] = (int)(Next() % Statuses.Length);
        }
    }

    public static string Money(long cents) => (cents / 100m).ToString("#,0.00", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// The app state, shared by every view in the window (GPUI: one model entity that views observe and subscribe to).
/// Mutate it only through its methods: each one bumps <see cref="Revision"/>, notifies observers and emits a <see cref="WorkbenchEvent"/>.
/// </summary>
public sealed class WorkbenchState : IEventEmitter<WorkbenchEvent>
{
    public const float MinSidebar = 200, MaxSidebar = 520;

    readonly HashSet<int> _deleted = [];
    public Orders Data { get; } = new();
    public string DatasetName { get; private set; } = "Orders 2026";
    public string Filter { get; private set; } = "";
    /// <summary>The rows the grid shows (filtered, without deleted rows). A new object after every change, so the grid reconciles its selection by key.</summary>
    public IGridRows<int> Rows { get; private set; }
    public int DeletedCount => _deleted.Count;
    public float SidebarWidth { get; private set; } = 300;
    public bool SidebarVisible { get; private set; } = true;
    public string Tab { get; private set; } = "orders";
    public bool Animate { get; private set; } = true;
    public float Speed { get; private set; } = 1f;
    /// <summary>Render the live surface with a WGSL shader on the GPU (wgpu renderer) instead of CPU frames.</summary>
    public bool GpuSurface { get; private set; }
    public bool PaletteOpen { get; private set; }
    public bool DeleteDialogOpen { get; private set; }
    public bool Dark { get; private set; }
    public int Edits { get; private set; }
    public int SurfacePointerEvents { get; private set; }
    public SurfacePointerKind? LastSurfaceEvent { get; private set; }
    public Point LastSurfacePoint { get; private set; }
    public long Revision { get; private set; }
    public List<string> Log { get; } = [];

    public WorkbenchState() => Rows = BuildRows();

    IGridRows<int> BuildRows()
    {
        var keys = new List<int>(Orders.Count);
        bool filter = Filter.Length > 0;
        for (int i = 0; i < Orders.Count; i++)
        {
            if (_deleted.Contains(i)) continue;
            if (filter && !Data.Customer[i].Contains(Filter, StringComparison.OrdinalIgnoreCase)) continue;
            keys.Add(i);
        }
        return GridRows.From(keys);
    }

    public void SetDatasetName(string name, Context<WorkbenchState> cx)
    {
        if (name == DatasetName) return;
        DatasetName = name;
        Changed($"renamed to “{name}”", cx);
    }

    public void SetFilter(string filter, Context<WorkbenchState> cx)
    {
        filter = filter.Trim();
        if (filter == Filter) return;
        Filter = filter;
        Rows = BuildRows();
        Changed(filter.Length == 0 ? "filter cleared" : $"filter “{filter}”: {Rows.Count:N0} rows", cx);
    }

    /// <summary>Live while dragging the splitter: notifies without logging every pixel.</summary>
    public void SetSidebarWidth(float width, Context<WorkbenchState> cx)
    {
        width = Math.Clamp(width, MinSidebar, MaxSidebar);
        if (width == SidebarWidth) return;
        SidebarWidth = width;
        Revision++;
        cx.Notify();
    }

    public void ToggleSidebar(Context<WorkbenchState> cx)
    {
        SidebarVisible = !SidebarVisible;
        Changed(SidebarVisible ? "sidebar shown" : "sidebar hidden", cx);
    }

    public void SetTab(string tab, Context<WorkbenchState> cx)
    {
        if (tab == Tab) return;
        Tab = tab;
        Changed($"tab: {tab}", cx);
    }

    public void SetAnimate(bool on, Context<WorkbenchState> cx)
    {
        if (on == Animate) return;
        Animate = on;
        Changed(on ? "animation resumed" : "animation paused", cx);
    }

    public void SetGpuSurface(bool on, Context<WorkbenchState> cx)
    {
        if (on == GpuSurface) return;
        GpuSurface = on;
        Changed(on ? "surface: GPU rendering requested" : "surface: CPU frames", cx);
    }

    public void SetSpeed(float speed, Context<WorkbenchState> cx)
    {
        speed = Math.Clamp(speed, 0.25f, 4f);
        if (speed == Speed) return;
        Speed = speed;
        Changed($"speed ×{speed:0.##}", cx);
    }

    public void SetPaletteOpen(bool open, Context<WorkbenchState> cx)
    {
        if (open == PaletteOpen) return;
        PaletteOpen = open;
        Revision++;
        cx.Notify();
    }

    public void SetDeleteDialogOpen(bool open, Context<WorkbenchState> cx)
    {
        if (open == DeleteDialogOpen) return;
        DeleteDialogOpen = open;
        Revision++;
        cx.Notify();
    }

    public void SetDark(bool dark, Context<WorkbenchState> cx)
    {
        if (dark == Dark) return;
        Dark = dark;
        Changed(dark ? "dark theme" : "light theme", cx);
    }

    public void EditCustomer(int row, string text, Context<WorkbenchState> cx)
    {
        text = text.Trim();
        if (text.Length == 0 || text == Data.Customer[row]) return;
        Data.Customer[row] = text;
        Edits++;
        if (Filter.Length > 0) Rows = BuildRows();
        Changed($"row {row + 1}: customer “{text}”", cx);
    }

    public void EditQty(int row, string text, Context<WorkbenchState> cx)
    {
        if (!int.TryParse(text.Trim(), out var qty) || qty < 0) { Changed($"row {row + 1}: “{text}” is not a quantity", cx); return; }
        if (qty == Data.Qty[row]) return;
        Data.Qty[row] = qty;
        Edits++;
        Changed($"row {row + 1}: qty {qty}", cx);
    }

    public void Delete(IReadOnlyCollection<int> rows, Context<WorkbenchState> cx)
    {
        int n = 0;
        foreach (var r in rows) if (_deleted.Add(r)) n++;
        if (n == 0) return;
        Rows = BuildRows();
        Changed($"deleted {n:N0} rows", cx);
    }

    public void SurfaceInput(SurfacePointerEvent e, Context<WorkbenchState> cx)
    {
        SurfacePointerEvents++;
        LastSurfaceEvent = e.Kind;
        LastSurfacePoint = e.Position;
        Revision++;
        if (e.Kind is SurfacePointerKind.Down) Changed($"surface click at {e.Position.X:0},{e.Position.Y:0} px", cx);
        else cx.Notify();
    }

    void Changed(string what, Context<WorkbenchState> cx)
    {
        Revision++;
        Log.Insert(0, what);
        if (Log.Count > 8) Log.RemoveAt(Log.Count - 1);
        cx.Notify();
        cx.Emit<WorkbenchState, WorkbenchEvent>(new WorkbenchEvent(what));
    }
}
