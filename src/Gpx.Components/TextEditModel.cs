// Editing model behind TextInput: UTF-16 offsets, grapheme-aware movement/deletion (System.Globalization
// text elements, UAX #29 extended grapheme clusters incl. emoji ZWJ sequences and combining marks), word movement,
// selection with anchor/head, IME marked text, undo/redo. Behavior modeled on gpui/examples/input.rs and macOS text fields.
using System.Globalization;
using System.Text;

namespace Gpx.Components;

/// <summary>Pure text editing state used by <see cref="TextInput"/>. All offsets are UTF-16 code units.</summary>
public sealed class TextEditModel
{
    string _text = "";
    int _anchor, _head;
    readonly List<Snapshot> _undo = [], _redo = [];
    EditKind _lastEdit = EditKind.None;
    // Read only while _lastEdit is Other, and every edit that sets Other replaces text, which resets this.
    bool _preeditRemoved;

    readonly record struct Snapshot(string Text, int Anchor, int Head);
    enum EditKind { None, Typing, Deleting, Other }

    /// <summary>Creates an empty model: no text, the caret at 0, no marked text and no undo history.</summary>
    public TextEditModel() { }

    /// <summary>The current text.</summary>
    public string Text => _text;
    /// <summary>Selection start..end (ordered).</summary>
    public Utf16Range Selection => new(Math.Min(_anchor, _head), Math.Max(_anchor, _head));
    /// <summary>True when the caret (head) is at the start of the selection.</summary>
    public bool SelectionReversed => _head < _anchor;
    /// <summary>Caret offset (the moving end of the selection), UTF-16.</summary>
    public int Caret => _head;
    // At a soft break the same offset can be the end of one row or the start of the next.
    // Only visual navigation requests the former. Direct edits and moves always reset it.
    internal bool CaretUpstream { get; set; }
    /// <summary>Fixed end of the selection, UTF-16.</summary>
    public int Anchor => _anchor;
    /// <summary>IME composition range, or null.</summary>
    public Utf16Range? MarkedRange { get; private set; }
    /// <summary>Maximum number of undo steps kept.</summary>
    public int UndoLimit { get; set; } = 200;
    /// <summary>True when there is a step to undo.</summary>
    public bool CanUndo => _undo.Count > 0;
    /// <summary>True when there is a step to redo.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Replaces the whole text (clears history and marked text, caret at end).</summary>
    /// <param name="text">The new text. Line breaks are handled as for inserted text (see <see cref="SingleLine"/>); it is
    /// not clamped to <see cref="MaxLength"/> and <see cref="ReadOnly"/> does not block it.</param>
    public void SetText(string text)
    {
        _text = Sanitize(text);
        CaretUpstream = false;
        _anchor = _head = _text.Length;
        MarkedRange = null;
        _undo.Clear(); _redo.Clear(); _lastEdit = EditKind.None;
    }

    /// <summary>Single-line fields drop line breaks from inserted text; multi-line fields (false) keep them, with CRLF and CR
    /// normalized to LF.</summary>
    public bool SingleLine { get; set; } = true;
    string Sanitize(string s) => SingleLine ? s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ')
        : s.Contains('\r') ? s.Replace("\r\n", "\n").Replace('\r', '\n') : s;

    /// <summary>
    /// Read-only: typing, paste, cut, deletion, undo/redo and IME composition change nothing (they return false, or null for
    /// <see cref="Cut"/>). Caret movement, selection and <see cref="SelectedText"/> (copy) still work, and <see cref="SetText"/> still
    /// replaces the text, since it is the app's own call.
    /// </summary>
    public bool ReadOnly { get; set; }

