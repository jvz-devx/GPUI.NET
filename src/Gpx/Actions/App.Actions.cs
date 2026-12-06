// Owner: agent C. App-level keymap, global action listeners, propagation flag, focus handle factory, clipboard and
// menu-action routing (GPUI: App::bind_keys, on_action, stop_propagation/propagate, focus_handle, write_to_clipboard).
namespace Gpx;

/// <summary>Plain-text clipboard content (GPUI: ClipboardItem, text only in v0.1).</summary>
public sealed record ClipboardItem(string Text);

/// <summary>Per-application input state shared by every App/Context&lt;T&gt; instance of one application.</summary>
internal sealed class InputAppState
{
    public readonly Keymap Keymap = new();
    public readonly ActionRegistry Actions = new();
    public readonly Dictionary<Type, List<Action<IAction, DispatchPhase, App>>> GlobalActionListeners = [];
    public bool PropagateEvent = true;
}

public partial class App
{
    internal InputAppState InputState => GlobalOrDefault(static () => new InputAppState());
    Dictionary<Type, List<Action<IAction, DispatchPhase, App>>> _globalActionListeners => InputState.GlobalActionListeners;

    /// <summary>The application's key bindings.</summary>
    public Keymap Keymap => InputState.Keymap;
    /// <summary>Action factories by name (for keymap text and menus).</summary>
    public ActionRegistry ActionRegistry => InputState.Actions;
    /// <summary>Loads bindings from keymap JSON (see KeymapFile) using ActionRegistry. Returns parse errors (empty when all loaded).</summary>
    public List<string> LoadKeymap(string json)
    {
        var errors = new List<string>();
        BindKeys(KeymapFile.Parse(json, ActionRegistry, errors));
        return errors;
    }

    /// <summary>Adds key bindings (later bindings win over earlier ones at the same context depth).</summary>
    public void BindKeys(IEnumerable<KeyBinding> bindings) => Keymap.Add(bindings);
    /// <summary>Adds key bindings; later bindings win over earlier ones at the same context depth.</summary>
    public void BindKeys(params KeyBinding[] bindings) => Keymap.Add(bindings);
    /// <summary>Removes every key binding.</summary>
    public void ClearKeyBindings() => Keymap.Clear();

    /// <summary>Set by event/action dispatch; listeners call StopPropagation() or Propagate().</summary>
    public bool PropagateEvent { get => InputState.PropagateEvent; set => InputState.PropagateEvent = value; }
    /// <summary>Stops the current event/action from reaching further listeners.</summary>
    public void StopPropagation() => PropagateEvent = false;
    /// <summary>Lets an action continue to the next listener (action listeners stop propagation by default).</summary>
    public void Propagate() => PropagateEvent = true;

    /// <summary>Creates a new focus handle (GPUI: cx.focus_handle()).</summary>
    public FocusHandle FocusHandle() => new Gpx.FocusHandle();

    /// <summary>Registers an app-level action handler that runs when no element on the focused path handled the action
    /// (and for menu actions with no window). The listener runs in the bubble phase.</summary>
    public void OnAction<A>(Action<A, App> listener) where A : IAction
        => AddGlobalActionListener(typeof(A), (a, phase, cx) => { if (phase == DispatchPhase.Bubble) listener((A)a, cx); });

    /// <summary>Low-level: listener sees both phases.</summary>
    public void AddGlobalActionListener(Type actionType, Action<IAction, DispatchPhase, App> listener)
    {
        if (!_globalActionListeners.TryGetValue(actionType, out var list)) _globalActionListeners[actionType] = list = [];
        list.Add(listener);
    }

    internal Action<IAction, DispatchPhase, App>[] GlobalActionListeners(Type t)
        => _globalActionListeners.TryGetValue(t, out var l) ? l.ToArray() : [];

    /// <summary>Dispatches an action with no window context (App-level listeners only). Returns true if handled.</summary>
    public bool DispatchGlobalAction(IAction action)
    {
        var listeners = GlobalActionListeners(action.GetType());
        PropagateEvent = true;
        foreach (var l in listeners) { l(action, DispatchPhase.Capture, this); if (!PropagateEvent) return true; }
        for (int i = listeners.Length - 1; i >= 0; i--)
        {
            PropagateEvent = false;
            listeners[i](action, DispatchPhase.Bubble, this);
            if (!PropagateEvent) return true;
        }
        PropagateEvent = true;
        return false;
    }

    /// <summary>Routes a menu item's action: to the active window's focused element (then App listeners), or App listeners
    /// when no window is active. B wires IPlatform.OnMenuAction to this.</summary>
    partial void DispatchMenuActionPartial(IAction action) => DispatchMenuAction(action);

    /// <summary>
    /// The keystroke a menu item for this action should show as its key equivalent (GPUI: menus show the binding for their
    /// action): the most recently added single-keystroke binding that applies in the active window's focused context, or a
    /// binding with no context. Null when the action has no such binding.
    /// </summary>
    public Keystroke? KeyEquivalentFor(IAction action)
    {
        var window = ActiveWindow ?? (Windows.Count > 0 ? Windows[0] : null);
        IReadOnlyList<KeyContext> ctx = window is not null ? window.ContextStack() : [];
        KeyBinding? best = null;
        foreach (var b in Keymap.BindingsForAction(action))
            if (b.Keystrokes.Count == 1 && (b.Predicate is null || b.Predicate.Eval(ctx))) best = b;
        return best?.Keystrokes[0];
    }

    /// <summary>Dispatches a menu-selected action from the focused element of the active window (or app listeners). Returns true if handled.</summary>
    public bool DispatchMenuAction(IAction action)
    {
        var w = ActiveWindow ?? (Windows.Count > 0 ? Windows[0] : null);
        return w is not null ? w.DispatchActionNow(action, this) : DispatchGlobalAction(action);
    }

    /// <summary>Writes plain text to the platform clipboard (headless: in-memory; macOS: general pasteboard unless
    /// GPX_PASTEBOARD_NAME selects a private one).</summary>
    public void WriteToClipboard(ClipboardItem item) => Platform.WriteClipboardText(item.Text);
    /// <summary>Writes text to the platform clipboard (headless/private pasteboard in tests).</summary>
    public void WriteToClipboard(string text) => Platform.WriteClipboardText(text);
    /// <summary>Reads the platform clipboard, or null when it has no text.</summary>
    public ClipboardItem? ReadFromClipboard() => Platform.ReadClipboardText() is { } t ? new ClipboardItem(t) : null;
}
