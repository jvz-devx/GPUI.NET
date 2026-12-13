// The notes model: an app-level entity that every window reads. Notes live in memory; a note opened from a file keeps its
// path, and saving it writes the file back.
using Gpx;

namespace NotesExample;

/// <summary>One note. The title is the first non-empty line of the body.</summary>
public sealed record Note(int Id, string Body, string? Path = null)
{
    public string Title => TitleOf(Body);

    public static string TitleOf(string body)
    {
        foreach (var line in body.Split('\n'))
            if (line.Trim() is { Length: > 0 } t) return t;
        return "Untitled";
    }
}

/// <summary>All notes, in display order. Change it through <see cref="Entity{T}.Update"/> so observers re-render.</summary>
public sealed class NotesStore
{
    readonly List<Note> _notes = [];
    readonly Dictionary<int, int> _index = [];
    IReadOnlyList<int> _all = [];
    int _nextId = 1;

    /// <summary>A store with <paramref name="count"/> generated notes (the same text on every run).</summary>
    public static NotesStore Generated(int count)
    {
        var s = new NotesStore();
        string[] topics = ["Groceries", "Meeting", "Ideas", "Recipe", "Travel", "Reading", "Workout", "Garden", "Budget", "Music"];
        string[] lines = ["milk, eggs and bread", "call the plumber before Friday", "try the new layout engine",
            "two cups of flour, one of sugar", "book the train to Utrecht", "finish chapter four", "5 km run, then stretch",
            "plant the tulip bulbs", "move 200 to savings", "practice the scales slowly"];
        for (int i = 0; i < count; i++)
        {
            int t = i % topics.Length;
            int id = s._nextId++;
            s._index[id] = i;
            s._notes.Add(new Note(id, $"{topics[t]} {i + 1:00000}\n{lines[(i * 7) % lines.Length]}\n{lines[(i * 3 + 1) % lines.Length]}\n"));
        }
        s._all = s._notes.ConvertAll(n => n.Id);
        return s;
    }

    /// <summary>Number of notes.</summary>
    public int Count => _notes.Count;

    /// <summary>Every note id in display order (a new list after each add, as Kit's list box expects).</summary>
    public IReadOnlyList<int> All => _all;

    /// <summary>The note with this id.</summary>
    public Note Get(int id) => _notes[_index[id]];

    /// <summary>The ids of notes whose text contains <paramref name="query"/> (case-insensitive); all of them for an empty query.</summary>
    public IReadOnlyList<int> Search(string query)
    {
        query = query.Trim();
        if (query.Length == 0) return _all;
        var hits = new List<int>();
        foreach (var n in _notes)
            if (n.Body.Contains(query, StringComparison.OrdinalIgnoreCase)) hits.Add(n.Id);
        return hits;
    }

    /// <summary>Adds a note at the end and returns its id.</summary>
    public int Add(string body, string? path, Context<NotesStore> cx)
    {
        int id = AddNote(body, path);
        cx.Notify();
        return id;
    }

    /// <summary>Replaces a note's body (and path, when given).</summary>
    public void Save(int id, string body, string? path, Context<NotesStore> cx)
    {
        int ix = _index[id];
        _notes[ix] = _notes[ix] with { Body = body, Path = path ?? _notes[ix].Path };
        cx.Notify();
    }

    int AddNote(string body, string? path)
    {
        int id = _nextId++;
        _index[id] = _notes.Count;
        _notes.Add(new Note(id, body, path));
        var all = new List<int>(_all.Count + 1);
        all.AddRange(_all);
        all.Add(id);
        _all = all;
        return id;
    }
}
