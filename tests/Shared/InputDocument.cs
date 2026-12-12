namespace Gpx.TestShared;

/// <summary>Editable UTF-16 document for native IME tests. The platform fixtures supply their own range and hit-test behavior.</summary>
abstract class InputDocument : IPlatformInputHandler
{
    public string Text = "";
    public Utf16Range? Marked;
    public Utf16Range Selection;
    public List<string> Log = [];
    public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => new(Selection, false);
    public Utf16Range? MarkedTextRange() => Marked;
    public abstract string? TextForRange(Utf16Range range, out Utf16Range adjusted);
    public void ReplaceTextInRange(Utf16Range? range, string text)
    {
        var r = range ?? Marked ?? Selection;
        Text = Text[..r.Start] + text + Text[r.End..];
        Selection = new(r.Start + text.Length, r.Start + text.Length); Marked = null;
        Log.Add("replace:" + text);
    }
    public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? sel)
    {
        var r = range ?? Marked ?? Selection;
        Text = Text[..r.Start] + newText + Text[r.End..];
        Marked = newText.Length > 0 ? new(r.Start, r.Start + newText.Length) : null;
        var ls = sel ?? new(newText.Length, newText.Length);
        Selection = new(r.Start + ls.Start, r.Start + ls.End);
        Log.Add("mark:" + newText);
    }
    public void UnmarkText() { Marked = null; Log.Add("unmark"); }
    public abstract Bounds? BoundsForRange(Utf16Range range);
    public abstract int? CharacterIndexForPoint(Point point);
    public bool AcceptsTextInput => true;
}
