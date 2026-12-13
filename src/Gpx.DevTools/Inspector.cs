// Element inspector: pick an element, highlight its bounds and clip, show its rows in a panel above the app.
// Installed per window; zero per-frame cost until activated (only an input interceptor is installed).
// Hotkey cmd-alt-i: inactive -> active + pick mode; picking -> stop picking; active -> off. Escape: leave pick mode, then (with a
// selection) off; with nothing picked or selected Escape belongs to the app. Every event the inspector consumes is consumed whole
// (the key-up of a consumed key-down, the mouse-up of a consumed mouse-down), so none of it reaches the app or a running
// input recording (Window.StartRecording records only what passes the InputInterceptor).
using Gpx.Styling;

namespace Gpx.DevTools;

/// <summary>Per-window element inspector. Create with <see cref="Install"/>; data comes from Window.Inspector /
/// Window.Diagnostics hooks, InputSnapshot / FocusPath / InputInterceptor and StyleProvenance.</summary>
public sealed class Inspector : IWindowInspector
{
    /// <summary>Highlight colors (also what the Mac self-test looks for).</summary>
    internal static readonly Rgba HoverFill = Rgba.FromRgba(0x3b82f640), HoverEdge = Rgba.FromRgb(0x3b82f6),
        SelectedEdge = Rgba.FromRgb(0xff00ff), ClipEdge = Rgba.FromRgb(0xff9900), PanelBg = Rgba.FromRgba(0x101018eb);

    readonly Window _window;
    readonly Func<PlatformInput, Window, App, bool>? _previousInterceptor;
    Point? _hoverPoint;
    bool _profiledBefore;
    string? _swallowKeyUp;      // key of a consumed key-down: its key-up is consumed too
    MouseButton? _swallowMouseUp; // button of a consumed mouse-down: its mouse-up is consumed too (pick mode ends on the down)

    Inspector(Window window)
    {
        _window = window;
        _previousInterceptor = window.InputInterceptor;
        window.InputInterceptor = Intercept;
    }

    /// <summary>Installs the inspector on a window (inactive; press <see cref="Hotkey"/> or call <see cref="Activate"/>).</summary>
    public static Inspector Install(Window window) => new(window);

    /// <summary>Toggle key, parsed with Keystroke.Parse. Default cmd-alt-i.</summary>
    public Keystroke Hotkey { get; set; } = Keystroke.Parse("cmd-alt-i");
    /// <summary>The inspector receives frame data and paints its overlay.</summary>
    public bool Active { get; private set; }
    /// <summary>Mouse moves highlight, a click selects; app pointer input is withheld meanwhile.</summary>
    public bool PickMode { get; private set; }
    /// <summary>Show the detail panel for the selection.</summary>
    public bool ShowPanel { get; set; } = true;
    /// <summary>Node under the pointer while picking.</summary>
    public InspectorNode? Hovered { get; private set; }
    /// <summary>Selected node (re-resolved by element id every frame).</summary>
    public InspectorNode? Selected { get; private set; }
    /// <summary>Last frame report.</summary>
    public FrameReport? LastFrame { get; private set; }
    /// <summary>Input state after the last frame.</summary>
    public InputSnapshot? LastInput { get; private set; }
    /// <summary>Raised after selection, hover or activation changed.</summary>
    public event Action<Inspector>? Changed;

    bool IWindowInspector.CaptureNodes => Active;

    /// <summary>Starts receiving frames and painting the overlay.</summary>
    public void Activate(bool pick = false)
    {
        if (!Active)
        {
            Active = true;
            // Style provenance records the preset (Source) of each style value only while enabled; the refresh below re-renders, so
            // presets that run during render are attributed from now on. Dev builds only (DevTools is not in Release).
            if (StyleProvenance.IsSupported) StyleProvenance.Enabled = true;
            // The frame section shows where frames spent their time (FrameProfile) and the last long frame.
            _profiledBefore = _window.Diagnostics.ProfileFrames;
            _window.Diagnostics.ProfileFrames = true;
            _window.Inspector = this;
            _window.Diagnostics.PaintOverlay += Paint;
        }
        PickMode = pick;
        Refresh("inspector on");
    }

    /// <summary>Stops: detaches from the window's inspector hooks (no per-frame cost afterwards).</summary>
    public void Deactivate()
    {
        if (!Active) return;
        Active = false; PickMode = false; Hovered = null; Selected = null; LastFrame = null; LastInput = null;
        if (ReferenceEquals(_window.Inspector, this)) _window.Inspector = null;
        if (!_window.IsClosed) _window.Diagnostics.ProfileFrames = _profiledBefore;
        _window.Diagnostics.PaintOverlay -= Paint;
        Refresh("inspector off");
    }