    /// <summary>
    /// Maximum text length in UTF-16 code units, or null for no limit. Typing, paste and IME commits insert only as many whole
    /// graphemes as fit; an insertion of which no grapheme fits changes nothing. IME preedit (marked text) may run past the limit
    /// while composing, like browser fields; the commit is clamped, and <see cref="UnmarkText"/> trims marked text that does not fit.
    /// <see cref="SetText"/> is not clamped, and lowering the limit does not shorten the text; deletion always works.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative value.</exception>
    public int? MaxLength
    {
        get => _maxLength;
        set => _maxLength = value is < 0 ? throw new ArgumentOutOfRangeException(nameof(value), value, "MaxLength must be 0 or more (null: no limit).") : value;
    }
    int? _maxLength;

    // The longest prefix of text made of whole graphemes that is at most available code units (callers check text.Length > available).
    static string FitText(string text, int available)
    {
        int end = 0;
        while (end < text.Length)
        {
            int len = StringInfo.GetNextTextElementLength(text, end);
            if (end + len > available) break;
            end += len;
        }
        return text[..end];
    }

    // Room left for text replacing r under MaxLength (int.MaxValue without a limit).
    int Room(Utf16Range r) => _maxLength is { } max ? max - (_text.Length - r.Length) : int.MaxValue;

    // Grapheme walks start at a boundary at or before the offset instead of at 0. UAX #29 breaks between any two printable ASCII
    // characters (no rule joins them), so such a position is a cluster start of the walk from 0 and the walk from it finds the same
    // boundaries. Looks back at most SafeStartReach units, else starts at 0.
    const int SafeStartReach = 256;

    int SafeStart(int limit)
    {
        for (int j = Math.Min(limit, _text.Length - 1), stop = Math.Max(1, limit - SafeStartReach); j >= stop; j--)
            if (char.IsBetween(_text[j], ' ', '~') && char.IsBetween(_text[j - 1], ' ', '~')) return j;
        return 0;
    }

    /// <summary>Offset of the grapheme boundary before offset (0 at start).</summary>
    /// <param name="offset">A UTF-16 offset; values outside the text are tolerated.</param>
    /// <returns>The start of the grapheme cluster that ends at or contains <paramref name="offset"/> - 1, or 0 when
    /// <paramref name="offset"/> is 0 or less.</returns>
    public int PrevBoundary(int offset)
    {
        int i = SafeStart(offset - 1), prev = i;
        while (i < offset)
        {
            int len = StringInfo.GetNextTextElementLength(_text, i);
            if (len <= 0) break;
            prev = i; i += len;
        }
        return prev;
    }

    /// <summary>Offset of the grapheme boundary after offset (Length at end).</summary>
    /// <param name="offset">A UTF-16 offset; values past the end are tolerated.</param>
    /// <returns>The end of the grapheme cluster containing <paramref name="offset"/>; the text length at or past the
    /// end.</returns>
    public int NextBoundary(int offset)
    {
        // The cluster containing offset starts at or before it and ends after it. At or past the end, start is the length and the
        // next cluster is empty.
        int start = SnapToBoundary(offset);
        return start + StringInfo.GetNextTextElementLength(_text, start);
    }

    /// <summary>Largest grapheme boundary &lt;= offset.</summary>
    /// <param name="offset">A UTF-16 offset.</param>
    /// <returns>The boundary, clamped to [0, text length].</returns>
    public int SnapToBoundary(int offset)
    {
        offset = Math.Min(offset, _text.Length); // a negative offset walks nothing from SafeStart's 0
        int i = SafeStart(offset);
        while (i < offset)
        {
            int len = StringInfo.GetNextTextElementLength(_text, i);
            if (i + len > offset) break;
            i += len;
        }
        return i;
    }

    enum CharClass { Space, Punct, Word }
    CharClass ClassAt(int i)
    {
        Rune.DecodeFromUtf16(_text.AsSpan(i), out var r, out _);
        if (Rune.IsWhiteSpace(r)) return CharClass.Space;
        if (Rune.IsLetterOrDigit(r) || r.Value == '_' || Rune.GetUnicodeCategory(r) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark) return CharClass.Word;
        return CharClass.Punct;
    }

