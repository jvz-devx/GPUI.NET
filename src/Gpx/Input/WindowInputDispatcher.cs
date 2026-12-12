namespace Gpx;

/// <summary>Routes platform events and actions through the last painted frame. The window guards each walk
/// against redraw and records external input once, including file drops translated into mouse events here.</summary>
internal sealed class WindowInputDispatcher
{
    internal readonly WindowPointer Pointer = new();
    internal Modifiers Modifiers { get; private set; }
    internal bool LastInputWasKeyboard { get; private set; }
    internal bool DefaultPrevented { get; set; }
    internal bool HasPendingKeystrokes => _pending is not null;
    internal IReadOnlyList<Keystroke> PendingKeystrokeList => _pending?.Keystrokes ?? (IReadOnlyList<Keystroke>)[];

    PendingKeystrokes? _pending;
    int _pendingGeneration;
    /// <summary>How long a partial multi-keystroke binding waits for the next key (GPUI: 1 s).</summary>
    static readonly TimeSpan PendingInputTimeout = TimeSpan.FromSeconds(1);

    sealed class PendingKeystrokes
    {
        public List<Keystroke> Keystrokes = [];
        public FocusId? Focus;
    }

    internal void ClearPendingKeystrokes()
    {
        _pending = null;
        _pendingGeneration++;
    }

    internal DispatchEventResult Dispatch(Window window, InputFrame frame, PlatformInput e, App cx)
    {
        bool wasKeyboard = LastInputWasKeyboard;
        switch (e)
        {
            case KeyDownEvent: LastInputWasKeyboard = true; break;
            case MouseMoveEvent or MouseDownEvent: LastInputWasKeyboard = false; break;
        }
        if (wasKeyboard != LastInputWasKeyboard) window.Refresh();

        cx.PropagateEvent = true;
        DefaultPrevented = false;

        switch (e)
        {
            case MouseMoveEvent mm: Pointer.Position = mm.Position; Modifiers = mm.Modifiers; Pointer.Dispatch(window, frame, e, cx); break;
            case MouseDownEvent md: Pointer.Position = md.Position; Modifiers = md.Modifiers; Pointer.Dispatch(window, frame, e, cx); break;
            case MouseUpEvent mu: Pointer.Position = mu.Position; Modifiers = mu.Modifiers; Pointer.Dispatch(window, frame, e, cx); break;
            case MouseExitEvent mx: Modifiers = mx.Modifiers; Pointer.Dispatch(window, frame, e, cx); break;
            case ScrollWheelEvent sw: Pointer.Position = sw.Position; Modifiers = sw.Modifiers; Pointer.Dispatch(window, frame, e, cx); break;
            case MousePressureEvent mp: Modifiers = mp.Modifiers; Pointer.Dispatch(window, frame, e, cx); break;
            case PinchEvent pe: Pointer.Position = pe.Position; Modifiers = pe.Modifiers; Pointer.Dispatch(window, frame, e, cx); break;
            case FileDropEvent fd: return DispatchFileDrop(window, frame, fd, cx);
            case ModifiersChangedEvent mc: Modifiers = mc.Modifiers; DispatchKey(window, frame, e, cx); break;
            case KeyDownEvent kd: Modifiers = kd.Keystroke.Modifiers; DispatchKey(window, frame, e, cx); break;
            case KeyUpEvent: DispatchKey(window, frame, e, cx); break;
        }
        return new DispatchEventResult(!window.IsClosed && cx.PropagateEvent, window.IsClosed || DefaultPrevented);
    }

    DispatchEventResult DispatchFileDrop(Window window, InputFrame frame, FileDropEvent fd, App cx)
    {
        switch (fd.Phase)
        {
            case FileDropPhase.Entered:
                if (window.ActiveDrag is null)
                {
                    var paths = fd.Paths ?? new ExternalPaths([]);
                    window.StartDrag(new ActiveDrag(paths, EmptyDragPreview.Create(cx), Point.Zero, null), ownsPreview: true);
                }
                return Dispatch(window, frame, new MouseMoveEvent(fd.Position, MouseButton.Left, Modifiers.None), cx);
            case FileDropPhase.Pending:
                return Dispatch(window, frame, new MouseMoveEvent(fd.Position, MouseButton.Left, Modifiers.None), cx);
            case FileDropPhase.Submit:
                cx.Activate(true);
                return Dispatch(window, frame, new MouseUpEvent(MouseButton.Left, fd.Position, Modifiers.None, 1), cx);
            default:
                if (window.ActiveDrag?.Value is ExternalPaths) window.EndActiveDrag();
                return DispatchEventResult.Unhandled;
        }
    }

