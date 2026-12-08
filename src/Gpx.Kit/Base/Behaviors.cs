// Unstyled behavior primitives: pressable, toggle, collapsible, list navigation with typeahead.
namespace Gpx.ComponentKit.Base;

/// <summary>Behavior extensions for any <see cref="Div"/>: they add ids, focus and listeners, never visual style.</summary>
public static class BehaviorExtensions
{
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public static Div Pressable<TTask>(this Div div, Window window, App cx, ElementId id, Func<ClickEvent, Window, App, TTask> onPress, out FocusHandle focus, bool disabled = false, int tabIndex = 0)
        where TTask : Task => throw new NotSupportedException();

    /// <summary>
    /// Makes div a pressable control: id, a retained focus handle (Tab stop unless disabled), click and Enter/Space activation.
    /// Returns the focus handle in focus (e.g. to restore focus or style by state).
    /// </summary>
    public static Div Pressable(this Div div, Window window, App cx, ElementId id, Action<ClickEvent, Window, App>? onPress,
        out FocusHandle focus, bool disabled = false, int tabIndex = 0)
    {
        focus = KitState.FocusHandle(window, cx, id, "pressable");
        focus.TabIndex(tabIndex).TabStop(!disabled);
        div.Id(id).TrackFocus(focus);
        if (!disabled && onPress is not null)
        {
            var handle = focus;
            // An accessibility press focuses the control first, like a mouse click does, so overlays it opens restore focus to it.
            div.OnClick((e, w, app) =>
            {
                if (e.IsAccessibility && !handle.IsFocused(w)) w.Focus(handle);
                onPress(e, w, app);
            });
        }
        return div;
    }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public static Div Pressable<TTask>(this Div div, Window window, App cx, ElementId id, Func<ClickEvent, Window, App, TTask> onPress, bool disabled = false, int tabIndex = 0)
        where TTask : Task => throw new NotSupportedException();

    /// <inheritdoc cref="Pressable(Div, Window, App, ElementId, Action{ClickEvent, Window, App}?, out FocusHandle, bool, int)"/>
    public static Div Pressable(this Div div, Window window, App cx, ElementId id, Action<ClickEvent, Window, App>? onPress, bool disabled = false, int tabIndex = 0)
        => div.Pressable(window, cx, id, onPress, out _, disabled, tabIndex);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public static Div Toggle<TTask>(this Div div, Window window, App cx, ElementId id, bool value, Func<bool, Window, App, TTask> onChange, bool disabled = false)
        where TTask : Task => throw new NotSupportedException();

    /// <summary>
    /// Makes div a toggle (checkbox, switch, toggle button): pressing it calls onChange with !value. The value is app-owned:
    /// store it in your view and pass it back in the next render.
    /// </summary>
    public static Div Toggle(this Div div, Window window, App cx, ElementId id, bool value, Action<bool, Window, App>? onChange, bool disabled = false)
        => div.Pressable(window, cx, id, onChange is null ? null : (_, w, app) => onChange(!value, w, app), disabled);
}

/// <summary>
/// Disclosure state for collapsible sections. Controlled: pass open and handle onOpenChange. Uncontrolled: use
/// <see cref="Uncontrolled"/>, which keeps the open flag in Kit's retained state.
/// </summary>
public static class Collapsible
{
    sealed class OpenState { public bool Open; }

    /// <summary>The retained open flag for id (uncontrolled use), initialized to defaultOpen.</summary>
    public static bool Uncontrolled(Window window, ElementId id, bool defaultOpen, out Action<bool, Window, App> setOpen)
    {
        var st = KitState.Get(window, id, () => new OpenState { Open = defaultOpen });
        setOpen = (v, w, _) => { st.Open = v; w.Refresh(); };
        return st.Open;
    }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public static Div Build(Window window, App cx, ElementId id, bool open, Func<bool, Window, App, ValueTask> onOpenChange, Div trigger, Func<IIntoElement> content) => throw new NotSupportedException();

    /// <summary>
    /// Builds a disclosure: trigger toggles open (click, Enter, Space), content is rendered only while open.
    /// </summary>
    public static Div Build(Window window, App cx, ElementId id, bool open, Action<bool, Window, App> onOpenChange, Div trigger, Func<IIntoElement> content)
    {
        trigger.Toggle(window, cx, (id.ToString() + ":trigger"), open, onOpenChange);
        var root = Ui.Div().Flex().FlexCol().Child(trigger);
        if (open) root.Child(content());
        return root;
    }
}

