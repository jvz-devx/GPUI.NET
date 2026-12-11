// Action registry by name (GPUI: ActionRegistry / build_action, gpui/src/action.rs). Native-AOT safe:
// actions are registered with explicit factories (no reflection, no type scanning).
using System.Text.Json;

namespace Gpx;

/// <summary>Thrown when an action name is unknown or its JSON arguments are invalid.</summary>
public sealed class ActionBuildException(string message) : Exception(message);

/// <summary>
/// Maps action names ("editor::Undo") to factories so actions can be built from keymap text and menus. A name belongs to one
/// action type: registering it again for the same type replaces the factory, for another type throws (GPUI panics on any
/// duplicate name). The type is the runtime type of the action the factory builds, also when the factory is declared with an
/// interface or base type (<c>Register&lt;IAction&gt;(...)</c>).
/// <code>registry.Register("editor::Undo", () => new Undo());
/// registry.Register("editor::MoveBy", args => new MoveBy(args?.GetProperty("lines").GetInt32() ?? 1));</code>
/// </summary>
public sealed class ActionRegistry
{
    // Owner is the runtime type of the actions a name builds, or null while unknown: a factory declared with an interface or an
    // unsealed type that needs arguments can't be sampled, so its first Build sets Owner. Checked is false when Build must compare
    // what it builds with Owner.
    sealed class Entry(Func<JsonElement?, IAction> build, Type? owner, bool @checked)
    {
        public Func<JsonElement?, IAction> Build { get; } = build;
        public Type? Owner { get; set; } = owner;
        public bool Checked { get; } = @checked;
    }

    readonly Dictionary<string, Entry> _byName = new(StringComparer.Ordinal);
    readonly Dictionary<Type, string> _nameByType = [];

    /// <summary>Registers a parameterless action under its own Name.</summary>
    public void Register<A>(Func<A> factory) where A : IAction
    {
        var sample = factory();
        Add(sample.Name, sample.GetType(), _ => factory());
    }

    /// <summary>Registers a parameterless action under an explicit name.</summary>
    public void Register<A>(string name, Func<A> factory) where A : IAction => Register(name, _ => factory());

    /// <summary>Registers an action whose arguments come from JSON (null when the keymap gave none). When <typeparamref name="A"/>
    /// is an interface or a class that isn't sealed, the factory is called once with null arguments to learn the action type.</summary>
    public void Register<A>(string name, Func<JsonElement?, A> factory) where A : IAction
    {
        // The declared type of Register<IAction>(...) says nothing about the action it builds, and keying on it let two such
        // registrations of different actions replace each other silently. Sample the factory for the runtime type instead.
        Type? type = typeof(A).IsSealed ? typeof(A) : null;
        if (type is null)
        {
            try { type = factory(null)?.GetType(); }
            catch (Exception) { /* needs arguments: its first Build checks the type */ }
        }
        Add(name, type, args => factory(args));
    }

    /// <summary>Registers a parameterless action instance under its <see cref="IAction.Name"/> (action records are immutable,
    /// so the instance is reused for every keymap entry).</summary>
    public void Register(IAction action) => Add(action.Name, action.GetType(), _ => action);

    void Add(string name, Type? type, Func<JsonElement?, IAction> build)
    {
        Type? owner = type;
        if (_byName.TryGetValue(name, out var existing) && existing.Owner is { } first)
        {
            if (type is not null && type != first) throw Conflict(name, first, type);
            owner = first;
        }
        _byName[name] = new Entry(build, owner, @checked: type is not null);
        if (type is not null) _nameByType[type] = name;
    }

    static ArgumentException Conflict(string name, Type first, Type other) =>
        new($"Action name '{name}' is already registered for {first.FullName}, so {other.FullName} can't use it: " +
            "keymaps and menus would build the wrong action. Fix: give one of them its own name (override IAction.Name, e.g. " +
            "public string Name => \"terminal::Copy\";) or register it under a different name.", nameof(name));

    /// <summary>True when an action with this name is registered.</summary>
    public bool Contains(string name) => _byName.ContainsKey(name);
    /// <summary>Every registered action name.</summary>
    public IEnumerable<string> Names => _byName.Keys;
    /// <summary>The registered name of an action type, or null.</summary>
    public string? NameOf(Type actionType) => _nameByType.TryGetValue(actionType, out var n) ? n : null;

    string UnknownMessage(string name)
    {
        // Suggest registered names with the same action part ("Undo") or a small edit distance, so typos are easy to fix.
        string tail = name.Contains("::") ? name[(name.LastIndexOf("::") + 2)..] : name;
        var close = _byName.Keys
            .Where(k => k.EndsWith("::" + tail, StringComparison.OrdinalIgnoreCase) || string.Equals(k, tail, StringComparison.OrdinalIgnoreCase) || Distance(k, name) <= 2)
            .OrderBy(k => Distance(k, name)).Take(3).ToList();
        var msg = $"unknown action '{name}'";
        if (close.Count > 0) msg += $"; did you mean {string.Join(" or ", close.Select(c => $"'{c}'"))}?";
        else msg += $". Register it first: cx.ActionRegistry.Register(\"{name}\", () => new MyAction())";
        return msg;
    }

    static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1]; var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>Builds an action by name. Throws ActionBuildException for unknown names or factory errors.</summary>
    public IAction Build(string name, JsonElement? args = null)
    {
        if (!_byName.TryGetValue(name, out var f)) throw new ActionBuildException(UnknownMessage(name));
        IAction action;
        try { action = f.Build(args); }
        catch (Exception e) when (e is not ActionBuildException) { throw new ActionBuildException($"invalid arguments for '{name}': its factory failed with: {e.Message} Fix: pass the JSON arguments the factory registered for '{name}' expects (in a keymap: [\"{name}\", {{ ... }}]), or none if it takes none."); }
        if (f.Checked) return action;
        // A factory registered without a known type: the first build sets the name's type, and a factory that builds another
        // type under the same name is the conflict Register rejects when it can see the type.
        var type = action.GetType();
        if (f.Owner is null) { f.Owner = type; _nameByType[type] = name; }
        else if (f.Owner != type) throw new ActionBuildException(Conflict(name, f.Owner, type).Message);
        return action;
    }
}
