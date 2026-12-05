// Owner: agent C. Text input / IME bridge (GPUI: InputHandler, EntityInputHandler, ElementInputHandler, PlatformInputHandler
// in gpui/src/input.rs and platform.rs). All ranges are UTF-16 code-unit offsets. Clean-room implementation.
namespace Gpx;

/// <summary>
/// Element-side text input handler registered each frame with <c>window.HandleInput(focusHandle, handler, cx)</c>
/// (GPUI: InputHandler). Usually you implement <see cref="IEntityInputHandler{TSelf}"/> on a view and pass
/// <c>new ElementInputHandler&lt;V&gt;(view, bounds)</c>.
/// </summary>
public interface IElementInputHandler
{
    Utf16Selection? SelectedTextRange(bool ignoreDisabledInput, Window window, App cx);
    Utf16Range? MarkedTextRange(Window window, App cx);
    string? TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, App cx);
    void ReplaceTextInRange(Utf16Range? replacementRange, string text, Window window, App cx);
    void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, App cx);
    void UnmarkText(Window window, App cx);
    Bounds? BoundsForRange(Utf16Range range, Window window, App cx);
    int? CharacterIndexForPoint(Point point, Window window, App cx);
    bool AcceptsTextInput(Window window, App cx);
}

/// <summary>
/// Implemented by views that edit text (GPUI: EntityInputHandler). Ranges are UTF-16 offsets into the view's document;
/// bounds are window logical pixels. <c>elementBounds</c> is the bounds passed to <see cref="ElementInputHandler{V}"/>.
/// </summary>
public interface IEntityInputHandler<TSelf> where TSelf : class
{
    string? TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, Context<TSelf> cx);
    Utf16Selection? SelectedTextRange(bool ignoreDisabledInput, Window window, Context<TSelf> cx);
    Utf16Range? MarkedTextRange(Window window, Context<TSelf> cx);
    void UnmarkText(Window window, Context<TSelf> cx);
    void ReplaceTextInRange(Utf16Range? range, string text, Window window, Context<TSelf> cx);
    void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, Context<TSelf> cx);
    Bounds? BoundsForRange(Utf16Range range, Bounds elementBounds, Window window, Context<TSelf> cx);
    int? CharacterIndexForPoint(Point point, Window window, Context<TSelf> cx);
    bool AcceptsTextInput(Window window, Context<TSelf> cx) => true;
}

/// <summary>Adapts a view implementing <see cref="IEntityInputHandler{TSelf}"/> to <see cref="IElementInputHandler"/>
/// (GPUI: ElementInputHandler). Each call runs inside <c>view.Update</c>.</summary>
public sealed class ElementInputHandler<V>(Entity<V> view, Bounds elementBounds) : IElementInputHandler
    where V : class, IEntityInputHandler<V>
{
    public Bounds ElementBounds => elementBounds;

    public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput, Window window, App cx)
        => view.Update(cx, (v, c) => v.SelectedTextRange(ignoreDisabledInput, window, c));
    public Utf16Range? MarkedTextRange(Window window, App cx) => view.Update(cx, (v, c) => v.MarkedTextRange(window, c));
    public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, App cx)
    {
        var (text, adj) = view.Update(cx, (v, c) => { var t = v.TextForRange(range, out var a, window, c); return (t, a); });
        adjustedRange = adj;
        return text;
    }
    public void ReplaceTextInRange(Utf16Range? replacementRange, string text, Window window, App cx)
        => view.Update(cx, (v, c) => v.ReplaceTextInRange(replacementRange, text, window, c));
    public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, App cx)
        => view.Update(cx, (v, c) => v.ReplaceAndMarkTextInRange(range, newText, newSelectedRange, window, c));
    public void UnmarkText(Window window, App cx) => view.Update(cx, (v, c) => v.UnmarkText(window, c));
    public Bounds? BoundsForRange(Utf16Range range, Window window, App cx)
        => view.Update(cx, (v, c) => v.BoundsForRange(range, elementBounds, window, c));
    public int? CharacterIndexForPoint(Point point, Window window, App cx)
        => view.Update(cx, (v, c) => v.CharacterIndexForPoint(point, window, c));
    public bool AcceptsTextInput(Window window, App cx) => view.Update(cx, (v, c) => v.AcceptsTextInput(window, c));
}

/// <summary>The object handed to IPlatformWindow.SetInputHandler: forwards platform IME calls to the element handler with the
/// window and app (GPUI: PlatformInputHandler). Exceptions are caught so they never cross into native code.</summary>
internal sealed class PlatformInputHandler(Window window, IElementInputHandler handler, App cx) : IPlatformInputHandler
{
    public IElementInputHandler Handler => handler;

    T Guard<T>(Func<T> f, T fallback)
    {
        try { return f(); }
        catch (Exception e) { Console.Error.WriteLine($"[gpx] input handler error: {e}"); return fallback; }
    }
    void Guard(Action f)
    {
        try { f(); }
        catch (Exception e) { Console.Error.WriteLine($"[gpx] input handler error: {e}"); }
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
        => Guard(() => { window.RecordTextInput(text, marked: false); handler.ReplaceTextInRange(replacementRange, text, window, cx); });
    public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange)
        => Guard(() => { window.RecordTextInput(newText, marked: true); handler.ReplaceAndMarkTextInRange(range, newText, newSelectedRange, window, cx); });
    public void UnmarkText() => Guard(() => { window.RecordUnmark(); handler.UnmarkText(window, cx); });
    public Bounds? BoundsForRange(Utf16Range range) => Guard(() => handler.BoundsForRange(range, window, cx), null);
    public int? CharacterIndexForPoint(Point point) => Guard(() => handler.CharacterIndexForPoint(point, window, cx), null);
    public bool AcceptsTextInput => Guard(() => handler.AcceptsTextInput(window, cx), false);
}
