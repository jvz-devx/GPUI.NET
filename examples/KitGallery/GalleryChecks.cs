using Gpx;
using Gpx.ComponentKit;
using Gpx.Examples;

namespace KitGalleryExample;

interface IGalleryInput
{
    void Click(Point logical);
    void Keys(string keystrokes);
    void Text(string text);
    bool PrivateClipboard { get; }
}

// The driver injects input. AppKit batches Tab and checks toast count; the portable hosts
// check focus after each Tab, the status message and scrolling on smaller displays.
static class GalleryChecks
{
    static Bounds B(string probe) => Probe.RequireBounds(probe);

    public static async Task<bool> Exercise(SelfTestSession t, App cx, GalleryView view, Window window, float scale, IGalleryInput d)
    {
        Task Frames(int n = 2) => Probe.Frames(window, n);
        Task Keys(string keys)
        {
            d.Keys(keys);
            return Frames();
        }

        string[] probes = ["dark-switch", "btn-primary", "btn-destructive", "open-dialog", "file-menu", "sort", "grid"];
        if (!t.CheckPainted("layout:all-probes-painted", probes)) return false;
        var viewport = new Bounds(Point.Zero, window.ViewportSize);
        var body = view.BodyScroll;
        var bodyViewport = viewport.Intersect(body.Bounds);
        var offscreen = probes.Where(p => t.Portable && p is not ("sort" or "grid") &&
            !(p == "dark-switch" ? viewport : bodyViewport).Contains(B(p).Center)).ToList();

        void Capture(string name, KitTheme theme)
        {
            t.Capture(name, window,
                PixelProbe.At(scale, "primary-fill", "btn-primary", 5, -1, theme.Colors.Primary),
                PixelProbe.At(scale, "destructive-fill", "btn-destructive", 5, -1, theme.Colors.Destructive));
        }

        Capture("light", KitTheme.Neutral(KitTheme.Light));

        d.Click(B("open-dialog").Center);
        await Frames();
        t.Check("dialog:opens-on-click", view.DialogOpen, $"open={view.DialogOpen}");
        t.Capture("dialog-open", window);
        if (t.Portable)
        {
            bool stayedInside = true;
            for (int i = 0; i < 3; i++)
            {
                await Keys("tab");
                stayedInside &= window.FocusPath.Any(node => node.Id?.ToString().Contains("dialog:panel", StringComparison.Ordinal) == true);
            }
            t.Check("dialog:tab-stays-inside", view.DialogOpen && stayedInside, $"tab x3 inside dialog: {stayedInside}; focus: {string.Join("/", window.FocusPath.Select(node => node.Id))}");
        }
        else
        {
            await Keys("tab tab tab");
            t.Check("dialog:tab-stays-inside", view.DialogOpen, "tab x3 keeps the dialog open and focus trapped");
        }
        await Keys("escape");
        t.Check("dialog:escape-closes", !view.DialogOpen, view.Status);
        int opens = view.DialogOpens;
        await Keys("space");
        t.Check("dialog:focus-restored-to-opener", view.DialogOpen && view.DialogOpens == opens + 1, "space after escape reopened the dialog from the opener");
        await Keys("escape");

        // Dropdown: click opens, Down + Enter selects the first item.
        d.Click(B("file-menu").Center);
        await Frames();
        await Keys("down enter");
        t.Check("menu:keyboard-select", view.Status == "Menu: New file", view.Status);

        int toasts = t.Portable ? 0 : cx.Toasts().Count;
        await Keys("secondary-k");
        t.Check(t.Portable ? "palette:secondary-k-opens" : "palette:cmd-k-opens", view.PaletteOpen, $"open={view.PaletteOpen}");
        d.Text("toast");
        await Frames();
        await Keys("enter");
        t.Check("palette:runs-command", !view.PaletteOpen && (t.Portable ? view.Status == "Toast from palette." : cx.Toasts().Count == toasts + 1), view.Status);

        var initialOffset = body.Offset;
        Point FirstCell() => new(B("grid").Left + 64 + 40, B("grid").Top + 1 + 36 + 16);
        if (t.Portable)
        {
            if (!bodyViewport.Contains(B("grid").Center) || !bodyViewport.Contains(B("sort").Center) || !bodyViewport.Contains(FirstCell()))
            {
                // Place the sort button and the first rows together inside the scrolling body.
                body.ScrollBy(new Point(0, bodyViewport.Top + 8 - B("sort").Top));
                await Frames();
            }
            foreach (var probe in new[] { "sort", "grid" })
                if (!bodyViewport.Contains(B(probe).Center)) offscreen.Add(probe);
            if (!bodyViewport.Contains(FirstCell())) offscreen.Add("first grid cell");
            t.Check("layout:probes-inside-viewport", offscreen.Count == 0,
                $"viewport={viewport.Size}, body={bodyViewport}, scrollY={body.Offset.Y}, sort={B("sort").Center}, grid={B("grid").Center}, cell={FirstCell()}; outside: {string.Join(", ", offscreen)}");
        }
        d.Click(FirstCell());
        await Frames();
        await Keys("down shift-down shift-down");
        var sel = view.Grid.Selection;
        t.Check("grid:keyboard-range", sel.Cursor?.Row == 3 && sel.SelectedCount(view.Rows) == 3, $"cursor={sel.Cursor}, selected={sel.SelectedCount(view.Rows)}");
        if (d.PrivateClipboard && Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME") is { Length: > 0 })
        {
            await Keys("secondary-c");
            var text = cx.ReadClipboardText() ?? "";
            t.Check(t.Portable ? "grid:copy-tsv-private-clipboard" : "grid:copy-tsv-private-pasteboard", text.Split('\n').Length == 3 && text.Contains("Alan"), text.Replace("\n", "\\n"));
        }
        else if (t.Portable) t.Unavailable("grid:copy-tsv-private-clipboard", d.PrivateClipboard
            ? "GPX_PASTEBOARD_NAME not set: copy would write the real clipboard"
            : "this backend has no private clipboard (GPX_PASTEBOARD_NAME); a copy would write the desktop's clipboard");
        d.Click(B("sort").Center);
        await Frames();
        t.Check("grid:sort-keeps-selection", sel.Cursor?.Row == 3 && sel.IsRowSelected(1) && sel.IsRowSelected(3) && view.Rows.IndexOf(3) != 3,
            $"cursor={sel.Cursor}, row 3 now at index {view.Rows.IndexOf(3)}");

        // Light -> dark through the switch: colors change, geometry does not.
        if (t.Portable && body.Offset != initialOffset)
        {
            body.Offset = initialOffset;
            await Frames();
        }
        var before = probes.ToDictionary(p => p, B);
        d.Click(B("dark-switch").Center);
        await Frames(3);
        var dark = KitTheme.Neutral(KitTheme.Dark);
        t.Check("theme:dark", view.Dark && cx.KitTheme().Appearance == Gpx.Styling.ThemeAppearance.Dark, cx.KitTheme().Name);
        var moved = probes.Where(p => B(p) != before[p]).ToList();
        t.Check("theme:geometry-unchanged", moved.Count == 0, moved.Count == 0 ? "probe bounds identical" : "moved: " + string.Join(", ", moved));
        // Wait until the previous theme no longer covers either pixel probe.
        if (view.PulseDuration > TimeSpan.Zero)
        {
            await cx.BackgroundExecutor.Timer(view.PulseDuration);
            await Frames(1);
        }
        Capture("dark", dark);
        return true;
    }
}