/// <summary>
/// Keyboard model for menus and listboxes (pure, no UI): highlighted index, next/previous skipping disabled items, Home/End,
/// and typeahead (typing letters jumps to the next item whose label starts with the typed text; the buffer resets after
/// <see cref="TypeaheadTimeout"/>). Use one per open list; the caller supplies the clock so tests are deterministic.
/// </summary>
public sealed class ListNavigator
{
    string _buffer = "";
    TimeSpan? _lastKey;

    /// <summary>Number of items.</summary>
    public int Count { get; set; }
    /// <summary>Whether item i is disabled (skipped).</summary>
    public Func<int, bool> IsDisabled { get; set; } = _ => false;
    /// <summary>Label of item i (for typeahead).</summary>
    public Func<int, string> Label { get; set; } = _ => "";
    /// <summary>Whether Next/Prev wrap around.</summary>
    public bool Loop { get; set; } = true;
    /// <summary>Highlighted index, or -1.</summary>
    public int Highlighted { get; set; } = -1;
    /// <summary>Typeahead buffer reset delay (default 1 s).</summary>
    public TimeSpan TypeaheadTimeout { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Highlights the next enabled item (the first when nothing is highlighted). Returns the new index.</summary>
    public int Next() => Highlighted = Step(Highlighted, +1);
    /// <summary>Highlights the previous enabled item (the last when nothing is highlighted). Returns the new index.</summary>
    public int Prev() => Highlighted = Step(Highlighted < 0 ? Count : Highlighted, -1);
    /// <summary>Highlights the first enabled item.</summary>
    public int First() => Highlighted = Scan(0, +1);
    /// <summary>Highlights the last enabled item.</summary>
    public int Last() => Highlighted = Scan(Count - 1, -1);

    int Step(int from, int dir)
    {
        if (Count == 0) return -1;
        for (int k = 1; k <= Count; k++)
        {
            int i = from + dir * k;
            if (Loop) i = ((i % Count) + Count) % Count;
            else if (i < 0 || i >= Count) return Highlighted;
            if (!IsDisabled(i)) return i;
        }
        return Highlighted;
    }

    int Scan(int from, int dir)
    {
        for (int i = from; i >= 0 && i < Count; i += dir) if (!IsDisabled(i)) return i;
        return -1;
    }

    /// <summary>
    /// Handles a typed character at time now: appends it to the buffer (or starts a new one after the timeout) and highlights
    /// the next enabled item whose label starts with the buffer (case-insensitive), starting after the current item when the
    /// buffer is a single repeated character. Returns true when an item matched.
    /// </summary>
    public bool Typeahead(string text, TimeSpan now)
    {
        if (string.IsNullOrEmpty(text) || Count == 0) return false;
        if (_lastKey is not { } last || now - last > TypeaheadTimeout) _buffer = "";
        _lastKey = now;
        _buffer += text;
        bool repeated = _buffer.Length > 1 && _buffer.All(c => char.ToLowerInvariant(c) == char.ToLowerInvariant(_buffer[0]));
        string search = repeated ? _buffer[..1] : _buffer;
        int start = search.Length == 1 ? Highlighted + 1 : Math.Max(Highlighted, 0);
        for (int k = 0; k < Count; k++)
        {
            int i = (start + k) % Count;
            if (IsDisabled(i)) continue;
            if (Label(i).StartsWith(search, StringComparison.OrdinalIgnoreCase)) { Highlighted = i; return true; }
        }
        return false;
    }

    /// <summary>Clears the typeahead buffer.</summary>
    public void ResetTypeahead() => _buffer = "";

    /// <summary>
    /// Applies a navigation key (up, down, home, end, or a printable character for typeahead). Returns true when the key was
    /// consumed.
    /// </summary>
    public bool HandleKey(Keystroke k, TimeSpan now)
    {
        if (k.Modifiers.Control || k.Modifiers.Platform || k.Modifiers.Alt) return false;
        switch (k.Key)
        {
            case "down": Next(); return true;
            case "up": Prev(); return true;
            case "home": case "pageup": First(); return true;
            case "end": case "pagedown": Last(); return true;
        }
        if (k.KeyChar is { Length: > 0 } ch && !char.IsControl(ch[0]) && k.Key != "space") return Typeahead(ch, now);
        return false;
    }
}

/// <summary>Clock used by Kit for typeahead and tooltips: monotonic, from the app's dispatcher where available.</summary>
public static class KitClock
{
    static readonly System.Diagnostics.Stopwatch s_watch = System.Diagnostics.Stopwatch.StartNew();
    /// <summary>Override for deterministic tests (e.g. the headless dispatcher's virtual clock).</summary>
    public static Func<TimeSpan>? Source { get; set; }
    /// <summary>Monotonic time now.</summary>
    public static TimeSpan Now => Source?.Invoke() ?? s_watch.Elapsed;
}
