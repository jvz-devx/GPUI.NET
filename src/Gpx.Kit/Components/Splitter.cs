// Splitter: two panes with a handle between them that the user drags or moves with the arrow keys (the WAI-ARIA window
// splitter pattern). Nest splitters for more panes. The first pane's size is a fraction of the container; layout clamps it
// to both panes' minimum sizes, so the panes and the handle always fill the container exactly while the minimums fit.
using System.Globalization;
using Gpx.ComponentKit.Base;
using Gpx.Styling;

namespace Gpx.ComponentKit;

/// <summary>
/// Two resizable panes: <c>Kit.Splitter("main", sidebar, editor).DefaultSplit(0.25).MinSizes(160, 240)</c>. Drag the handle,
/// or focus it with Tab and use the arrow keys along the split (Left and Right side by side, Up and Down when stacked), Home
/// and End. The split is the first pane's share of the container. Kit keeps it unless you control it with <see cref="Split"/>
/// and <see cref="OnSplitChange(Action{double, Window, App})"/>.
/// </summary>
public sealed class Splitter : IRenderOnce
{
    /// <summary>Thickness of the handle between the panes, in pixels.</summary>
    public const float HandleSize = 6;

    sealed class SplitterState
    {
        public double Split;
        public bool Dragging;
        public float Grab;
        public readonly KitAnchor Root = new(), Handle = new();
    }

    readonly ElementId _id;
    readonly IIntoElement _first, _second;
    double _defaultSplit = 0.5;
    double? _split;
    float _minFirst, _minSecond, _keyStep = 10;
    bool _vertical, _rtl, _disabled;
    Length? _height;
    string? _ariaLabel;
    Action<double, Window, App>? _onSplitChange;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">The handle's element id; keys the retained split and focus state, so it must be unique among the Kit
    /// controls of the rendering view (a duplicate makes the render throw <see cref="InvalidOperationException"/>).</param>
    /// <param name="first">The left pane (the top pane when <see cref="Vertical"/>, the right pane when <see cref="RightToLeft"/>).</param>
    /// <param name="second">The other pane; it takes the space the first pane and the handle leave.</param>
    public Splitter(ElementId id, IIntoElement first, IIntoElement second) { _id = id; _first = first; _second = second; }

