// Actions with deterministic actionability (attached, visible, enabled, editable, stable,
// receives pointer events), all checked on drawn frames and retried on the virtual clock (headless) or per frame (real window).
namespace Gpx.Testing;

public sealed partial class UiSession
{
    [Flags]
    internal enum Checks { None = 0, Visible = 1, Enabled = 2, Editable = 4, Stable = 8, Pointer = 16 }

    const Checks PointerAction = Checks.Visible | Checks.Enabled | Checks.Stable | Checks.Pointer;

    /// <summary>Waits until the single match passes checks; returns it and the action point (window px).</summary>
    internal (UiElement Element, Point Point) Actionable(Locator loc, Checks checks, string action, ClickOptions? o = null)
    {
        if (o?.Force == true)
        {
            var el = loc.Element();
            return (el, PointIn(el, o));
        }
        Bounds? prev = null;
        return Poll<(UiElement, Point)>(f =>
        {
            var m = loc.Resolve(f);
            if (m.Count > 1) throw new LocatorException(Diagnostics.Strict(loc, f, m, action));
            if (m.Count == 0) { prev = null; return (false, default, "attached: no element matches the locator"); }
            var el = f.Element(m[0]);
            if (checks.HasFlag(Checks.Visible) && !el.IsVisible)
            { prev = el.Bounds; return (false, default, $"visible: the element is outside the viewport or clipped, or has empty bounds; last observed: {el.Describe()}"); }
            if (checks.HasFlag(Checks.Enabled) && !el.IsEnabled)
            { prev = el.Bounds; return (false, default, $"enabled: the element (or an ancestor) is marked disabled; last observed: {el.Describe()}"); }
            if (checks.HasFlag(Checks.Editable) && el.Role != AccessibilityRole.TextInput)
                throw new LocatorException($"{action}: {loc.Description} resolved to {el.Describe()}, which is not editable: {action} needs a TextInput (Kit TextField). Use Press/Keyboard for other elements.");
            if (checks.HasFlag(Checks.Stable))
            {
                bool stable = prev is { } p && p == el.Bounds;
                var before = prev;
                prev = el.Bounds;
                if (!stable)
                    return (false, default, before is null
                        ? $"stable: waiting for a second frame with the same bounds; last observed: {el.Describe()}"
                        : $"stable: bounds changed between frames from {UiFrame.Fmt(before.Value)} to {UiFrame.Fmt(el.Bounds)}; last observed: {el.Describe()}");
            }
            var point = PointIn(el, o);
            if (checks.HasFlag(Checks.Pointer))
            {
                var (ok, why) = ProbePointer(loc, el, point, o?.Modifiers ?? default);
                if (!ok) return (false, default, why);
            }
            return (true, (el, point), "");
        }, null, (frames, ms, state, f) =>
        {
            var m = loc.Resolve(f);
            return new ActionabilityTimeoutException(
                $"{action} on {loc.Description} timed out after {Budget(frames, ms)}.\n" +
                $"Condition that never held: {state}\n" +
                $"Checks for {action}: {CheckList(checks)}.\n" +
                (m.Count == 0 ? Diagnostics.Strict(loc, f, m, action) : "Tree excerpt (last frame):\n" + Diagnostics.Excerpt(f, m[0], 25)));
        });
    }

    static string CheckList(Checks c)
    {
        var l = new List<string> { "attached (exactly one match)" };
        if (c.HasFlag(Checks.Visible)) l.Add("visible");
        if (c.HasFlag(Checks.Enabled)) l.Add("enabled");
        if (c.HasFlag(Checks.Editable)) l.Add("editable");
        if (c.HasFlag(Checks.Stable)) l.Add("stable (same bounds on two consecutive frames)");
        if (c.HasFlag(Checks.Pointer)) l.Add("receives pointer events (hit test at the action point reaches it, not an element in front)");
        return string.Join(", ", l);
    }

    internal static string Excerpt(Locator loc, UiFrame f)
    {
        var m = loc.Resolve(f);
        var excerpt = Diagnostics.Excerpt(f, m.Count == 1 ? m[0] : -1, 25);
        if (m.Count != 0) return excerpt;
        var message = new System.Text.StringBuilder(excerpt);
        Diagnostics.MissingTestIdHint(message, loc, f);
        return message.ToString();
    }

    static Point PointIn(UiElement el, ClickOptions? o)
    {
        if (o?.Position is { } off) return el.Bounds.Origin + off;
        return (el.VisibleBounds ?? el.Bounds).Center;
    }