    /// <summary>Start of the previous word (macOS alt-left): skips spaces/punctuation, then word characters.</summary>
    /// <param name="offset">The UTF-16 offset to start from, snapped to a grapheme boundary first.</param>
    /// <returns>The offset of the word start, or 0 when no word precedes it.</returns>
    public int PrevWordBoundary(int offset)
    {
        int i = SnapToBoundary(offset);
        while (i > 0) { int p = PrevBoundary(i); if (ClassAt(p) == CharClass.Word) break; i = p; }
        while (i > 0) { int p = PrevBoundary(i); if (ClassAt(p) != CharClass.Word) break; i = p; }
        return i;
    }

    /// <summary>End of the next word (macOS alt-right).</summary>
    /// <remarks>Skips spaces and punctuation, then word characters (letters, digits, underscore and combining marks).</remarks>
    /// <param name="offset">The UTF-16 offset to start from, snapped to a grapheme boundary first.</param>
    /// <returns>The offset just past the word, or the text length when no word follows.</returns>
    public int NextWordBoundary(int offset)
    {
        int i = SnapToBoundary(offset);
        while (i < _text.Length && ClassAt(i) != CharClass.Word) i = NextBoundary(i);
        while (i < _text.Length && ClassAt(i) == CharClass.Word) i = NextBoundary(i);
        return i;
    }

    /// <summary>Range of the word (or run of spaces/punctuation) containing offset, for double-click selection.</summary>
    /// <param name="offset">A UTF-16 offset; an offset at or past the end uses the last character.</param>
    /// <returns>The range of the run of the same character class around <paramref name="offset"/>; (0, 0) for empty
    /// text.</returns>
    public Utf16Range WordRangeAt(int offset)
    {
        int at = SnapToBoundary(Math.Min(offset, _text.Length - 1)); // 0 in empty text, which gives (0, 0)
        var cls = ClassAt(at);
        int s = at, e = NextBoundary(at);
        while (s > 0) { int p = PrevBoundary(s); if (ClassAt(p) != cls) break; s = p; }
        while (e < _text.Length && ClassAt(e) == cls) e = NextBoundary(e);
        return new(s, e);
    }

    /// <summary>Start of the line containing offset: just after the previous LF, or 0.</summary>
    /// <param name="offset">A UTF-16 offset, clamped to the text.</param>
    /// <returns>The offset of the line start.</returns>
    public int LineStart(int offset)
    {
        offset = Math.Clamp(offset, 0, _text.Length);
        return offset == 0 ? 0 : _text.LastIndexOf('\n', offset - 1) + 1;
    }

    /// <summary>End of the line containing offset: the next LF, or the text length.</summary>
    /// <param name="offset">A UTF-16 offset, clamped to the text.</param>
    /// <returns>The offset of the LF ending the line (or of <paramref name="offset"/> itself when it is on an LF), or the
    /// text length on the last line.</returns>
    public int LineEnd(int offset)
    {
        offset = Math.Clamp(offset, 0, _text.Length);
        int i = _text.IndexOf('\n', offset);
        return i < 0 ? _text.Length : i;
    }

    /// <summary>Sets the selection (clamped to grapheme boundaries); head is where the caret goes.</summary>
    /// <remarks>Both offsets snap down to a grapheme boundary within the text. Marked text is left as it is, and the next
    /// typed character starts a new undo step.</remarks>
    /// <param name="anchor">The fixed end of the selection, UTF-16.</param>
    /// <param name="head">The caret end of the selection, UTF-16.</param>
    public void SetSelection(int anchor, int head)
    {
        _anchor = SnapToBoundary(anchor);
        _head = SnapToBoundary(head);
        _lastEdit = EditKind.None;
        CaretUpstream = false;
    }

    /// <summary>Moves the caret to offset; extend keeps the anchor (shift).</summary>
    /// <param name="offset">The UTF-16 offset, snapped down to a grapheme boundary within the text.</param>
    /// <param name="extend">True to keep the anchor and extend the selection; false collapses the selection at the
    /// caret.</param>
    public void MoveTo(int offset, bool extend)
    {
        offset = SnapToBoundary(offset);
        if (extend) _head = offset; else _anchor = _head = offset;
        _lastEdit = EditKind.None;
        CaretUpstream = false;
    }