    /// <summary>Returns true when some listener handled (stopped) the action.</summary>
    internal static bool DispatchAction(Window window, InputFrame frame, int node, IAction action, App cx)
    {
        var tree = frame.Dispatch;
        var path = tree.DispatchPath(node);
        var type = action.GetType();
        cx.PropagateEvent = true;

        // Global capture.
        foreach (var l in cx.GlobalActionListeners(type))
        {
            l(action, DispatchPhase.Capture, cx);
            if (window.IsClosed || !cx.PropagateEvent) return true;
        }
        // Window capture: root → target.
        foreach (var id in path)
            if (tree.Node(id).ActionListeners is { } ls)
                foreach (var (t, l) in ls.ToArray())
                    if (t == type) { l(action, DispatchPhase.Capture, window, cx); if (window.IsClosed || !cx.PropagateEvent) return true; }
        // Window bubble: target → root. Handling stops propagation by default.
        for (int i = path.Count - 1; i >= 0; i--)
            if (tree.Node(path[i]).ActionListeners is { } ls)
                foreach (var (t, l) in ls.ToArray())
                    if (t == type)
                    {
                        cx.PropagateEvent = false;
                        l(action, DispatchPhase.Bubble, window, cx);
                        if (window.IsClosed || !cx.PropagateEvent) return true;
                    }
        // Global bubble (most recently registered first).
        var globals = cx.GlobalActionListeners(type);
        for (int i = globals.Length - 1; i >= 0; i--)
        {
            cx.PropagateEvent = false;
            globals[i](action, DispatchPhase.Bubble, cx);
            if (window.IsClosed || !cx.PropagateEvent) return true;
        }
        // Built-in window actions.
        switch (action)
        {
            case WindowActions.FocusNext: window.FocusNext(); cx.PropagateEvent = false; return true;
            case WindowActions.FocusPrev: window.FocusPrev(); cx.PropagateEvent = false; return true;
        }
        cx.PropagateEvent = true;
        return false;
    }

    void DispatchKey(Window window, InputFrame frame, PlatformInput e, App cx)
    {
        int node = frame.Target(window.FocusedHandle);
        var tree = frame.Dispatch;
        var path = tree.DispatchPath(node);

        Keystroke? keystroke = e is KeyDownEvent kd ? kd.Keystroke : null;
        if (keystroke is null)
        {
            FinishKeyDispatch(window, frame, e, path, cx);
            return;
        }

        var pending = _pending;
        _pending = null;
        if (pending is not null && pending.Focus != window.FocusedHandle?.Id) pending = null;
        var input = pending?.Keystrokes;
        var result = MatchKeys(input, keystroke, tree.ContextStack(path), cx.Keymap);

        if (result.Replay is { Count: > 0 } replay)
        {
            ReplayKeys(window, frame, replay, cx);
            if (window.IsClosed) return;
            cx.PropagateEvent = true;
        }

        if (result.Pending is { Count: > 0 } pendingInput)
        {
            _pending = new PendingKeystrokes { Keystrokes = pendingInput, Focus = window.FocusedHandle?.Id };
            int gen = ++_pendingGeneration;
            cx.Backend.Dispatcher.DispatchAfter(PendingInputTimeout, () => window.FlushPendingInput(gen));
            cx.PropagateEvent = false;
            return;
        }
        _pendingGeneration++;

        if (result.Bindings is { } bindings)
            foreach (var b in bindings)
            {
                if (DispatchAction(window, frame, node, b.Action, cx)) return;
                window.ReportUnhandledAction(b.Action);
                if (!cx.PropagateEvent) return;
            }
        if (result.Bindings is not { Count: > 0 } && result.Replay is not { Count: > 0 } && input is not { Count: > 0 })
            window.ReportUnmatchedKeystroke(keystroke);
        FinishKeyDispatch(window, frame, e, path, cx);
        if (!window.IsClosed && cx.PropagateEvent && e is KeyDownEvent kdown) TabFallback(window, kdown.Keystroke, cx);
    }

    // Gpx convenience (GPUI leaves Tab to app bindings): an unhandled tab / shift-tab moves focus between tab stops.
    static void TabFallback(Window window, Keystroke k, App cx)
    {
        if (k.Key != "tab" || k.Modifiers.Control || k.Modifiers.Alt || k.Modifiers.Platform || k.Modifiers.Function) return;
        if (k.Modifiers.Shift) window.FocusPrev(); else window.FocusNext();
        cx.PropagateEvent = false;
    }

    // A null part is empty.
    sealed class MatchResult
    {
        public List<Keystroke>? Pending;
        public List<KeyBinding>? Bindings;
        public List<(Keystroke Keystroke, List<KeyBinding> Bindings)>? Replay;
    }