    /// <summary>The first pane's starting share of the container when Kit keeps the split (default 0.5). Ignored once
    /// <see cref="Split"/> is set.</summary>
    /// <param name="split">A fraction from 0 to 1; values outside are clamped and NaN means 0.5.</param>
    /// <returns>This splitter, for chaining.</returns>
    public Splitter DefaultSplit(double split) { _defaultSplit = split; return this; }
    /// <summary>Controlled split (pair with <see cref="OnSplitChange(Action{double, Window, App})"/>).</summary>
    /// <remarks>Once set, Kit no longer keeps the split: drags, keys and accessibility actions only call the handler.</remarks>
    /// <param name="split">The first pane's share of the container, 0 to 1; values outside are clamped and NaN means 0.5.
    /// The panes' minimum sizes still apply.</param>
    /// <returns>This splitter, for chaining.</returns>
    public Splitter Split(double split) { _split = split; return this; }
    /// <summary>Minimum sizes of the panes along the split, in pixels (default 0). When the container is too small for both,
    /// the first pane keeps its minimum and the second pane is cut off at the container's end.</summary>
    /// <param name="first">The first pane's minimum.</param>
    /// <param name="second">The second pane's minimum.</param>
    /// <returns>This splitter, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A size is negative, NaN or infinite.</exception>
    public Splitter MinSizes(float first, float second)
    {
        if (!(first >= 0) || float.IsInfinity(first)) throw new ArgumentOutOfRangeException(nameof(first), first, "A minimum size is a finite number of pixels, 0 or more.");
        if (!(second >= 0) || float.IsInfinity(second)) throw new ArgumentOutOfRangeException(nameof(second), second, "A minimum size is a finite number of pixels, 0 or more.");
        _minFirst = first; _minSecond = second; return this;
    }
    /// <summary>How far one arrow key or accessibility Increment/Decrement moves the handle, in pixels (default 10).</summary>
    /// <param name="px">The step; must be more than 0.</param>
    /// <returns>This splitter, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="px"/> is not a positive finite number.</exception>
    public Splitter KeyStep(float px)
    {
        if (!(px > 0) || float.IsInfinity(px)) throw new ArgumentOutOfRangeException(nameof(px), px, "The key step is a positive number of pixels.");
        _keyStep = px; return this;
    }
    /// <summary>Stacks the panes top to bottom with a horizontal handle; Up and Down move it.</summary>
    /// <param name="vertical">True to stack the panes.</param>
    /// <returns>This splitter, for chaining.</returns>
    public Splitter Vertical(bool vertical = true) { _vertical = vertical; return this; }
    /// <summary>Right-to-left: the first pane is on the right, and Left grows it. Ignored when <see cref="Vertical"/>.</summary>
    /// <param name="rtl">True for right-to-left.</param>
    /// <returns>This splitter, for chaining.</returns>
    public Splitter RightToLeft(bool rtl = true) { _rtl = rtl; return this; }
    /// <summary>Height of the splitter (default the full height of its parent). Stacked panes need a definite height.</summary>
    /// <param name="height">The height.</param>
    /// <returns>This splitter, for chaining.</returns>
    public Splitter Height(Length height) { _height = height; return this; }
    /// <summary>Disabled: the handle ignores input, is skipped by Tab and shows no resize cursor.</summary>
    /// <param name="disabled">True to disable; false re-enables.</param>
    /// <returns>This splitter, for chaining.</returns>
    public Splitter Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>The handle's accessible name (default "Resize").</summary>
    /// <param name="label">Name the handle by what it resizes, such as "Resize sidebar".</param>
    /// <returns>This splitter, for chaining.</returns>
    public Splitter AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Splitter OnSplitChange(Func<double, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called when the user moves the handle.</summary>
    /// <param name="handler">Runs on the UI thread with the new split (the first pane's share of the container, already
    /// clamped to the minimum sizes), the window and the app, on every drag step, key and accessibility Increment or
    /// Decrement that moves the handle. Uncontrolled, Kit has already applied it. Not called while disabled. A later call
    /// replaces it.</param>
    /// <returns>This splitter, for chaining.</returns>
    public Splitter OnSplitChange(Action<double, Window, App> handler) { _onSplitChange = handler; return this; }

    internal static double Clamp01(double v) => double.IsNaN(v) ? 0.5 : Math.Clamp(v, 0, 1);

    /// <summary>The range the first pane's size may take in a container of the given length: at least its minimum, and at
    /// most what leaves the handle and the second pane's minimum. When both minimums don't fit, the first pane wins.</summary>
    internal static (double Lo, double Hi) Range(double total, double minFirst, double minSecond)
    {
        double lo = minFirst, hi = total - HandleSize - minSecond;
        return (lo, Math.Max(lo, hi));
    }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        bool vertical = _vertical, rtl = _rtl && !_vertical, disabled = _disabled, controlled = _split is not null;
        float minFirst = _minFirst, minSecond = _minSecond, keyStep = _keyStep;
        var defaultSplit = Clamp01(_defaultSplit);
        var st = KitState.Get(window, _id, () => new SplitterState { Split = defaultSplit });
        // st.Split is the split last shown or reported, so input that arrives before the next frame steps from it.
        if (controlled) st.Split = Clamp01(_split!.Value);
        double split = st.Split;
        var focus = KitState.FocusHandle(window, cx, _id, "splitter");
        focus.TabStop(!disabled);
        var onSplitChange = _onSplitChange;

        // The container's length from the last frame. Inputs start from the first pane's drawn size (the split clamped to
        // the minimums, as layout draws it), not the stored split, so a split that the minimums clamp (after the window
        // shrank) moves at the first key or drag step.
        double? Total() => st.Root.Bounds is { } b ? (vertical ? b.Height : b.Width) : null;
        double Drawn(double total) { var (lo, hi) = Range(total, minFirst, minSecond); return Math.Clamp(st.Split * total, lo, hi); }

        void SetSize(double px, Window w, App app)
        {
            if (Total() is not { } total || total <= 0) return;
            var (lo, hi) = Range(total, minFirst, minSecond);
            px = Math.Clamp(px, lo, hi);
            if (Math.Abs(px - Drawn(total)) < 0.01) return;
            double next = Math.Clamp(px / total, 0, 1);
            st.Split = next;
            if (!controlled) w.Refresh();
            onSplitChange?.Invoke(next, w, app);
        }
        void Move(double delta, Window w, App app) { if (Total() is { } total) SetSize(Drawn(total) + delta, w, app); }

        var root = Ui.Div().Flex().OverflowHidden().W(Length.Full).H(_height ?? Length.Full);
        if (vertical) root.FlexCol(); else if (rtl) root.FlexRowReverse(); else root.FlexRow();

        var first = Ui.Div().Flex().FlexCol().OverflowHidden().Child(_first);
        var second = Ui.Div().Flex().FlexCol().OverflowHidden().FlexGrow(1).FlexShrink(0).FlexBasis(0).Child(_second);
        // The first pane's basis is its share of the container; it is the only pane that shrinks, and the explicit minimums
        // replace the content-based automatic minimum, so wide content cannot push the panes past the container.
        if (vertical) { first.H(Length.Fraction((float)split)).MinH(minFirst); second.MinH(minSecond); }
        else { first.W(Length.Fraction((float)split)).MinW(minFirst); second.MinW(minSecond); }

        var line = Ui.Div().Bg(c.Border);
        var handle = Ui.Div().Id(_id).TrackFocus(focus).FlexShrink0().Flex().ItemsCenter().JustifyCenter().Child(line);
        if (vertical) { handle.H(HandleSize).W(Length.Full); line.H(1).W(Length.Full); }
        else { handle.W(HandleSize).H(Length.Full); line.W(1).H(Length.Full); }

        double? total0 = Total();
        double pct = 100 * split, loPct = 0, hiPct = 100;
        if (total0 is { } tot && tot > 0)
        {
            var (lo, hi) = Range(tot, minFirst, minSecond);
            pct = 100 * Drawn(tot) / tot; loPct = 100 * lo / tot; hiPct = 100 * hi / tot;
        }
        pct = Math.Round(pct, 1);
        // WAI-ARIA window splitter: a focusable separator with a value. Its orientation is the handle's: between side-by-side
        // panes it is a vertical line, between stacked (Vertical) panes a horizontal one.
        handle.Role(AccessibilityRole.Separator).AriaLabel(_ariaLabel ?? "Resize")
            .AriaOrientation(vertical ? AccessibilityOrientation.Horizontal : AccessibilityOrientation.Vertical)
            .AriaNumericValue(pct, Math.Round(loPct, 1), Math.Round(hiPct, 1), null)
            .AriaValue(pct.ToString("0.#", CultureInfo.CurrentCulture) + "%").AriaDisabled(disabled);

        if (disabled)
        {
            root.Child(first).Child(handle.AnchoredBy(st.Handle)).Child(second);
            return root.AnchoredBy(st.Root);
        }

        bool active = st.Dragging || focus.IsFocused(window) && window.LastInputWasKeyboard;
        if (active) { line.Bg(c.Primary); if (vertical) line.H(2); else line.W(2); }
        if (focus.IsFocused(window) && window.LastInputWasKeyboard) handle.Apply(KitStyle.FocusRing(t));
        if (vertical) handle.CursorRowResize(); else handle.CursorColResize();
        handle
            .OnMouseDown(MouseButton.Left, (e, w, app) =>
            {
                w.Focus(focus);
                if (st.Handle.Bounds is not { } hb) return;
                // Keep the offset inside the handle, so the handle does not jump to the pointer.
                st.Grab = vertical ? e.Position.Y - hb.Top : e.Position.X - hb.Left;
                st.Dragging = true;
                w.Refresh();
            })
            .OnAnyMouseMove((e, w, app) =>
            {
                if (!st.Dragging) return;
                if (e.PressedButton != MouseButton.Left) { st.Dragging = false; w.Refresh(); return; }
                if (st.Root.Bounds is not { } r) return;
                double start = (vertical ? e.Position.Y : e.Position.X) - st.Grab;
                double size = vertical ? start - r.Top : rtl ? r.Right - (start + HandleSize) : start - r.Left;
                SetSize(size, w, app);
            })
            .OnAnyMouseUp((_, w, _) => { if (st.Dragging) { st.Dragging = false; w.Refresh(); } })
            .OnKeyDown((e, w, app) =>
            {
                var k = e.Keystroke;
                if (k.Modifiers.Any || Total() is not { } total) return;
                var (lo, hi) = Range(total, minFirst, minSecond);
                double cur = Drawn(total);
                double? next = (k.Key, vertical) switch
                {
                    ("up", true) => cur - keyStep,
                    ("down", true) => cur + keyStep,
                    ("left", false) => rtl ? cur + keyStep : cur - keyStep,
                    ("right", false) => rtl ? cur - keyStep : cur + keyStep,
                    ("home", _) => lo,
                    ("end", _) => hi,
                    _ => null,
                };
                if (next is not { } px) return;
                app.StopPropagation();
                SetSize(px, w, app);
            })
            .OnAccessibilityAction(AccessibilityAction.Increment, (w, app) => Move(keyStep, w, app))
            .OnAccessibilityAction(AccessibilityAction.Decrement, (w, app) => Move(-keyStep, w, app));

        root.Child(first).Child(handle.AnchoredBy(st.Handle)).Child(second);
        return root.AnchoredBy(st.Root);
    }
}