    /// <summary>Moves one grapheme left, or collapses a selection to its start.</summary>
    /// <param name="extend">True to move the caret and keep the anchor (shift); false collapses a selection, or moves.</param>
    public void MoveLeft(bool extend)
    {
        if (!extend && _anchor != _head) { MoveTo(Selection.Start, false); return; }
        MoveTo(PrevBoundary(_head), extend);
    }

    /// <summary>Moves one grapheme right, or collapses a selection to its end.</summary>
    /// <param name="extend">True to move the caret and keep the anchor (shift); false collapses a selection, or moves.</param>
    public void MoveRight(bool extend)
    {
        if (!extend && _anchor != _head) { MoveTo(Selection.End, false); return; }
        MoveTo(NextBoundary(_head), extend);
    }

    /// <summary>Moves to the previous word start.</summary>
    /// <param name="extend">True to keep the anchor and extend the selection (shift); false collapses it at the caret.</param>
    public void MoveWordLeft(bool extend) => MoveTo(PrevWordBoundary(_head), extend);
    /// <summary>Moves to the next word end.</summary>
    /// <param name="extend">True to keep the anchor and extend the selection (shift); false collapses it at the caret.</param>
    public void MoveWordRight(bool extend) => MoveTo(NextWordBoundary(_head), extend);
    /// <summary>Moves to the start of the text.</summary>
    /// <param name="extend">True to keep the anchor and extend the selection (shift); false collapses it at the caret.</param>
    public void MoveHome(bool extend) => MoveTo(0, extend);
    /// <summary>Moves to the end of the text.</summary>
    /// <param name="extend">True to keep the anchor and extend the selection (shift); false collapses it at the caret.</param>
    public void MoveEnd(bool extend) => MoveTo(_text.Length, extend);
    /// <summary>Moves to the start of the caret's line (the start of the text in a single-line field).</summary>
    /// <param name="extend">True to keep the anchor and extend the selection (shift); false collapses it at the caret.</param>
    public void MoveLineStart(bool extend) => MoveTo(LineStart(_head), extend);
    /// <summary>Moves to the end of the caret's line (the end of the text in a single-line field).</summary>
    /// <param name="extend">True to keep the anchor and extend the selection (shift); false collapses it at the caret.</param>
    public void MoveLineEnd(bool extend) => MoveTo(LineEnd(_head), extend);
    /// <summary>Selects the whole text.</summary>
    public void SelectAll() { _anchor = 0; _head = _text.Length; _lastEdit = EditKind.None; CaretUpstream = false; }

    /// <summary>The selected text (empty when the selection is collapsed).</summary>
    public string SelectedText => _text.Substring(Selection.Start, Selection.Length);

    void PushUndo(EditKind kind)
    {
        // Consecutive typing (or deleting) coalesces into one undo step, like native text fields.
        if (kind is EditKind.Typing or EditKind.Deleting && _lastEdit == kind) return;
        _undo.Add(new Snapshot(_text, _anchor, _head));
        if (_undo.Count > UndoLimit) _undo.RemoveAt(0);
        _redo.Clear();
        _lastEdit = kind;
    }

    static bool SplitsSurrogatePair(string text, int offset) =>
        offset > 0 && offset < text.Length && char.IsSurrogatePair(text[offset - 1], text[offset]);

    static int ScalarStart(string text, int offset) => SplitsSurrogatePair(text, offset) ? offset - 1 : offset;

    Utf16Range NormalizeEditRange(Utf16Range range)
    {
        int start = Math.Clamp(range.Start, 0, _text.Length);
        int end = Math.Clamp(range.End, start, _text.Length);
        int scalarStart = ScalarStart(_text, start);
        return new(scalarStart, start == end ? scalarStart : SplitsSurrogatePair(_text, end) ? end + 1 : end);
    }