    /// <summary>
    /// Moves the pointer to p, draws a frame and checks it the way the dispatcher will deliver the press:
    /// 1. the locator is resolved again on that frame: an element that detached (or moved) because the pointer reached it fails the
    ///    attempt with "attached" (or "stable"), so the action retries instead of pressing on empty space;
    /// 2. the hovered hitboxes (the window's own hit test: front to back, through non-blocking hitboxes, up to and including the first
    ///    blocker) must include the element or a descendant. When the element and its descendants have no hitbox at all, nothing
    ///    blocking may be in front of it, and an ancestor's hitbox counts as reaching it.
    /// Returns the full failure state for the retry loop.
    /// </summary>
    (bool Ok, string State) ProbePointer(Locator loc, UiElement el, Point p, Modifiers modifiers)
    {
        Driver.MouseMove(p, null, modifiers);
        var w = Window;
        bool was = w.CollectInputNodes;
        InputSnapshot snap;
        UiFrame frame;
        w.CollectInputNodes = true;
        try { frame = Frame(); snap = w.InputSnapshot(); }
        finally { w.CollectInputNodes = was; }
        string at = $"at {UiFrame.Fmt(p.X)},{UiFrame.Fmt(p.Y)}";
        var again = loc.Resolve(frame);
        if (again.Count == 0)
            return (false, $"attached: the element detached when the pointer moved onto it {at} (a hover handler removed it); last observed before: {el.Describe()}");
        if (again.Count > 1)
            return (false, $"attached: after the pointer moved onto it {at} the locator resolves to {again.Count} elements");
        var now = frame.Element(again[0]);
        if (now.Id != el.Id || now.Bounds != el.Bounds)
            return (false, $"stable: the element changed when the pointer moved onto it {at}: now {now.Describe()}; before: {el.Describe()}");
        var (ok, detail) = HitTestReaches(snap, el);
        return ok ? (true, "") : (false, $"receives pointer events: {at} {detail}; last observed: {el.Describe()}");
    }

    static (bool Ok, string Detail) HitTestReaches(InputSnapshot snap, UiElement el)
    {
        var byHitbox = new Dictionary<HitboxId, InputNodeInfo>();
        foreach (var n in snap.Nodes) if (n.Hitbox is { } h) byHitbox[h] = n;
        string target = el.Id;
        bool Rel(string id, out string how)
        {
            if (id == target) { how = "self"; return true; }
            if (id.StartsWith(target + "/", StringComparison.Ordinal)) { how = "descendant"; return true; }
            how = ""; return false;
        }
        bool targetHasHitbox = snap.Nodes.Any(n => n.Hitbox is not null && n.Id is { } g && Rel(g.ToString(), out _));
        var hovered = snap.HoveredHitboxes;
        static bool Blocks(InputNodeInfo? i) => i?.HitboxBehavior is HitboxBehavior.BlockMouse or HitboxBehavior.BlockMouseExceptScroll;
        string Name(HitboxId h)
        {
            byHitbox.TryGetValue(h, out var info);
            var where = info is null ? "" : " at " + UiFrame.Fmt(info.Bounds);
            return info?.Id is { } gid ? TextMatch.Quote(gid.ToString()) + where : "an element without an id" + where;
        }
        string Who(HitboxId h)
        {
            byHitbox.TryGetValue(h, out var info);
            return info?.Id is not null ? $"the topmost element there is {Name(h)}, in front of the target (occluded)"
                : $"{Name(h)} is in front of the target (occluded)";
        }
        if (targetHasHitbox)
        {
            // Same rule as the dispatcher: every hovered hitbox gets the press, so the target is reached when its hitbox (or a
            // descendant's) is anywhere in the hovered list. Non-blocking overlays in front do not stop it.
            foreach (var h in hovered)
                if (byHitbox.TryGetValue(h, out var info) && info.Id is { } gid && Rel(gid.ToString(), out _)) return (true, "");
            if (hovered.Count == 0) return (false, "no hitbox is under the pointer (the element's hitbox is elsewhere or clipped)");
            var last = hovered[^1];
            byHitbox.TryGetValue(last, out var lastInfo);
            if (Blocks(lastInfo)) return (false, Who(last));
            return (false, $"the element's hitbox is not under the pointer (topmost there: {Name(hovered[0])})");
        }
        // The element has no hitbox of its own (no handlers): nothing blocking may be in front of it; an ancestor's hitbox reaches it.
        foreach (var h in hovered)
        {
            byHitbox.TryGetValue(h, out var info);
            var id = info?.Id?.ToString();
            if (id is not null && target.StartsWith(id + "/", StringComparison.Ordinal)) return (true, "");
            if (id is null && info is not null && Within(info.Bounds, el.Bounds)) continue;   // anonymous part of the target
            if (!Blocks(info)) continue;                                                       // looked through, as the dispatcher does
            return (false, Who(h));
        }
        return (true, "");
    }

