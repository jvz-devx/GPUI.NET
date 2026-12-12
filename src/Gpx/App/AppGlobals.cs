namespace Gpx;

/// <summary>One value per declared type. Changes go through the app's effect queue so observers
/// run after the outermost update and views see the new global revision even without observers.</summary>
internal sealed class AppGlobals(AppCore core)
{
    readonly Dictionary<Type, object> _values = new();

    public bool Has<G>() where G : class => _values.ContainsKey(typeof(G));

    public G? TryGet<G>() where G : class => _values.TryGetValue(typeof(G), out var value) ? (G)value : null;

    public G Get<G>() where G : class => _values.TryGetValue(typeof(G), out var value) ? (G)value
        : throw new InvalidOperationException($"no global of type {typeof(G).Name} is set. Fix: call cx.SetGlobal(new {typeof(G).Name}(..)) at startup, or use TryGlobal/GlobalOrDefault.");

    public G GetOrCreate<G>(Func<G> create) where G : class
    {
        core.CheckThread(nameof(App.GlobalOrDefault));
        if (_values.TryGetValue(typeof(G), out var value)) return (G)value;
        var created = create();
        Set(created);
        return created;
    }

    public void Set<G>(G value) where G : class
    {
        core.CheckThread(nameof(App.SetGlobal));
        _values[typeof(G)] = value;
        core.NotifyGlobal(typeof(G));
    }

    public R Update<G, R>(App app, Func<G, App, R> update) where G : class
    {
        core.CheckThread(nameof(App.UpdateGlobal));
        var value = Get<G>();
        var result = core.Batch(() => update(value, app));
        core.NotifyGlobal(typeof(G));
        return result;
    }

    public bool Remove<G>() where G : class
    {
        core.CheckThread(nameof(App.RemoveGlobal));
        if (!_values.Remove(typeof(G))) return false;
        core.NotifyGlobal(typeof(G));
        return true;
    }

    public void Clear()
    {
        core.CheckThread(nameof(App.ClearGlobals));
        var keys = _values.Keys.ToArray();
        _values.Clear();
        foreach (var key in keys) core.NotifyGlobal(key);
    }
}