    /// <summary>Enters or leaves pick mode (activates first).</summary>
    public void SetPickMode(bool on) { if (on) Activate(true); else { PickMode = false; Hovered = null; _hoverPoint = null; Refresh("pick off"); } }

    /// <summary>Highlights the node at a window point (as a pointer move in pick mode does).</summary>
    public InspectorNode? HoverAt(Point p)
    {
        _hoverPoint = p;
        Hovered = LastFrame is null ? null : InspectorModel.Pick(LastFrame.Nodes, p);
        Refresh("pick hover");
        return Hovered;
    }

    /// <summary>Selects the node at a window point (as a click in pick mode does) and leaves pick mode.</summary>
    public InspectorNode? SelectAt(Point p)
    {
        Select(LastFrame is null ? null : InspectorModel.Pick(LastFrame.Nodes, p));
        PickMode = false; Hovered = null; _hoverPoint = null;
        return Selected;
    }

    /// <summary>Selects a node (null clears).</summary>
    public void Select(InspectorNode? node) { Selected = node; Refresh("select"); }

    /// <summary>Selects the first node whose element id ends with the name; returns it.</summary>
    public InspectorNode? SelectById(string lastId) { Select(LastFrame is null ? null : InspectorModel.FindById(LastFrame.Nodes, lastId)); return Selected; }

    /// <summary>Rows for the selection (empty when nothing is selected).</summary>
    public IReadOnlyList<InspectorRow> Rows(App cx)
        => Selected is null || LastFrame is null ? Array.Empty<InspectorRow>()
           : InspectorModel.Describe(LastFrame.Nodes, Selected, LastFrame, LastInput, _window.FocusPath, cx.Theme(), _window.Diagnostics);

    void IWindowInspector.OnFrame(Window window, FrameReport report) => OnFrame(window, report);

    /// <summary>Receives a frame from the window (IWindowInspector): records the report and repaints the overlay.</summary>
    internal void OnFrame(Window window, FrameReport report)
    {
        if (!Active || !ReferenceEquals(window, _window)) return;
        LastFrame = report;
        LastInput = window.InputSnapshot();
        if (Selected is { } s) Selected = InspectorModel.Resolve(report.Nodes, s);
        if (PickMode && _hoverPoint is { } hp) Hovered = InspectorModel.Pick(report.Nodes, hp);
    }

    bool Intercept(PlatformInput e, Window w, App cx)
    {
        if (e is KeyUpEvent up && _swallowKeyUp is { } key && string.Equals(up.Keystroke.Key, key, StringComparison.OrdinalIgnoreCase))
        {
            _swallowKeyUp = null;
            return true;
        }
        if (e is MouseUpEvent mouseUp && mouseUp.Button == _swallowMouseUp)
        {
            _swallowMouseUp = null;
            return true;
        }
        // A fresh press means the consumed press before it lost its release (focus moved away, or macOS sent no keyUp for a
        // Cmd key equivalent). Forget that press, so this one's repeats and release reach the app.
        if (e is KeyDownEvent { IsHeld: false } fresh && string.Equals(fresh.Keystroke.Key, _swallowKeyUp, StringComparison.OrdinalIgnoreCase))
            _swallowKeyUp = null;
        if (e is MouseDownEvent { Button: var pressed } && pressed == _swallowMouseUp) _swallowMouseUp = null;
        if (e is KeyDownEvent k)
        {
            // A repeat of a consumed key stays consumed even when that key changed what Escape means (Escape left pick mode).
            if (k.IsHeld && _swallowKeyUp is { } held && string.Equals(k.Keystroke.Key, held, StringComparison.OrdinalIgnoreCase)) return true;
            bool hotkey = k.Keystroke.Modifiers == Hotkey.Modifiers && string.Equals(k.Keystroke.Key, Hotkey.Key, StringComparison.OrdinalIgnoreCase);
            // Escape is the inspector's only while it shows something to dismiss (pick mode or a selection).
            bool escape = Active && (PickMode || Selected is not null) && k.Keystroke.Key == "escape" && k.Keystroke.Modifiers == default;
            if (hotkey || escape)
            {
                _swallowKeyUp = k.Keystroke.Key;
                if (k.IsHeld) return true;   // auto-repeat of a consumed key: consumed, no second toggle
                if (hotkey) { if (!Active) Activate(true); else if (PickMode) SetPickMode(false); else Deactivate(); }
                else if (PickMode) SetPickMode(false);
                else Deactivate();
                return true;
            }
        }
        if (PickMode)
        {
            switch (e)
            {
                case MouseMoveEvent m: HoverAt(m.Position); return true;
                case MouseDownEvent d: _swallowMouseUp = d.Button; SelectAt(d.Position); return true;
                case MouseUpEvent: return true;
            }
        }
        return _previousInterceptor?.Invoke(e, w, cx) ?? false;
    }

