// Text input / IME bridge (GPUI: InputHandler, EntityInputHandler, ElementInputHandler, PlatformInputHandler
// in gpui/src/input.rs and platform.rs). All ranges are UTF-16 code-unit offsets.
namespace Gpx;

/// <summary>
/// Element-side text input handler registered each frame with <c>window.HandleInput(focusHandle, handler, cx)</c>
/// (GPUI: InputHandler). Usually you implement <see cref="IEntityInputHandler{TSelf}"/> on a view and pass
/// <c>new ElementInputHandler&lt;V&gt;(view, bounds)</c>.
/// </summary>
public interface IElementInputHandler
{
    /// <summary>The selected range (or caret) in UTF-16 offsets, or null when the element has no selection. ignoreDisabledInput: report it even when input is disabled.</summary>
    Utf16Selection? SelectedTextRange(bool ignoreDisabledInput, Window window, App cx);
    /// <summary>The IME composition (marked text) range, or null when nothing is being composed.</summary>
    Utf16Range? MarkedTextRange(Window window, App cx);
    /// <summary>Text in range; adjustedRange receives the range actually returned (clamped to the document and grapheme boundaries).</summary>
    string? TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, App cx);
    /// <summary>Replaces replacementRange (null: the marked range, else the selection) with text and ends any composition (typing, IME commit, paste).</summary>
    void ReplaceTextInRange(Utf16Range? replacementRange, string text, Window window, App cx);
    /// <inheritdoc cref="IPlatformInputHandler.CommitComposition"/>
    void CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval, Window window, App cx)
        => ReplaceTextInRange(replacementRange, text, window, cx);
    /// <summary>Replaces range (null: marked range or selection) with newText and marks it as IME composition; newSelectedRange is relative to newText.</summary>
    void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, App cx);
    /// <summary>Ends the IME composition, keeping the marked text as normal text.</summary>
    void UnmarkText(Window window, App cx);
    /// <summary>Window-space bounds of range, used to place the IME candidate window; null if unknown.</summary>
    Bounds? BoundsForRange(Utf16Range range, Window window, App cx);
    /// <summary>UTF-16 offset of the character under point (window logical px), or null when the point is outside the text.</summary>
    int? CharacterIndexForPoint(Point point, Window window, App cx);
    /// <summary>Whether the element currently accepts text (false for read-only fields); the platform then skips IME.</summary>
    bool AcceptsTextInput(Window window, App cx);
    /// <summary>Whether the element is a secure (password) field (default false). Text sent to it is never recorded verbatim, and
    /// the platform may protect the keyboard (macOS secure event input). An element marked <c>.AriaSecure()</c> that tracks the
    /// focus handle counts as secure without this.</summary>
    bool IsSecure(Window window, App cx) => false;
}

/// <summary>
/// Implemented by views that edit text (GPUI: EntityInputHandler). Ranges are UTF-16 offsets into the view's document;
/// bounds are window logical pixels. <c>elementBounds</c> is the bounds passed to <see cref="ElementInputHandler{V}"/>.
/// </summary>
public interface IEntityInputHandler<TSelf> where TSelf : class
{
    /// <summary>Text in range; adjustedRange receives the range actually returned.</summary>
    string? TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, Context<TSelf> cx);
    /// <summary>The selection (or caret) in UTF-16 offsets, or null.</summary>
    Utf16Selection? SelectedTextRange(bool ignoreDisabledInput, Window window, Context<TSelf> cx);
    /// <summary>The IME composition range, or null.</summary>
    Utf16Range? MarkedTextRange(Window window, Context<TSelf> cx);
    /// <summary>Ends the IME composition, keeping its text.</summary>
    void UnmarkText(Window window, Context<TSelf> cx);
    /// <summary>Replaces range (null: marked range, else the selection) with text and ends any composition.</summary>
    void ReplaceTextInRange(Utf16Range? range, string text, Window window, Context<TSelf> cx);
    /// <inheritdoc cref="IPlatformInputHandler.CommitComposition"/>
    void CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval, Window window, Context<TSelf> cx)
        => ReplaceTextInRange(replacementRange, text, window, cx);
    /// <summary>Replaces range with newText and marks it as IME composition; newSelectedRange is relative to newText.</summary>
    void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, Context<TSelf> cx);
    /// <summary>Window-space bounds of range (elementBounds is the bounds given to ElementInputHandler) for the IME candidate window.</summary>
    Bounds? BoundsForRange(Utf16Range range, Bounds elementBounds, Window window, Context<TSelf> cx);
    /// <summary>UTF-16 offset of the character under point (window logical px), or null.</summary>
    int? CharacterIndexForPoint(Point point, Window window, Context<TSelf> cx);
    /// <summary>Whether the view accepts text input now (default true).</summary>
    bool AcceptsTextInput(Window window, Context<TSelf> cx) => true;
    /// <summary>Whether the view is a secure (password) field now (default false; see <see cref="IElementInputHandler.IsSecure"/>).</summary>
    bool IsSecure(Window window, Context<TSelf> cx) => false;
}

