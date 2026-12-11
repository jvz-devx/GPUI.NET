// App-level keymap, global action listeners, propagation flag, focus handle factory, clipboard and
// menu-action routing (GPUI: App::bind_keys, on_action, stop_propagation/propagate, focus_handle, write_to_clipboard).
namespace Gpx;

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
    /// <exception cref="InvalidOperationException">Read off the UI thread.</exception>
    public Keymap Keymap => InputState.Keymap;
    /// <summary>Action factories by name (for keymap text and menus).</summary>
    /// <exception cref="InvalidOperationException">Read off the UI thread.</exception>
    public ActionRegistry ActionRegistry => InputState.Actions;
    /// <summary>Loads bindings from keymap JSON (see KeymapFile) using ActionRegistry. Returns parse errors (empty when all loaded).</summary>
    /// <param name="json">A keymap file: a JSON array of sections, each with an optional "context" and a "bindings" object of
    /// keystrokes to action names, [name, args] pairs or null. Comments and trailing commas are allowed.</param>
    /// <returns>One message per section or binding that was skipped (unknown action, bad arguments, bad keystrokes); empty when every
    /// binding loaded. The bindings that parsed are added even when some fail.</returns>
    /// <exception cref="System.Text.Json.JsonException"><paramref name="json"/> is not valid JSON.</exception>
    /// <exception cref="FormatException">The JSON root is not an array of sections.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public IReadOnlyList<string> LoadKeymap(string json)
    {
        Core.CheckThread(nameof(LoadKeymap));
        var errors = new List<string>();
        BindKeys(KeymapFile.Parse(json, ActionRegistry, errors));
        return errors;
    }

    /// <summary>Adds key bindings, inline (<c>cx.BindKeys(a, b)</c>) or as a list. Later bindings win over earlier ones at the
    /// same context depth.</summary>
    /// <param name="bindings">The bindings to add, in order.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    /// <example>
    /// At startup: two keystrokes for one action, active while focus is inside an element with key context "NotesEditor" (see
    /// <see cref="DivInteractivityExtensions.OnAction{A}(Div,Action{A,Window,App})"/>).
    /// <code>
    /// cx.BindKeys(
    ///     new KeyBinding("secondary-s", new SaveNote(), "NotesEditor"),
    ///     new KeyBinding("ctrl-alt-s", new SaveNote(), "NotesEditor"));
    /// </code>
    /// </example>
    public void BindKeys(params IEnumerable<KeyBinding> bindings) { Core.CheckThread(nameof(BindKeys)); Keymap.Add(bindings); }

    /// <summary>Set by event/action dispatch; listeners call StopPropagation() or Propagate().</summary>
    internal bool PropagateEvent { get => InputState.PropagateEvent; set { Core.CheckThread(nameof(PropagateEvent)); InputState.PropagateEvent = value; } }
    /// <summary>Stops the current event/action from reaching further listeners.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void StopPropagation() => PropagateEvent = false;
    /// <summary>Lets an action continue to the next listener (action listeners stop propagation by default).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Propagate() => PropagateEvent = true;

    /// <summary>Creates a new focus handle (GPUI: cx.focus_handle()).</summary>
    /// <returns>A new focus handle owned by this application; pass it to an element with TrackFocus to make that element focusable.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public FocusHandle FocusHandle() { Core.CheckThread(nameof(FocusHandle)); return new Gpx.FocusHandle(Core.Identity); }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnAction<A>(Func<A, App, ValueTask> listener) where A : IAction => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void AddGlobalActionListener(Type actionType, Func<IAction, DispatchPhase, App, ValueTask> listener) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Registers an app-level action handler that runs when no element on the focused path handled the action
    /// (and for menu actions with no window). The listener runs in the bubble phase.</summary>
    /// <typeparam name="A">The action type to handle.</typeparam>
    /// <param name="listener">Called on the UI thread with the action. It stops propagation unless it calls <see cref="Propagate"/>.</param>
    /// <remarks>There is no way to remove the listener; it lives as long as the application.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void OnAction<A>(Action<A, App> listener) where A : IAction
    {
        Core.CheckThread(nameof(OnAction));
        AddGlobalActionListener(typeof(A), (a, phase, cx) => { if (phase == DispatchPhase.Bubble) listener((A)a, cx); });
    }

    /// <summary>Low-level: listener sees both phases.</summary>
    /// <param name="actionType">The action's runtime type; listeners match it exactly.</param>
    /// <param name="listener">Called on the UI thread for each dispatched action of <paramref name="actionType"/>, once in the capture
    /// phase and once in the bubble phase; check the phase argument. In <see cref="DispatchGlobalAction"/>, bubble listeners run in
    /// reverse registration order with propagation stopped before each call: call <see cref="Propagate"/> to pass the action on.</param>
    /// <remarks>There is no way to remove the listener; it lives as long as the application.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void AddGlobalActionListener(Type actionType, Action<IAction, DispatchPhase, App> listener)
    {
        Core.CheckThread(nameof(AddGlobalActionListener));
        if (!_globalActionListeners.TryGetValue(actionType, out var list)) _globalActionListeners[actionType] = list = [];
        list.Add(listener);
    }

    internal Action<IAction, DispatchPhase, App>[] GlobalActionListeners(Type t)
        => _globalActionListeners.TryGetValue(t, out var l) ? l.ToArray() : [];

    /// <summary>Dispatches an action with no window context (App-level listeners only). Returns true if handled.</summary>
    /// <param name="action">The action to dispatch.</param>
    /// <returns>True when a listener stopped propagation (handled it); false when none did or none is registered.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public bool DispatchGlobalAction(IAction action)
    {
        Core.CheckThread(nameof(DispatchGlobalAction));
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

    /// <summary>
    /// The keystroke a menu item for this action should show as its key equivalent (GPUI: menus show the binding for their
    /// action): the most recently added single-keystroke binding that applies in the active window's focused context, or a
    /// binding with no context. Null when the action has no such binding.
    /// </summary>
    /// <param name="action">The action a menu item dispatches.</param>
    /// <returns>The chosen binding's keystroke, or null.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Keystroke? KeyEquivalentFor(IAction action)
    {
        Core.CheckThread(nameof(KeyEquivalentFor));
        var window = ActiveWindow ?? (Windows.Count > 0 ? Windows[0] : null);
        IReadOnlyList<KeyContext> ctx = window is not null ? window.ContextStack() : [];
        KeyBinding? best = null;
        foreach (var b in Keymap.BindingsForAction(action))
            if (b.Keystrokes.Count == 1 && (b.Predicate is null || b.Predicate.Eval(ctx))) best = b;
        return best?.Keystrokes[0];
    }

    /// <summary>Dispatches a menu-selected action from the focused element of the active window (or app listeners). Returns true if handled.</summary>
    /// <param name="action">The action the menu item dispatches.</param>
    /// <returns>True when a listener handled it.</returns>
    /// <remarks>With no active window the first open window is used; with no window at all only App-level listeners run.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public bool DispatchMenuAction(IAction action)
    {
        Core.CheckThread(nameof(DispatchMenuAction));
        var w = ActiveWindow ?? (Windows.Count > 0 ? Windows[0] : null);
        return w is not null ? w.DispatchActionNow(action, this) : DispatchGlobalAction(action);
    }
}
