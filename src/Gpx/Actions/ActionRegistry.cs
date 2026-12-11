// Action registry by name (GPUI: ActionRegistry / build_action, gpui/src/action.rs). Native-AOT safe:
// actions are registered with explicit factories (no reflection, no type scanning).
using System.Text.Json;

namespace Gpx;

/// <summary>Thrown when an action name is unknown or its JSON arguments are invalid.</summary>
public sealed class ActionBuildException(string message) : Exception(message);

/// <summary>
/// Maps action names ("editor::Undo") to factories so actions can be built from keymap text and menus. A name belongs to one
/// action type: registering it again for the same type replaces the factory, for another type throws (GPUI panics on any
/// duplicate name).
/// <code>registry.Register("editor::Undo", () => new Undo());
/// registry.Register("editor::MoveBy", args => new MoveBy(args?.GetProperty("lines").GetInt32() ?? 1));</code>
/// </summary>
public sealed class ActionRegistry
{
    readonly Dictionary<string, (Type Type, Func<JsonElement?, IAction> Build)> _byName = new(StringComparer.Ordinal);
    readonly Dictionary<Type, string> _nameByType = [];

    /// <summary>Registers a parameterless action under its own Name.</summary>
    public void Register<A>(Func<A> factory) where A : IAction
    {
        var sample = factory();
        Register(sample.Name, _ => factory());
    }

    /// <summary>Registers a parameterless action under an explicit name.</summary>
    public void Register<A>(string name, Func<A> factory) where A : IAction => Register(name, _ => factory());

    /// <summary>Registers an action whose arguments come from JSON (null when the keymap gave none).</summary>
    public void Register<A>(string name, Func<JsonElement?, A> factory) where A : IAction => Add(name, typeof(A), args => factory(args));

    /// <summary>Registers a parameterless action instance under its <see cref="IAction.Name"/> (action records are immutable,
    /// so the instance is reused for every keymap entry).</summary>
    public void Register(IAction action) => Add(action.Name, action.GetType(), _ => action);

    void Add(string name, Type type, Func<JsonElement?, IAction> build)
    {
        if (_byName.TryGetValue(name, out var existing) && existing.Type != type)
            throw new ArgumentException($"Action name '{name}' is already registered for {existing.Type.FullName}, so {type.FullName} can't use it: " +
                "keymaps and menus would build the wrong action. Fix: give one of them its own name (override IAction.Name, e.g. " +
                "public string Name => \"terminal::Copy\";) or register it under a different name.", nameof(name));
        _byName[name] = (type, build);
        _nameByType[type] = name;
    }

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
        try { return f.Build(args); }
        catch (Exception e) when (e is not ActionBuildException) { throw new ActionBuildException($"invalid arguments for '{name}': its factory failed with: {e.Message} Fix: pass the JSON arguments the factory registered for '{name}' expects (in a keymap: [\"{name}\", {{ ... }}]), or none if it takes none."); }
    }
}
