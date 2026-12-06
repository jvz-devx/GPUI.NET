using Gpx;

namespace ActionsTodoExample;

public sealed record TodoItem(int Id, string Title, bool Done);

/// <summary>Events the store emits (GPUI: `impl EventEmitter<TodoEvent> for TodoStore {}`).</summary>
public abstract record TodoEvent;
public sealed record ItemAdded(TodoItem Item) : TodoEvent;
public sealed record ItemToggled(int Id, bool Done) : TodoEvent;
public sealed record ItemRemoved(int Id, string Title) : TodoEvent;
public sealed record DoneCleared(int Count) : TodoEvent;

/// <summary>
/// The shared model. It is an ordinary entity: views hold an Entity&lt;TodoStore&gt; handle, read it while rendering,
/// and mutate it through Update. Every mutation calls Notify (observers re-render) and Emits a TodoEvent (subscribers react).
/// </summary>
public sealed class TodoStore : IEventEmitter<TodoEvent>
{
    readonly List<TodoItem> _items = [];
    int _nextId = 1;

    public IReadOnlyList<TodoItem> Items => _items;
    public int DoneCount => _items.Count(i => i.Done);

    public void Add(string title, Context<TodoStore> cx)
    {
        title = title.Trim();
        if (title.Length == 0) return;
        var item = new TodoItem(_nextId++, title, false);
        _items.Add(item);
        Changed(new ItemAdded(item), cx);
    }

    public void Toggle(int id, Context<TodoStore> cx)
    {
        int ix = _items.FindIndex(i => i.Id == id);
        if (ix < 0) return;
        _items[ix] = _items[ix] with { Done = !_items[ix].Done };
        Changed(new ItemToggled(id, _items[ix].Done), cx);
    }

    public void SetAllDone(Context<TodoStore> cx)
    {
        for (int i = 0; i < _items.Count; i++)
            if (!_items[i].Done) { _items[i] = _items[i] with { Done = true }; Changed(new ItemToggled(_items[i].Id, true), cx); }
    }

    public void Remove(int id, Context<TodoStore> cx)
    {
        int ix = _items.FindIndex(i => i.Id == id);
        if (ix < 0) return;
        var title = _items[ix].Title;
        _items.RemoveAt(ix);
        Changed(new ItemRemoved(id, title), cx);
    }

    public void ClearDone(Context<TodoStore> cx)
    {
        int n = _items.RemoveAll(i => i.Done);
        if (n > 0) Changed(new DoneCleared(n), cx);
    }

    static void Changed(TodoEvent e, Context<TodoStore> cx)
    {
        cx.Notify();                          // observers (cx.Observe) run, windows showing the store re-render
        cx.Emit<TodoStore, TodoEvent>(e);     // subscribers (cx.Subscribe) receive the event
    }
}