    void Refresh(string why)
    {
        _window.Refresh(new InvalidationReason(InvalidationKind.Refresh, null, why));
        Changed?.Invoke(this);
    }

    void Paint(Window w, App cx)
    {
        if (PickMode && Hovered is { } h)
        {
            w.PaintQuad(Ui.Fill(h.Bounds, HoverFill));
            w.PaintQuad(Ui.Outline(h.Bounds, HoverEdge));
        }
        if (Selected is { } s)
        {
            var mask = s.ContentMask;
            var vpb = new Bounds(new Point(0, 0), w.ViewportSize);
            bool clips = mask.Intersect(s.Bounds) != s.Bounds;          // the clip cuts the node
            bool window = mask.Intersect(vpb) == vpb;                    // the clip is just the window
            if (clips && !window && mask.Intersects(s.Bounds))
                w.PaintQuad(Ui.Outline(mask, ClipEdge, BorderStyle.Dashed));
            w.PaintQuad(Ui.Quad(s.Bounds, Corners.Zero, Background.Solid(Rgba.Transparent), Edges.All(2), SelectedEdge));
        }
        var focus = Selected ?? (PickMode ? Hovered : null);
        if (ShowPanel && focus is not null && LastFrame is not null)
        {
            var rows = InspectorModel.Describe(LastFrame.Nodes, focus, LastFrame, LastInput, w.FocusPath, cx.Theme(), w.Diagnostics);
            PaintPanel(w, cx, rows);
        }
        else if (ShowPanel && PickMode)
            PaintPanel(w, cx, new[] { new InspectorRow("inspector", "pick", "move the pointer, click to select, Esc to stop") });
    }

    /// <summary>Panel placement: the first corner (top-right, top-left, bottom-right, bottom-left) whose rectangle does not cover
    /// the inspected node; otherwise right-aligned in the larger free band below or above the node, with its height capped to
    /// that band (MaxHeight is null when the panel's natural height fits).</summary>
    internal static (Point Origin, float? MaxHeight) PanelPlacement(Size viewport, Size panel, Bounds? avoid)
    {
        const float m = 8;
        float right = MathF.Max(m, viewport.Width - panel.Width - m), bottom = MathF.Max(m, viewport.Height - panel.Height - m);
        if (avoid is not { } a) return (new Point(right, m), null);
        Span<Point> corners = [new(right, m), new(m, m), new(right, bottom), new(m, bottom)];
        foreach (var c in corners)
            if (!new Bounds(c, panel).Intersects(a)) return (c, null);
        float below = viewport.Height - a.Bottom - 2 * m, above = a.Top - 2 * m;
        if (MathF.Max(below, above) < 60) return (new Point(right, m), null);   // no band: cover the node rather than vanish
        return below >= above
            ? (new Point(right, a.Bottom + m), panel.Height > below ? below : null)
            : (new Point(right, MathF.Max(m, a.Top - m - MathF.Min(panel.Height, above))), panel.Height > above ? above : null);
    }

    static AnyElement BuildPanel(IReadOnlyList<InspectorRow> rows, float width, float? maxHeight)
    {
        var panel = Ui.Div().Id(InspectorModel.PanelId).Flex().FlexCol().P2().W(Length.Px(width)).Bg(PanelBg)
            .TextColor(Rgba.FromRgb(0xe6e6f0)).TextXs();
        if (maxHeight is { } mh) panel = panel.MaxH(Length.Px(mh)).OverflowHidden();
        string? section = null;
        foreach (var r in rows.Take(64))
        {
            if (r.Section != section)
            {
                section = r.Section;
                panel = panel.Child(Ui.Div().TextColor(Rgba.FromRgb(0x8aa2ff)).Child(Ui.Text(section.ToUpperInvariant())));
            }
            panel = panel.Child(Ui.Text($"{r.Key}: {r.Value}"));
        }
        return panel.IntoElement();
    }

    void PaintPanel(Window w, App cx, IReadOnlyList<InspectorRow> rows)
    {
        const float width = 420;
        var vp = w.ViewportSize;
        var avail = new AvailableSize(AvailableSpace.Definite(width), AvailableSpace.MaxContent);
        var el = BuildPanel(rows, width, null);
        var natural = el.LayoutAsRoot(avail, w, cx);
        var (origin, maxH) = PanelPlacement(vp, natural, Selected?.Bounds ?? Hovered?.Bounds);
        if (maxH is { } h) { el = BuildPanel(rows, width, h); el.LayoutAsRoot(avail, w, cx); }
        el.PrepaintAt(origin, w, cx);
        el.Paint(w, cx);
    }
}