    void Replace(Utf16Range range, string text)
    {
        CaretUpstream = false;
        _preeditRemoved = false;
        _text = string.Concat(_text.AsSpan(0, range.Start), text, _text.AsSpan(range.End));
    }

    /// <summary>Inserts text at the caret replacing the selection (or marked text). Returns true if the text changed.</summary>
    /// <param name="text">The text to insert; line breaks are handled per <see cref="SingleLine"/>, and only whole graphemes
    /// that fit <see cref="MaxLength"/> are inserted.</param>
    /// <returns>True when the model changed; false when <see cref="ReadOnly"/> is set, nothing fits under
    /// <see cref="MaxLength"/>, or an empty text replaced an empty selection.</returns>
    public bool Insert(string text) => ReplaceTextInRange(null, text);

    /// <summary>Pastes text over the selection as its own undo step (never coalesced with typing or another paste).</summary>
    /// <param name="text">The pasted text; it replaces the marked text when there is any, else the selection. Line breaks
    /// are handled per <see cref="SingleLine"/>, and only whole graphemes that fit <see cref="MaxLength"/> are pasted.</param>
    /// <returns>True when the model changed; false when <see cref="ReadOnly"/> is set, nothing fits under
    /// <see cref="MaxLength"/> (the selection is kept), or an empty text was pasted over an empty selection.</returns>
    public bool Paste(string text)
    {
        if (ReadOnly) return false;
        text = Sanitize(text);
        var r = MarkedRange ?? Selection;
        if (text.Length > 0 && text.Length > Room(r))
        {
            text = FitText(text, Room(r));
            if (text.Length == 0) return false;   // nothing fits: keep the selection rather than delete it
        }
        if (r.IsEmpty && text.Length == 0) return false;
        PushUndo(EditKind.Other);
        Replace(r, text);
        _anchor = _head = r.Start + text.Length;
        MarkedRange = null;
        return true;
    }

    /// <summary>IME/insert: replaces range (null = marked range, else selection), clears marked text, caret after the text.</summary>
    /// <param name="range">The UTF-16 range to replace, clamped to the text and widened so it does not split a surrogate
    /// pair; null replaces the marked range, or the selection when nothing is marked.</param>
    /// <param name="text">The replacement; line breaks are handled per <see cref="SingleLine"/>, and only whole graphemes
    /// that fit <see cref="MaxLength"/> are inserted.</param>
    /// <returns>True when the model changed; false when <see cref="ReadOnly"/> is set, nothing fits under
    /// <see cref="MaxLength"/> and no text is marked, or an empty text replaced an empty range with nothing marked.</returns>
    public bool ReplaceTextInRange(Utf16Range? range, string text) => ReplaceText(range, text, false, false);