    static bool Within(Bounds inner, Bounds outer) =>
        inner.Left >= outer.Left - 0.5f && inner.Top >= outer.Top - 0.5f && inner.Right <= outer.Right + 0.5f && inner.Bottom <= outer.Bottom + 0.5f;

    // ------------------------------------------------------------------------------------------------ actions

    internal void ClickCore(Locator loc, ClickOptions o, string action)
    {
        var (el, p) = Actionable(loc, PointerAction, action, o);
        if (o.Force) Driver.MouseMove(p, null, o.Modifiers);
        Input(el.Node, () =>
        {
            for (int i = 1; i <= Math.Max(1, o.ClickCount); i++)
            {
                Driver.MouseDown(p, o.Button, o.Modifiers, i);
                Driver.MouseUp(p, o.Button, o.Modifiers, i);
            }
        });
        Settle();
    }

    internal void HoverCore(Locator loc, ClickOptions o)
    {
        var (_, p) = Actionable(loc, Checks.Visible | Checks.Stable | Checks.Pointer, "Hover", o);
        if (o.Force) Driver.MouseMove(p, null, o.Modifiers);
        Settle();
    }

    internal void FocusCore(Locator loc, string action)
    {
        var (el, _) = Actionable(loc, Checks.Visible | Checks.Enabled, action);
        EnsureFocused(loc, el, action, textField: false);
    }

    /// <summary>
    /// Gives el keyboard focus through the focus path, without clicking it (a click would run click handlers: Press("x") on a
    /// button must not press the button, and a click on a text field would move its caret). Order:
    /// 1. already focused (keyboard focus or accessibility focus): nothing;
    /// 2. the element's focus handle through its accessibility Focus action (what Focus() does). The window's input recording stores
    ///    it as a focus event (format version 2), so a replay restores focus without a click. On a text field the caret stays where
    ///    the field had it (the end of text set with SetText; else the last edit or selection): Fill replaces the whole text, Type
    ///    and Press act at that caret;
    /// 3. textField (Fill, Type and Press on a TextInput) without a Focus action: one click when the hit test reaches it (the only
    ///    way to focus such a field; the click places the caret at the field's center);
    /// 4. otherwise it fails with a fix-it: the element has no focus handle and Gpx.Testing does not click to focus it.
    /// </summary>
    void EnsureFocused(Locator loc, UiElement el, string action, bool textField)
    {
        if (Window.FocusedElementId == el.Id) return;
        if (textField && el.Role == AccessibilityRole.TextInput && !el.Node.Actions.HasFlag(AccessibilityActions.Focus))
        {
            var p = PointIn(el, null);
            if (ProbePointer(loc, el, p, default).Ok)
            {
                Input(el.Node, () => { Driver.MouseDown(p, MouseButton.Left, default, 1); Driver.MouseUp(p, MouseButton.Left, default, 1); });
                Settle();
                var f = Frame();
                var m = loc.Resolve(f);
                if (m.Count == 1 && (f.FocusedElementId == f.Nodes[m[0]].Id || f.IsFocused(f.Nodes[m[0]]))) return;
            }
        }
        if (!el.Node.Actions.HasFlag(AccessibilityActions.Focus))
        {
            if (el.IsFocused) return;
            throw new LocatorException($"{action}: {el.Describe()} cannot take keyboard focus: it has no tracked focus handle (no Focus " +
                "accessibility action). Give the element .TrackFocus(handle), or click it / focus its container first and send the keys " +
                "with ui.Keyboard.Press (Gpx.Testing does not click to focus: a click runs click handlers).");
        }
        bool done = Window.Handle.Update(App, (w, a) => w.PerformAccessibilityAction(el.Id, AccessibilityAction.Focus, a));
        if (!done) throw new LocatorException($"{action}: the Focus action of {el.Describe()} is gone (the element re-rendered without it)");
        // Recorded by the window as a focus event (replayable) when the focused element has an id; otherwise note it.
        if (Window.FocusedElementId != el.Id) NoteNotRecorded($"{action}: focused {el.Id} through its accessibility Focus action (no focus event recorded)");
        Poll<bool>(f =>
        {
            var m = loc.Resolve(f);
            bool ok = m.Count == 1 && (f.FocusedElementId == f.Nodes[m[0]].Id || f.IsFocused(f.Nodes[m[0]]));
            return (ok, ok, ok ? "" : $"focused: keyboard focus is on {f.FocusedElementId ?? "nothing"}");
        }, null, (frames, ms, state, f) => new ActionabilityTimeoutException(
            $"{action} on {loc.Description}: the element did not take focus after {Budget(frames, ms)}; {state}.\nTree excerpt:\n{Excerpt(loc, f)}"));
    }

