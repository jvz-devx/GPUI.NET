[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Gpx.Components")]

namespace Gpx;

internal sealed class CompositionCommit
{
    [ThreadStatic] static (CompositionCommit Commit, bool Removing)? _replacement;

    internal void Replace(IPlatformInputHandler handler, Utf16Range? range, string text, bool removing)
    {
        var previous = _replacement;
        _replacement = (this, removing);
        try { handler.ReplaceTextInRange(range, text); }
        finally { _replacement = previous; }
    }

    internal static (CompositionCommit? Commit, bool Removing) TakeReplacement()
    {
        var replacement = _replacement;
        _replacement = null;
        return replacement is { } value ? (value.Commit, value.Removing) : default;
    }
}