/// <summary>Adapts a view implementing <see cref="IEntityInputHandler{TSelf}"/> to <see cref="IElementInputHandler"/>
/// (GPUI: ElementInputHandler). Each call runs inside <c>view.Update</c>.</summary>
/// <typeparam name="V">The view's state type.</typeparam>
/// <param name="view">The view that receives the input calls.</param>
/// <param name="elementBounds">The input element's bounds in window coordinates (logical px), passed to
/// <see cref="IEntityInputHandler{TSelf}.BoundsForRange"/>.</param>
public sealed class ElementInputHandler<V>(Entity<V> view, Bounds elementBounds) : IElementInputHandler
    where V : class, IEntityInputHandler<V>
{
    /// <summary>Forwards to the view inside view.Update.</summary>
    public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput, Window window, App cx)
        => view.Update(cx, (v, c) => v.SelectedTextRange(ignoreDisabledInput, window, c));
    /// <summary>Forwards to the view inside view.Update.</summary>
    public Utf16Range? MarkedTextRange(Window window, App cx) => view.Update(cx, (v, c) => v.MarkedTextRange(window, c));
    /// <summary>Forwards to the view inside view.Update.</summary>
    public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, App cx)
    {
        var (text, adj) = view.Update(cx, (v, c) => { var t = v.TextForRange(range, out var a, window, c); return (t, a); });
        adjustedRange = adj;
        return text;
    }
    /// <summary>Forwards to the view inside view.Update.</summary>
    public void ReplaceTextInRange(Utf16Range? replacementRange, string text, Window window, App cx)
        => view.Update(cx, (v, c) => v.ReplaceTextInRange(replacementRange, text, window, c));
    void IElementInputHandler.CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval, Window window, App cx)
        => view.Update(cx, (v, c) => v.CommitComposition(replacementRange, text, followsPreeditRemoval, window, c));
    /// <summary>Forwards to the view inside view.Update.</summary>
    public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, App cx)
        => view.Update(cx, (v, c) => v.ReplaceAndMarkTextInRange(range, newText, newSelectedRange, window, c));
    /// <summary>Forwards to the view inside view.Update.</summary>
    public void UnmarkText(Window window, App cx) => view.Update(cx, (v, c) => v.UnmarkText(window, c));
    /// <summary>Forwards to the view inside view.Update, adding the element bounds.</summary>
    public Bounds? BoundsForRange(Utf16Range range, Window window, App cx)
        => view.Update(cx, (v, c) => v.BoundsForRange(range, elementBounds, window, c));
    /// <summary>Forwards to the view inside view.Update.</summary>
    public int? CharacterIndexForPoint(Point point, Window window, App cx)
        => view.Update(cx, (v, c) => v.CharacterIndexForPoint(point, window, c));
    /// <summary>Forwards to the view inside view.Update.</summary>
    public bool AcceptsTextInput(Window window, App cx) => view.Update(cx, (v, c) => v.AcceptsTextInput(window, c));
    /// <summary>Forwards to the view inside view.Update.</summary>
    public bool IsSecure(Window window, App cx) => view.Update(cx, (v, c) => v.IsSecure(window, c));
}

/// <summary>The object handed to IPlatformWindow.SetInputHandler: forwards platform IME calls to the element handler with the
/// window and app (GPUI: PlatformInputHandler). Exceptions are caught so they never cross into native code.</summary>
internal sealed class PlatformInputHandler(Window window, IElementInputHandler handler, App cx, FocusHandle focus) : IPlatformInputHandler
{
    readonly long _focusGeneration = window.FocusGeneration;

    public IElementInputHandler Handler => handler;
    internal bool IsCurrentFocus => window.FocusGeneration == _focusGeneration;
    internal (Window Window, FocusId Focus, long Generation) FocusIdentity => (window, focus.Id, _focusGeneration);

    /// <summary>The element handler's own answer (no window lookup).</summary>
    internal bool HandlerIsSecure => Guard(() => handler.IsSecure(window, cx), false);

    /// <summary>Secure when the handler says so or the element tracking its focus handle is marked .AriaSecure().</summary>
    public bool IsSecure => window.IsSecureFocusId(focus.Id) || HandlerIsSecure;

    T Guard<T>(Func<T> f, T fallback)
    {
        try { return f(); }
        catch (Exception e) { CallbackDiagnostics.Report("gpx", "input-handler", e); return fallback; }
    }
    void Guard(Action f)
    {
        try { f(); }
        catch (Exception e) { CallbackDiagnostics.Report("gpx", "input-handler", e); }
    }

    public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => Guard(() => handler.SelectedTextRange(ignoreDisabledInput, window, cx), null);
    public Utf16Range? MarkedTextRange() => Guard(() => handler.MarkedTextRange(window, cx), null);
    public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange)
    {
        Utf16Range adj = range;
        var t = Guard(() => handler.TextForRange(range, out adj, window, cx), null);
        adjustedRange = adj;
        return t;
    }
    public void ReplaceTextInRange(Utf16Range? replacementRange, string text)
        => Guard(() => { window.RecordTextInput(text, marked: false, IsSecure); handler.ReplaceTextInRange(replacementRange, text, window, cx); });
    void IPlatformInputHandler.CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval)
        => Guard(() => { window.RecordTextInput(text, marked: false, IsSecure); handler.CommitComposition(replacementRange, text, followsPreeditRemoval, window, cx); });
    public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange)
        => Guard(() => { window.RecordTextInput(newText, marked: true, IsSecure); handler.ReplaceAndMarkTextInRange(range, newText, newSelectedRange, window, cx); });
    public void UnmarkText() => Guard(() => { window.RecordUnmark(); handler.UnmarkText(window, cx); });
    public Bounds? BoundsForRange(Utf16Range range) => Guard(() => handler.BoundsForRange(range, window, cx), null);
    public int? CharacterIndexForPoint(Point point) => Guard(() => handler.CharacterIndexForPoint(point, window, cx), null);
    public bool AcceptsTextInput => Guard(() => handler.AcceptsTextInput(window, cx), false);
}