    internal void BlurCore(Locator loc)
    {
        var el = loc.Element();
        if (Window.FocusedElementId != el.Id && !el.IsFocused) return;
        Window.Handle.Update(App, (w, a) => { w.Blur(); return true; });   // recorded by the window as a blur event
        Settle();
    }

    internal void FillCore(Locator loc, string text)
    {
        var (el, _) = Actionable(loc, Checks.Visible | Checks.Enabled | Checks.Editable | Checks.Stable, "Fill");
        EnsureFocused(loc, el, "Fill", textField: true);
        Input(el.Node, () =>
        {
            int len = Driver.FocusedTextLength() ?? throw new LocatorException($"Fill: {el.Describe()} took focus but no input handler accepts text");
            Driver.CommitText(new Utf16Range(0, len), text);
        });
        Settle();
    }

    internal void TypeCore(Locator loc, string text)
    {
        var (el, _) = Actionable(loc, Checks.Visible | Checks.Enabled | Checks.Editable | Checks.Stable, "Type");
        EnsureFocused(loc, el, "Type", textField: true);
        Input(el.Node, () => Driver.TypeText(text));
        Settle();
    }

    internal void PressCore(Locator loc, string keystrokes)
    {
        var (el, _) = Actionable(loc, Checks.Visible | Checks.Enabled, "Press");
        EnsureFocused(loc, el, "Press", textField: true);
        Input(el.Node, () => Driver.Keystrokes(keystrokes));
        Settle();
    }

    internal void WheelCore(Locator loc, float dx, float dy)
    {
        var (el, p) = Actionable(loc, Checks.Visible | Checks.Stable | Checks.Pointer, "Wheel");
        Driver.Scroll(p, new Point(-dx, -dy), default);
        Settle();
    }

    internal void PerformCore(Locator loc, AccessibilityAction action)
    {
        var checks = action == AccessibilityAction.Click ? Checks.Visible | Checks.Enabled : Checks.None;
        var (el, _) = Actionable(loc, checks, "Perform(" + action + ")");
        var flag = (AccessibilityActions)(1 << (int)action);
        if (!el.Node.Actions.HasFlag(flag))
            throw new LocatorException($"Perform({action}): {el.Describe()} does not offer {action} (offers: {el.Node.Actions}).");
        bool done = Window.Handle.Update(App, (w, a) => w.PerformAccessibilityAction(el.Id, action, a));
        if (!done) throw new LocatorException($"Perform({action}): the action of {el.Describe()} is gone (the element re-rendered without it)");
        NoteNotRecorded($"Perform({action}) on {el.Id} (accessibility action)");
        Settle();
    }

    internal void WaitForState(Locator loc, LocatorState state) => Poll<bool>(f =>
    {
        var m = loc.Resolve(f);
        if (m.Count > 1 && state is LocatorState.Attached or LocatorState.Visible)
            throw new LocatorException(Diagnostics.Strict(loc, f, m, "WaitFor(" + state + ")"));
        bool ok = state switch
        {
            LocatorState.Attached => m.Count == 1,
            LocatorState.Detached => m.Count == 0,
            LocatorState.Visible => m.Count == 1 && f.Element(m[0]).IsVisible,
            _ => m.Count == 0 || (m.Count == 1 && !f.Element(m[0]).IsVisible),
        };
        return (ok, ok, $"{m.Count} match(es){(m.Count == 1 ? ": " + f.Element(m[0]).Describe() : "")}");
    }, null, (frames, ms, st, f) => new ActionabilityTimeoutException(
        $"WaitFor({state}) on {loc.Description} timed out after {Budget(frames, ms)}; last observed: {st}.\nTree excerpt:\n{Excerpt(loc, f)}"));
}
