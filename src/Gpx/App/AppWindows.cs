namespace Gpx;

/// <summary>One immutable membership snapshot per open or close. A callback can change the
/// registry while a frame is walking the old snapshot. Never hand out the writable array.</summary>
internal sealed class AppWindows
{
    Window[] _members = [];
    ulong _nextId = 1;
    long _stackCounter;

    internal IReadOnlyList<Window> Snapshot { get; private set; } = Array.Empty<Window>();
    internal ReadOnlySpan<Window> Open => _members;
    internal WindowId NextId() => new(_nextId++);
    internal long NextStackSequence() => ++_stackCounter;

    internal void Add(Window window) => Publish([.. _members, window]);

    internal void Remove(Window window)
    {
        int i = Array.IndexOf(_members, window);
        if (i < 0) return;
        Publish([.. _members.AsSpan(0, i), .. _members.AsSpan(i + 1)]);
    }

    void Publish(Window[] members)
    {
        Snapshot = members.Length == 0 ? Array.Empty<Window>() : Array.AsReadOnly(members);
        _members = members;
    }

    internal Window? Building { get; private set; }
    internal Window? Drawing { get; private set; }

    internal Entity<V> BuildRoot<V>(AppCore core, Window window, Func<Window, App, Entity<V>> build) where V : class
    {
        var previous = Building;
        Building = window;
        try
        {
            var root = build(window, core.Root);
            core.CheckOwner(root.Slot);
            if (!window.IsClosed && root.IsReleased) throw AppCore.ReleasedError(root.Slot);
            return root;
        }
        finally { Building = previous; }
    }

    internal Window? SwapDrawing(Window? window)
    {
        var previous = Drawing;
        Drawing = window;
        return previous;
    }
}