    // Behavior mirrors gpui/src/key_dispatch.rs dispatch_key/replay_prefix: when a pending prefix stops matching,
    // the longest prefix that is itself bound is replayed and the rest is re-matched.
    static MatchResult MatchKeys(List<Keystroke>? pendingInput, Keystroke keystroke, List<KeyContext> contexts, Keymap keymap)
    {
        var input = new List<Keystroke>((pendingInput?.Count ?? 0) + 1);
        if (pendingInput is not null) input.AddRange(pendingInput);
        input.Add(keystroke);
        var (bindings, isPending) = keymap.BindingsForInputCore(input, contexts);
        if (isPending) return new MatchResult { Pending = input };
        if (bindings.Count > 0) return new MatchResult { Bindings = bindings };
        if (input.Count == 1) return new MatchResult();
        input.RemoveAt(input.Count - 1);
        var (suffix, replay) = ReplayPrefix(input, contexts, keymap);
        var r = MatchKeys(suffix, keystroke, contexts, keymap);
        if (r.Replay is not null) replay.AddRange(r.Replay);
        r.Replay = replay;
        return r;
    }

    static (List<Keystroke> Suffix, List<(Keystroke, List<KeyBinding>)> Replay) ReplayPrefix(List<Keystroke> input, List<KeyContext> contexts, Keymap keymap)
    {
        var replay = new List<(Keystroke, List<KeyBinding>)>();
        for (int last = input.Count - 1; last >= 0; last--)
        {
            var (b, _) = keymap.BindingsForInputCore(input.GetRange(0, last + 1), contexts);
            if (b.Count > 0)
            {
                replay.Add((input[last], b));
                return (input.GetRange(last + 1, input.Count - last - 1), replay);
            }
        }
        replay.Add((input[0], []));
        return (input.GetRange(1, input.Count - 1), replay);
    }

    internal List<(Keystroke, List<KeyBinding>)>? TakePendingReplay(int generation, InputFrame frame, FocusHandle? focus, App cx)
    {
        if (generation != _pendingGeneration) return null;
        var p = _pending;
        _pending = null;
        if (p is null || p.Focus != focus?.Id) return null;
        var keymap = cx.Keymap;
        var contexts = frame.Dispatch.ContextStack(frame.Dispatch.DispatchPath(frame.Target(focus)));
        // Replay every pending keystroke: bound prefixes dispatch their action, the rest go to key listeners / text input.
        var replay = new List<(Keystroke, List<KeyBinding>)>();
        var rest = p.Keystrokes;
        while (rest.Count > 0)
        {
            var (suffix, r) = ReplayPrefix(rest, contexts, keymap);
            replay.AddRange(r);
            rest = suffix;
        }
        return replay;
    }

    internal static void ReplayKeys(Window window, InputFrame frame, List<(Keystroke Keystroke, List<KeyBinding> Bindings)> replays, App cx)
    {
        int node = frame.Target(window.FocusedHandle);
        var path = frame.Dispatch.DispatchPath(node);
        foreach (var (ks, bindings) in replays)
        {
            cx.PropagateEvent = true;
            bool handled = false;
            foreach (var b in bindings)
            {
                DispatchAction(window, frame, node, b.Action, cx);
                if (window.IsClosed) return;
                if (!cx.PropagateEvent) { handled = true; break; }
            }
            if (handled) continue;
            var ev = new KeyDownEvent(ks);
            DispatchKeyDownUp(window, frame, ev, path, cx);
            if (window.IsClosed) return;
            if (!cx.PropagateEvent) continue;
            if (ks.KeyChar is { Length: > 0 } text && !ks.Modifiers.Control && !ks.Modifiers.Platform && frame.InputHandler is { } h)
                h.ReplaceTextInRange(null, text);
        }
    }

    static void FinishKeyDispatch(Window window, InputFrame frame, PlatformInput e, List<int> path, App cx)
    {
        DispatchKeyDownUp(window, frame, e, path, cx);
        if (window.IsClosed || !cx.PropagateEvent) return;
        if (e is ModifiersChangedEvent mc)
        {
            var tree = frame.Dispatch;
            for (int i = path.Count - 1; i >= 0; i--)
                if (tree.Node(path[i]).ModifiersListeners is { } ls)
                    foreach (var l in ls.ToArray()) { l(mc, window, cx); if (window.IsClosed || !cx.PropagateEvent) return; }
        }
    }

    static void DispatchKeyDownUp(Window window, InputFrame frame, PlatformInput e, List<int> path, App cx)
    {
        var tree = frame.Dispatch;
        foreach (var n in path)
            if (tree.Node(n).KeyListeners is { } ls)
                foreach (var l in ls.ToArray()) { l(e, DispatchPhase.Capture, window, cx); if (window.IsClosed || !cx.PropagateEvent) return; }
        for (int i = path.Count - 1; i >= 0; i--)
            if (tree.Node(path[i]).KeyListeners is { } ls)
                foreach (var l in ls.ToArray()) { l(e, DispatchPhase.Bubble, window, cx); if (window.IsClosed || !cx.PropagateEvent) return; }
    }
}