    /// <summary>Commits IME text as part of the current composition's undo step.</summary>
    /// <remarks>
    /// A platform may first commit empty text to remove preedit before dispatching a key binding, then commit the
    /// unhandled key's text with <paramref name="followsPreeditRemoval"/> set. The two calls are grouped only if the model
    /// did not change in between.
    /// </remarks>
    /// <param name="replacementRange">The UTF-16 range to replace, as for <see cref="ReplaceTextInRange"/>; null replaces
    /// the marked range, or the selection when nothing is marked.</param>
    /// <param name="text">The committed text, clamped to <see cref="MaxLength"/>; empty text removes the marked text.</param>
    /// <param name="followsPreeditRemoval">True when this commit follows an empty commit that removed the preedit, so both
    /// share one undo step.</param>
    /// <returns>Whether the edit changed the model.</returns>
    public bool CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval = false)
        => ReplaceText(replacementRange, text, true, followsPreeditRemoval);

    bool ReplaceText(Utf16Range? range, string text, bool isCommit, bool followsPreeditRemoval)
    {
        if (ReadOnly) return false;
        bool removingPreedit = isCommit && text.Length == 0 && MarkedRange is not null;
        text = Sanitize(text);
        var r = NormalizeEditRange(range ?? MarkedRange ?? Selection);
        if (text.Length > 0 && text.Length > Room(r))   // deleting (empty text) always works, even above the limit
        {
            // A commit that fits nothing still removes the marked text; plain typing that fits nothing changes nothing.
            text = FitText(text, Room(r));
            if (text.Length == 0 && MarkedRange is null) return false;
        }
        if (r.IsEmpty && text.Length == 0 && MarkedRange is null) return false;
        // Committing a composition belongs to the undo step pushed when the composition started.
        bool continuing = followsPreeditRemoval && _preeditRemoved && _lastEdit == EditKind.Other;
        if (MarkedRange is null && !continuing)
            PushUndo(!followsPreeditRemoval && text.Length > 0 && r.IsEmpty ? EditKind.Typing : EditKind.Other);
        else _lastEdit = EditKind.Other;
        Replace(r, text);
        _preeditRemoved = removingPreedit;
        _anchor = _head = r.Start + text.Length;
        MarkedRange = null;
        return true;
    }

    /// <summary>IME composition: replaces range (null = marked range, else selection) with text and marks it.
    /// newSelectedRange is relative to the start of the inserted text (null = caret at its end). Empty text unmarks.</summary>
    /// <remarks>Does nothing while <see cref="ReadOnly"/> is set. The marked text is not clamped to
    /// <see cref="MaxLength"/>; the commit is.</remarks>
    /// <param name="range">The UTF-16 range to replace, as for <see cref="ReplaceTextInRange"/>; null replaces the marked
    /// range, or the selection when nothing is marked.</param>
    /// <param name="text">The composition (preedit) text; line breaks are handled per <see cref="SingleLine"/>.</param>
    /// <param name="newSelectedRange">The selection inside the composition, relative to its start and clamped to it; null
    /// puts the caret at its end.</param>
    public void ReplaceAndMarkTextInRange(Utf16Range? range, string text, Utf16Range? newSelectedRange)
    {
        if (ReadOnly) return;
        text = Sanitize(text);
        var r = NormalizeEditRange(range ?? MarkedRange ?? Selection);
        // Starting a composition pushes its undo step and sets _lastEdit; later updates leave _lastEdit to the commit.
        if (MarkedRange is null) PushUndo(EditKind.Other);
        Replace(r, text);
        MarkedRange = text.Length > 0 ? new Utf16Range(r.Start, r.Start + text.Length) : null;
        if (newSelectedRange is { } sel)
        {
            _anchor = r.Start + ScalarStart(text, Math.Clamp(sel.Start, 0, text.Length));
            _head = r.Start + ScalarStart(text, Math.Clamp(sel.End, 0, text.Length));
        }
        else _anchor = _head = r.Start + text.Length;
    }

    /// <summary>Commits the marked text as-is (with <see cref="MaxLength"/>, only the whole graphemes of it that fit).</summary>
    public void UnmarkText()
    {
        if (MarkedRange is { } mr && _maxLength is { } max && _text.Length > max)
        {
            // Over the limit, less than all of the (never empty) marked text fits.
            int end = mr.Start + FitText(_text.Substring(mr.Start, mr.Length), max - (_text.Length - mr.Length)).Length, removed = mr.End - end;
            Replace(new Utf16Range(end, mr.End), "");
            _anchor = _anchor >= mr.End ? _anchor - removed : Math.Min(_anchor, end);
            _head = _head >= mr.End ? _head - removed : Math.Min(_head, end);
        }
        MarkedRange = null;
    }

    /// <summary>Deletes the selection, or the grapheme before the caret.</summary>
    /// <returns>True when text was deleted; false at the start of the text or while <see cref="ReadOnly"/> is set.</returns>
    public bool Backspace()
    {
        if (_anchor != _head) return DeleteRange(Selection, EditKind.Deleting);
        return DeleteRange(new Utf16Range(PrevBoundary(_head), _head), EditKind.Deleting); // empty at the start
    }

    /// <summary>Deletes the selection, or the grapheme after the caret.</summary>
    /// <returns>True when text was deleted; false at the end of the text or while <see cref="ReadOnly"/> is set.</returns>
    public bool DeleteForward()
    {
        if (_anchor != _head) return DeleteRange(Selection, EditKind.Deleting);
        return DeleteRange(new Utf16Range(_head, NextBoundary(_head)), EditKind.Deleting); // empty at the end
    }

    /// <summary>alt-backspace: deletes to the previous word start (or the selection).</summary>
    /// <returns>True when text was deleted; false when there was nothing before the caret or while <see cref="ReadOnly"/>
    /// is set.</returns>
    public bool BackspaceWord()
    {
        if (_anchor != _head) return DeleteRange(Selection, EditKind.Other);
        return DeleteRange(new Utf16Range(PrevWordBoundary(_head), _head), EditKind.Other);
    }

    /// <summary>ctrl-delete (Windows/Linux), alt-delete (macOS): deletes to the next word end (or the selection).</summary>
    /// <returns>True when text was deleted; false when there was nothing after the caret or while <see cref="ReadOnly"/>
    /// is set.</returns>
    public bool DeleteWordForward()
    {
        if (_anchor != _head) return DeleteRange(Selection, EditKind.Other);
        return DeleteRange(new Utf16Range(_head, NextWordBoundary(_head)), EditKind.Other);
    }

    /// <summary>cmd-backspace: deletes to the start of the line (or the selection). In a multi-line field (<see cref="SingleLine"/>
    /// false) that is the caret's line; at a line start it joins the line with the previous one.</summary>
    /// <returns>True when text was deleted; false at the start of the text or while <see cref="ReadOnly"/> is set.</returns>
    public bool BackspaceToStart()
    {
        if (_anchor != _head) return DeleteRange(Selection, EditKind.Other);
        int start = SingleLine ? 0 : LineStart(_head);
        if (start == _head) start = PrevBoundary(_head); // stays 0 at the start: nothing to delete
        return DeleteRange(new Utf16Range(start, _head), EditKind.Other);
    }

    bool DeleteRange(Utf16Range r, EditKind kind)
    {
        if (r.IsEmpty || ReadOnly) return false;
        PushUndo(kind);
        Replace(r, "");
        _anchor = _head = r.Start;
        MarkedRange = null;
        return true;
    }

    /// <summary>Returns the selected text and removes it (cut). Null when the selection is empty.</summary>
    /// <returns>The removed text; null when the selection is empty or <see cref="ReadOnly"/> is set (then nothing is
    /// removed).</returns>
    public string? Cut()
    {
        if (_anchor == _head || ReadOnly) return null;
        var t = SelectedText;
        DeleteRange(Selection, EditKind.Other);
        return t;
    }

    /// <summary>Restores the previous undo step. Returns false when there is none.</summary>
    /// <returns>True when a step was restored; false when there is none or <see cref="ReadOnly"/> is set.</returns>
    public bool Undo()
    {
        if (_undo.Count == 0 || ReadOnly) return false;
        _redo.Add(new Snapshot(_text, _anchor, _head));
        var s = _undo[^1]; _undo.RemoveAt(_undo.Count - 1);
        CaretUpstream = false;
        (_text, _anchor, _head) = (s.Text, s.Anchor, s.Head);
        MarkedRange = null; _lastEdit = EditKind.None;
        return true;
    }

    /// <summary>Re-applies the last undone step. Returns false when there is none.</summary>
    /// <returns>True when a step was re-applied; false when there is none or <see cref="ReadOnly"/> is set.</returns>
    public bool Redo()
    {
        if (_redo.Count == 0 || ReadOnly) return false;
        // Only Undo fills the redo stack and any edit after it empties it, so marked text and _lastEdit are already cleared.
        _undo.Add(new Snapshot(_text, _anchor, _head));
        var s = _redo[^1]; _redo.RemoveAt(_redo.Count - 1);
        CaretUpstream = false;
        (_text, _anchor, _head) = (s.Text, s.Anchor, s.Head);
        return true;
    }
}
