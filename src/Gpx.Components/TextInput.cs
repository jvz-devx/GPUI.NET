// Single-line text field (behavior modeled on GPUI's examples/input.rs and the editor's single-line mode;
// clean-room). Text is UTF-16; caret movement and deletion are grapheme-aware (TextEditModel). IME composition goes through
// IEntityInputHandler, so the platform's input method (marked text, candidate window, dead keys, emoji palette) drives it.
// Secure (password) mode: masked display, no copy/cut, value kept out of the accessibility tree; editing and IME unchanged.
using System.Globalization;

namespace Gpx.Components;

/// <summary>Actions of <see cref="TextInput"/>, bound in the <c>TextInput</c> key context (see <see cref="TextInput.DefaultBindings"/>).
/// Their names are <c>text_input::Backspace</c> etc., so keymap JSON can rebind them.</summary>
public interface ITextInputAction : IAction
{
    string IAction.Name => "text_input::" + GetType().Name;
}

/// <summary>Delete the selection or the grapheme before the caret.</summary>
public sealed record Backspace : ITextInputAction;
/// <summary>Delete the selection or the grapheme after the caret.</summary>
public sealed record Delete : ITextInputAction;
/// <summary>Delete to the previous word start (alt/ctrl-backspace).</summary>
public sealed record DeleteWordLeft : ITextInputAction;
/// <summary>Delete to the next word end (alt/ctrl-delete).</summary>
public sealed record DeleteWordRight : ITextInputAction;
/// <summary>Delete to the start of the line (cmd-backspace).</summary>
public sealed record DeleteToLineStart : ITextInputAction;
/// <summary>Move the caret one grapheme left.</summary>
public sealed record Left : ITextInputAction;
/// <summary>Move the caret one grapheme right.</summary>
public sealed record Right : ITextInputAction;
/// <summary>Extend the selection one grapheme left.</summary>
public sealed record SelectLeft : ITextInputAction;
/// <summary>Extend the selection one grapheme right.</summary>
public sealed record SelectRight : ITextInputAction;
/// <summary>Move to the previous word start.</summary>
public sealed record WordLeft : ITextInputAction;
/// <summary>Move to the next word end.</summary>
public sealed record WordRight : ITextInputAction;
/// <summary>Extend the selection to the previous word start.</summary>
public sealed record SelectWordLeft : ITextInputAction;
/// <summary>Extend the selection to the next word end.</summary>
public sealed record SelectWordRight : ITextInputAction;
/// <summary>Move to the start of the text.</summary>
public sealed record Home : ITextInputAction;
/// <summary>Move to the end of the text.</summary>
public sealed record End : ITextInputAction;
/// <summary>Extend the selection to the start.</summary>
public sealed record SelectToHome : ITextInputAction;
/// <summary>Extend the selection to the end.</summary>
public sealed record SelectToEnd : ITextInputAction;
/// <summary>Select all text.</summary>
public sealed record SelectAll : ITextInputAction;
/// <summary>Copy the selection to the clipboard.</summary>
public sealed record Copy : ITextInputAction;
/// <summary>Cut the selection to the clipboard.</summary>
public sealed record Cut : ITextInputAction;
/// <summary>Paste clipboard text (one undo step).</summary>
public sealed record Paste : ITextInputAction;
/// <summary>Undo the last edit.</summary>
public sealed record Undo : ITextInputAction;
/// <summary>Redo the last undone edit.</summary>
public sealed record Redo : ITextInputAction;
/// <summary>Submit (enter): raises TextInputSubmitted and OnSubmit.</summary>
public sealed record Submit : ITextInputAction;

/// <summary>Emitted by <see cref="TextInput"/> after every change of its text (typing, IME commit, paste, undo...).</summary>
public sealed record TextInputChanged(string Text);
/// <summary>Emitted by <see cref="TextInput"/> when Enter is pressed (the <see cref="Submit"/> action).</summary>
public sealed record TextInputSubmitted(string Text);

/// <summary>
/// A single-line text field view. Create it with <see cref="New"/>, render it as a child (<c>.Child(input)</c>), and listen with
/// <c>cx.Subscribe&lt;TextInput, TextInputChanged&gt;(input, ...)</c> or register callbacks with <see cref="SetOnChange(Action{string, Window, App})"/>/<see cref="SetOnSubmit(Action{string, Window, App})"/>.
/// <code>
/// var name = TextInput.New(cx, placeholder: "Your name");
/// name.Update(cx, (t, c) => t.SetOnSubmit((text, w, app) => Console.WriteLine(text)));
/// </code>
/// Supports grapheme-aware editing, word movement (alt-arrows), selection with shift and the mouse (double click = word,
/// triple click = all), clipboard, undo/redo, IME composition with an underlined marked range, a placeholder, horizontal
/// scrolling that keeps the caret visible, and a blinking caret.
/// </summary>
public sealed class TextInput : IRender<TextInput>, IEntityInputHandler<TextInput>,
    IEventEmitter<TextInputChanged>, IEventEmitter<TextInputSubmitted>
{
    /// <summary>The key context the default bindings use.</summary>
    public const string KeyContextName = "TextInput";

    /// <summary>Caret blink half-period for new inputs; null disables blinking (tests set this for deterministic frames).</summary>
    public static TimeSpan? DefaultBlinkInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>The editing model (text, selection, marked range, undo history). Mutate through the view's methods so events fire.</summary>
    public TextEditModel Model { get; } = new();
    /// <summary>Focus handle of the field. Focus it with <c>input.Read(cx).FocusHandle.Focus(window)</c>.</summary>
    public FocusHandle FocusHandle { get; }
    /// <summary>Text shown in a muted color while the field is empty.</summary>
    public string Placeholder { get; set; } = "";
    /// <summary>
    /// Accessible name of the field (the visible label next to it: "Name"); exported as the node's label, so a screen reader
    /// reads "Name, text field". Null: no label. The field cannot see its surrounding label, so the owner sets this
    /// (<c>Gpx.Kit</c>'s TextField passes its <c>.Label(..)</c>). Set it before the frame renders, or call <c>cx.Notify()</c> on the input.
    /// </summary>
    public string? AccessibleLabel { get; set; }
    /// <summary>Accessible description (help or validation text read after the label, role and value). Null: none.</summary>
    public string? AccessibleDescription { get; set; }
    /// <summary>Reports the field as disabled to assistive technology (AXEnabled = false). Semantic only: keyboard and mouse
    /// handling stay with the owner (remove the focus handle's tab stop and block clicks as Kit's TextField does).</summary>
    public bool AccessibleDisabled { get; set; }
    /// <summary>
    /// Secure (password) entry. The field shows one <see cref="MaskChar"/> per grapheme instead of the text, copy and cut do nothing
    /// (paste still works), word movement and word deletion jump to the start/end (no word boundaries are revealed), double click
    /// selects everything, and the accessibility node is marked with <c>.AriaSecure()</c>: it never carries the value, only its length
    /// and the placeholder. Typing, IME composition (shown masked and underlined), undo and submit work as usual; input methods only
    /// read back their own marked text, everything else reads as mask characters. <see cref="Text"/> still returns the real text to
    /// the app. Set it before the frame renders, or call <c>cx.Notify()</c> on the input.
    /// </summary>
    public bool Secure { get; set; }
    /// <summary>The character a secure field shows per grapheme (U+2022 BULLET).</summary>
    public const char MaskChar = '\u2022';
    /// <summary>Called after every text change (in addition to the <see cref="TextInputChanged"/> event).</summary>
    public Action<string, Window, App>? OnChange { get; set; }
    /// <summary>Called when Enter is pressed (in addition to the <see cref="TextInputSubmitted"/> event).</summary>
    public Action<string, Window, App>? OnSubmit { get; set; }

    /// <summary>Sets the callback invoked after a text change, in addition to the <see cref="TextInputChanged"/> event.</summary>
    public void SetOnChange(Action<string, Window, App> callback) => OnChange = callback;

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void SetOnChange(Func<string, Window, App, ValueTask> callback) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Sets the callback invoked on Enter, in addition to the <see cref="TextInputSubmitted"/> event.</summary>
    public void SetOnSubmit(Action<string, Window, App> callback) => OnSubmit = callback;

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void SetOnSubmit(Func<string, Window, App, ValueTask> callback) => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Caret blink half-period; null = steady caret.</summary>
    public TimeSpan? BlinkInterval { get; set; } = DefaultBlinkInterval;

    /// <summary>The current text.</summary>
    public string Text => Model.Text;

    // Layout of the last frame, used for mouse hit testing and IME geometry.
    internal ShapedLine? LastLine;
    /// <summary>Bounds of the text line in the last frame (window logical px), or null before the first paint.</summary>
    public Bounds? LastBounds { get; internal set; }
    /// <summary>Horizontal scroll of the text in the last frame (≤ 0; negative when the start is scrolled out of view).</summary>
    public float ScrollX { get; internal set; }
    internal float LastLineHeight;
    bool _selecting;
    bool _blinkOn = true;
    int _blinkEpoch;
    bool _focusedLastRender;

    TextInput(FocusHandle focus) { FocusHandle = focus; }

    /// <summary>Creates a text input entity. Binds the default keys (<see cref="DefaultBindings"/>) the first time per app.</summary>
    public static Entity<TextInput> New(App cx, string text = "", string placeholder = "")
    {
        EnsureDefaultBindings(cx);
        return cx.New<TextInput>(c =>
        {
            var t = new TextInput(c.FocusHandle().TabStop(true)) { Placeholder = placeholder };
            t.Model.SetText(text);
            return t;
        });
    }

    /// <summary>
    /// The default bindings for the current OS, all in the <c>TextInput</c> context: <see cref="MacBindings"/> on macOS,
    /// <see cref="WindowsLinuxBindings"/> elsewhere (ctrl-based clipboard, undo, select-all and word movement).
    /// </summary>
    public static IReadOnlyList<KeyBinding> DefaultBindings => OperatingSystem.IsMacOS() ? MacBindings : WindowsLinuxBindings;

    /// <summary>macOS conventions: cmd for clipboard/undo/select-all, alt for words, emacs-style ctrl-a/e/b/f/d.</summary>
    public static IReadOnlyList<KeyBinding> MacBindings { get; } =
    [
        new("backspace", new Backspace(), KeyContextName),
        new("shift-backspace", new Backspace(), KeyContextName),
        new("delete", new Delete(), KeyContextName),
        new("ctrl-d", new Delete(), KeyContextName),
        new("alt-backspace", new DeleteWordLeft(), KeyContextName),
        new("alt-delete", new DeleteWordRight(), KeyContextName),
        new("cmd-backspace", new DeleteToLineStart(), KeyContextName),
        new("left", new Left(), KeyContextName),
        new("right", new Right(), KeyContextName),
        new("ctrl-b", new Left(), KeyContextName),
        new("ctrl-f", new Right(), KeyContextName),
        new("shift-left", new SelectLeft(), KeyContextName),
        new("shift-right", new SelectRight(), KeyContextName),
        new("alt-left", new WordLeft(), KeyContextName),
        new("alt-right", new WordRight(), KeyContextName),
        new("alt-shift-left", new SelectWordLeft(), KeyContextName),
        new("alt-shift-right", new SelectWordRight(), KeyContextName),
        new("cmd-left", new Home(), KeyContextName),
        new("home", new Home(), KeyContextName),
        new("ctrl-a", new Home(), KeyContextName),
        new("up", new Home(), KeyContextName),
        new("cmd-right", new End(), KeyContextName),
        new("end", new End(), KeyContextName),
        new("ctrl-e", new End(), KeyContextName),
        new("down", new End(), KeyContextName),
        new("cmd-shift-left", new SelectToHome(), KeyContextName),
        new("shift-home", new SelectToHome(), KeyContextName),
        new("cmd-shift-right", new SelectToEnd(), KeyContextName),
        new("shift-end", new SelectToEnd(), KeyContextName),
        new("cmd-a", new SelectAll(), KeyContextName),
        new("cmd-c", new Copy(), KeyContextName),
        new("cmd-x", new Cut(), KeyContextName),
        new("cmd-v", new Paste(), KeyContextName),
        new("cmd-z", new Undo(), KeyContextName),
        new("cmd-shift-z", new Redo(), KeyContextName),
        new("enter", new Submit(), KeyContextName),
    ];

    /// <summary>Windows and Linux conventions: ctrl-a/c/x/v/z/y, ctrl-shift-z, ctrl-insert/shift-insert/shift-delete,
    /// ctrl-arrows for words, ctrl-backspace/ctrl-delete for word deletion, home/end for line start/end.</summary>
    public static IReadOnlyList<KeyBinding> WindowsLinuxBindings { get; } =
    [
        new("backspace", new Backspace(), KeyContextName),
        new("shift-backspace", new Backspace(), KeyContextName),
        new("delete", new Delete(), KeyContextName),
        new("ctrl-backspace", new DeleteWordLeft(), KeyContextName),
        new("ctrl-delete", new DeleteWordRight(), KeyContextName),
        new("left", new Left(), KeyContextName),
        new("right", new Right(), KeyContextName),
        new("shift-left", new SelectLeft(), KeyContextName),
        new("shift-right", new SelectRight(), KeyContextName),
        new("ctrl-left", new WordLeft(), KeyContextName),
        new("ctrl-right", new WordRight(), KeyContextName),
        new("ctrl-shift-left", new SelectWordLeft(), KeyContextName),
        new("ctrl-shift-right", new SelectWordRight(), KeyContextName),
        new("home", new Home(), KeyContextName),
        new("up", new Home(), KeyContextName),
        new("end", new End(), KeyContextName),
        new("down", new End(), KeyContextName),
        new("shift-home", new SelectToHome(), KeyContextName),
        new("shift-end", new SelectToEnd(), KeyContextName),
        new("ctrl-a", new SelectAll(), KeyContextName),
        new("ctrl-c", new Copy(), KeyContextName),
        new("ctrl-insert", new Copy(), KeyContextName),
        new("ctrl-x", new Cut(), KeyContextName),
        new("shift-delete", new Cut(), KeyContextName),
        new("ctrl-v", new Paste(), KeyContextName),
        new("shift-insert", new Paste(), KeyContextName),
        new("ctrl-z", new Undo(), KeyContextName),
        new("ctrl-y", new Redo(), KeyContextName),
        new("ctrl-shift-z", new Redo(), KeyContextName),
        new("enter", new Submit(), KeyContextName),
    ];

    /// <summary>Binds <paramref name="bindings"/> (e.g. <see cref="WindowsLinuxBindings"/> to test them on macOS) and marks the
    /// defaults as installed, so <see cref="New"/> does not add the OS defaults on top.</summary>
    public static void UseBindings(App cx, IReadOnlyList<KeyBinding> bindings)
    {
        cx.SetGlobal(new BindingsMarker());
        cx.BindKeys(bindings);
        foreach (var b in bindings)
            if (!cx.ActionRegistry.Contains(b.Action.Name)) cx.ActionRegistry.Register(b.Action);
    }

    sealed class BindingsMarker;

    /// <summary>Adds <see cref="DefaultBindings"/> to the keymap unless this app already has them. Call it at startup yourself
    /// if your own TextInput bindings must take precedence (later bindings win at equal context depth).</summary>
    public static void EnsureDefaultBindings(App cx)
    {
        if (cx.HasGlobal<BindingsMarker>()) return;
        UseBindings(cx, DefaultBindings);
    }

    // ------------------------------------------------------------------------------------------------ public editing API

    /// <summary>Replaces the whole text (caret to the end, history cleared) and emits <see cref="TextInputChanged"/>.</summary>
    public void SetText(string text, Context<TextInput> cx)
    {
        Model.SetText(text);
        cx.Emit(new TextInputChanged(Model.Text));
        cx.Notify();
    }

    void Changed(Window window, Context<TextInput> cx)
    {
        ResetBlink(cx);
        var text = Model.Text;
        cx.Emit(new TextInputChanged(text));
        OnChange?.Invoke(text, window, cx);
        cx.Notify();
    }

    void Moved(Context<TextInput> cx) { ResetBlink(cx); cx.Notify(); }

    void Edit(Func<TextEditModel, bool> f, Window w, Context<TextInput> cx) { if (f(Model)) Changed(w, cx); else Moved(cx); }
    void Move(Action<TextEditModel> f, Context<TextInput> cx) { f(Model); Moved(cx); }

    // ------------------------------------------------------------------------------------------------ secure mode

    /// <summary>The text the field paints (placeholder aside): <see cref="Text"/>, or in <see cref="Secure"/> mode one
    /// <see cref="MaskChar"/> per grapheme.</summary>
    public string DisplayText => Secure ? new string(MaskChar, GraphemeCount(Model.Text)) : Model.Text;

    static int GraphemeCount(string text)
    {
        int n = 0;
        for (int i = 0; i < text.Length; n++)
        {
            int len = StringInfo.GetNextTextElementLength(text, i);
            if (len <= 0) break;
            i += len;
        }
        return n;
    }

    /// <summary>Model offset (UTF-16) to display offset: identical unless secure, where it is the number of whole graphemes before it.</summary>
    internal int ToDisplay(int modelOffset)
    {
        if (!Secure) return modelOffset;
        var text = Model.Text;
        int n = 0, i = 0;
        while (i < modelOffset && i < text.Length)
        {
            int len = StringInfo.GetNextTextElementLength(text, i);
            if (len <= 0 || i + len > modelOffset) break;
            i += len; n++;
        }
        return n;
    }

    /// <summary>Display offset to model offset (UTF-16): the start of the n-th grapheme in secure mode.</summary>
    internal int ToModel(int displayOffset)
    {
        if (!Secure) return displayOffset;
        var text = Model.Text;
        int n = 0, i = 0;
        while (n < displayOffset && i < text.Length)
        {
            int len = StringInfo.GetNextTextElementLength(text, i);
            if (len <= 0) break;
            i += len; n++;
        }
        return i;
    }

    // Word movement/deletion in secure mode goes to the ends instead (word boundaries would reveal where spaces/punctuation are).
    void WordMove(bool left, bool extend, Context<TextInput> cx) => Move(m =>
    {
        if (Secure) { if (left) m.MoveHome(extend); else m.MoveEnd(extend); }
        else if (left) m.MoveWordLeft(extend); else m.MoveWordRight(extend);
    }, cx);

    void WordDelete(bool left, Window w, Context<TextInput> cx) => Edit(m =>
    {
        if (!Secure) return left ? m.BackspaceWord() : m.DeleteWordForward();
        if (left) return m.BackspaceToStart();
        if (!m.Selection.IsEmpty) return m.Backspace();
        if (m.Caret >= m.Text.Length) return false;
        m.MoveEnd(true);
        return m.Backspace();
    }, w, cx);

    // ------------------------------------------------------------------------------------------------ render

    /// <inheritdoc/>
    public IIntoElement Render(Window window, Context<TextInput> cx)
    {
        bool focused = FocusHandle.IsFocused(window);
        if (focused && !_focusedLastRender) ResetBlink(cx);
        _focusedLastRender = focused;
        var self = cx.Entity;
        return Ui.Div()
            .Id(("text-input", (int)cx.EntityId.Value))
            .Role(AccessibilityRole.TextInput).AriaValue(Model.Text).AriaSecure(Secure).AriaPlaceholder(Placeholder)   // secure: core exports the length only
            .AriaLabel(AccessibleLabel!).AriaDescription(AccessibleDescription!).AriaDisabled(AccessibleDisabled)   // null: no label/description
            .KeyContext(KeyContextName)
            .TrackFocus(FocusHandle)
            .CursorText()
            .W(Length.Full)
            .OnAction<Backspace>(cx.Listener<Backspace>((t, _, w, c) => t.Edit(m => m.Backspace(), w, c)))
            .OnAction<Delete>(cx.Listener<Delete>((t, _, w, c) => t.Edit(m => m.DeleteForward(), w, c)))
            .OnAction<DeleteWordLeft>(cx.Listener<DeleteWordLeft>((t, _, w, c) => t.WordDelete(true, w, c)))
            .OnAction<DeleteWordRight>(cx.Listener<DeleteWordRight>((t, _, w, c) => t.WordDelete(false, w, c)))
            .OnAction<DeleteToLineStart>(cx.Listener<DeleteToLineStart>((t, _, w, c) => t.Edit(m => m.BackspaceToStart(), w, c)))
            .OnAction<Left>(cx.Listener<Left>((t, _, w, c) => t.Move(m => m.MoveLeft(false), c)))
            .OnAction<Right>(cx.Listener<Right>((t, _, w, c) => t.Move(m => m.MoveRight(false), c)))
            .OnAction<SelectLeft>(cx.Listener<SelectLeft>((t, _, w, c) => t.Move(m => m.MoveLeft(true), c)))
            .OnAction<SelectRight>(cx.Listener<SelectRight>((t, _, w, c) => t.Move(m => m.MoveRight(true), c)))
            .OnAction<WordLeft>(cx.Listener<WordLeft>((t, _, w, c) => t.WordMove(true, false, c)))
            .OnAction<WordRight>(cx.Listener<WordRight>((t, _, w, c) => t.WordMove(false, false, c)))
            .OnAction<SelectWordLeft>(cx.Listener<SelectWordLeft>((t, _, w, c) => t.WordMove(true, true, c)))
            .OnAction<SelectWordRight>(cx.Listener<SelectWordRight>((t, _, w, c) => t.WordMove(false, true, c)))
            .OnAction<Home>(cx.Listener<Home>((t, _, w, c) => t.Move(m => m.MoveHome(false), c)))
            .OnAction<End>(cx.Listener<End>((t, _, w, c) => t.Move(m => m.MoveEnd(false), c)))
            .OnAction<SelectToHome>(cx.Listener<SelectToHome>((t, _, w, c) => t.Move(m => m.MoveHome(true), c)))
            .OnAction<SelectToEnd>(cx.Listener<SelectToEnd>((t, _, w, c) => t.Move(m => m.MoveEnd(true), c)))
            .OnAction<SelectAll>(cx.Listener<SelectAll>((t, _, w, c) => t.Move(m => m.SelectAll(), c)))
            // Secure fields never put their text on the clipboard (copy and cut are no-ops, as in NSSecureTextField).
            .OnAction<Copy>(cx.Listener<Copy>((t, _, w, c) => { if (!t.Secure && t.Model.SelectedText is { Length: > 0 } s) c.WriteClipboardText(s); }))
            .OnAction<Cut>(cx.Listener<Cut>((t, _, w, c) =>
            {
                if (t.Secure || t.Model.SelectedText is not { Length: > 0 } s) return;
                c.WriteClipboardText(s);
                t.Edit(m => m.Cut() is { Length: > 0 }, w, c);
            }))
            .OnAction<Paste>(cx.Listener<Paste>((t, _, w, c) => { if (c.ReadClipboardText() is { } s) t.Edit(m => m.Paste(s), w, c); }))
            .OnAction<Undo>(cx.Listener<Undo>((t, _, w, c) => t.Edit(m => m.Undo(), w, c)))
            .OnAction<Redo>(cx.Listener<Redo>((t, _, w, c) => t.Edit(m => m.Redo(), w, c)))
            .OnAction<Submit>(cx.Listener<Submit>((t, _, w, c) =>
            {
                var text = t.Model.Text;
                c.Emit(new TextInputSubmitted(text));
                t.OnSubmit?.Invoke(text, w, c);
            }))
            .OnMouseDown(MouseButton.Left, cx.Listener<MouseDownEvent>((t, e, w, c) => t.MouseDown(e, w, c)))
            .OnAnyMouseMove(cx.Listener<MouseMoveEvent>((t, e, w, c) => t.MouseDrag(e, c)))
            .OnAnyMouseUp(cx.Listener<MouseUpEvent>((t, e, w, c) => t._selecting = false))
            .Child(new TextInputElement(self));
    }

    // ------------------------------------------------------------------------------------------------ mouse

    int IndexForPosition(Point p)
    {
        if (LastLine is not { } line || LastBounds is not { } b) return Model.Caret;
        if (Model.Text.Length == 0) return 0;
        return Math.Clamp(ToModel(line.ClosestIndexForX(p.X - b.Left - ScrollX)), 0, Model.Text.Length);
    }

    void MouseDown(MouseDownEvent e, Window window, Context<TextInput> cx)
    {
        FocusHandle.Focus(window);
        int ix = IndexForPosition(e.Position);
        switch (e.ClickCount)
        {
            case 2 when Secure: Model.SelectAll(); break;
            case 2: { var r = Model.WordRangeAt(ix); Model.SetSelection(r.Start, r.End); break; }
            case >= 3: Model.SelectAll(); break;
            default: Model.MoveTo(ix, e.Modifiers.Shift); break;
        }
        _selecting = e.ClickCount == 1;
        Moved(cx);
    }

    void MouseDrag(MouseMoveEvent e, Context<TextInput> cx)
    {
        if (!_selecting) return;
        if (e.PressedButton != MouseButton.Left) { _selecting = false; return; }
        Model.MoveTo(IndexForPosition(e.Position), true);
        Moved(cx);
    }

    // ------------------------------------------------------------------------------------------------ caret blink

    internal bool CaretVisible => _blinkOn;

    void ResetBlink(Context<TextInput> cx)
    {
        _blinkOn = true;
        int epoch = ++_blinkEpoch;
        if (BlinkInterval is { } interval) ScheduleBlink(cx, epoch, interval);
    }

    void ScheduleBlink(Context<TextInput> cx, int epoch, TimeSpan interval)
    {
        cx.Spawn(async (weak, app) =>
        {
            await Task.Delay(interval);
            weak.TryUpdate(app, (t, c) =>
            {
                if (t._blinkEpoch != epoch || !t._focusedLastRender) return;
                t._blinkOn = !t._blinkOn;
                c.Notify();
                t.ScheduleBlink(c, epoch, interval);
            });
        });
    }

    // ------------------------------------------------------------------------------------------------ IME (IEntityInputHandler)

    /// <summary>True in <see cref="Secure"/> mode: the input recorder redacts the text sent here and the platform may protect the keyboard
    /// (macOS secure event input). (The element's .AriaSecure() gives the core the same answer.)</summary>
    public bool IsSecure(Window window, Context<TextInput> cx) => Secure;

    /// <inheritdoc/>
    public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, Context<TextInput> cx)
    {
        int len = Model.Text.Length;
        int s = Math.Clamp(range.Start, 0, len), e = Math.Clamp(range.End, s, len);
        adjustedRange = new Utf16Range(s, e);
        if (!Secure) return Model.Text[s..e];
        // Secure: an input method gets its own marked (composing) text back, everything else as mask characters of the same UTF-16
        // length, so its ranges stay valid without revealing the committed secret.
        var chars = new char[e - s];
        var marked = Model.MarkedRange;
        for (int i = s; i < e; i++)
            chars[i - s] = marked is { } mr && i >= mr.Start && i < mr.End ? Model.Text[i] : MaskChar;
        return new string(chars);
    }

    /// <inheritdoc/>
    public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput, Window window, Context<TextInput> cx)
        => new Utf16Selection(Model.Selection, Model.SelectionReversed);

    /// <inheritdoc/>
    public Utf16Range? MarkedTextRange(Window window, Context<TextInput> cx) => Model.MarkedRange;

    /// <inheritdoc/>
    public void UnmarkText(Window window, Context<TextInput> cx) { Model.UnmarkText(); cx.Notify(); }

    /// <inheritdoc/>
    public void ReplaceTextInRange(Utf16Range? range, string text, Window window, Context<TextInput> cx)
    {
        bool hadMarked = Model.MarkedRange is not null;
        if (Model.ReplaceTextInRange(range, text) || hadMarked) Changed(window, cx);
    }

    void IEntityInputHandler<TextInput>.CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval, Window window, Context<TextInput> cx)
    {
        if (Model.CommitComposition(replacementRange, text, followsPreeditRemoval)) Changed(window, cx);
    }

    /// <inheritdoc/>
    public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, Context<TextInput> cx)
    {
        Model.ReplaceAndMarkTextInRange(range, newText, newSelectedRange);
        Changed(window, cx);
    }

    /// <inheritdoc/>
    public Bounds? BoundsForRange(Utf16Range range, Bounds elementBounds, Window window, Context<TextInput> cx)
    {
        if (LastLine is not { } line) return null;
        var b = LastBounds ?? elementBounds;
        int len = Model.Text.Length;
        int s = Math.Clamp(range.Start, 0, len), e = Math.Clamp(range.End, s, len);
        float x0 = len == 0 ? 0 : line.XForIndex(ToDisplay(s)), x1 = len == 0 ? 0 : line.XForIndex(ToDisplay(e));
        float lh = LastLineHeight > 0 ? LastLineHeight : b.Height;
        return new Bounds(b.Left + ScrollX + x0, b.Top + (b.Height - lh) / 2, x1 - x0, lh);
    }

    /// <inheritdoc/>
    public int? CharacterIndexForPoint(Point point, Window window, Context<TextInput> cx)
    {
        if (LastLine is null || LastBounds is not { } b || !b.Contains(point)) return null;
        return IndexForPosition(point);
    }
}

/// <summary>Paints a <see cref="TextInput"/>'s line: selection, text with the marked range underlined, caret; registers the
/// IME handler while focused.</summary>
internal sealed class TextInputElement(Entity<TextInput> input) : Element<bool, TextInputElement.Frame>
{
    internal sealed class Frame
    {
        public ShapedLine Line = null!;
        public float LineHeight;
        public Bounds? Selection;
        public Bounds? Caret;
        public bool Placeholder;
    }

    public override (LayoutId LayoutId, bool State) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        float lh = window.TextStyle().LineHeightPx(window.RemSize);
        var style = new Style { Width = Length.Full, Height = Length.Px(lh) };
        return (window.RequestLayout(style, [], cx), true);
    }

    public override Frame Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
    {
        var t = input.Read(cx);
        var m = t.Model;
        var ts = window.TextStyle();
        float rem = window.RemSize, fontSize = ts.FontSizePx(rem), lh = ts.LineHeightPx(rem);
        bool placeholder = m.Text.Length == 0;
        string display = placeholder ? t.Placeholder : t.DisplayText;   // secure: one mask character per grapheme
        var baseRun = ts.ToRun(display.Length);
        var runs = new List<TextRun>();
        if (placeholder) runs.Add(baseRun with { Color = baseRun.Color with { A = baseRun.Color.A * 0.45f } });
        else if (m.MarkedRange is { } mr0 && new Utf16Range(t.ToDisplay(mr0.Start), t.ToDisplay(mr0.End)) is var mr && mr.End <= display.Length && mr.Length > 0)
        {
            if (mr.Start > 0) runs.Add(baseRun with { Length = mr.Start });
            runs.Add(baseRun with { Length = mr.Length, Underline = new UnderlineStyle(1, baseRun.Color) });
            if (mr.End < display.Length) runs.Add(baseRun with { Length = display.Length - mr.End });
        }
        else runs.Add(baseRun);
        var line = window.TextSystem.ShapeLine(display, fontSize, runs);

        float caretX = placeholder ? 0 : line.XForIndex(t.ToDisplay(m.Caret));
        const float CaretWidth = 1.5f;
        float avail = MathF.Max(0, bounds.Width - CaretWidth);
        float scroll = t.ScrollX;
        if (caretX + scroll > avail) scroll = avail - caretX;
        if (caretX + scroll < 0) scroll = -caretX;
        float minScroll = MathF.Min(0, avail - (placeholder ? 0 : line.Width));
        scroll = Math.Clamp(scroll, minScroll, 0);
        t.ScrollX = scroll; t.LastLine = placeholder ? window.TextSystem.ShapeLine("", fontSize, [baseRun with { Length = 0 }]) : line;
        t.LastBounds = bounds; t.LastLineHeight = lh;

        float top = bounds.Top + (bounds.Height - lh) / 2;
        var frame = new Frame { Line = line, LineHeight = lh, Placeholder = placeholder };
        if (!placeholder && !m.Selection.IsEmpty)
        {
            float x0 = line.XForIndex(t.ToDisplay(m.Selection.Start)), x1 = line.XForIndex(t.ToDisplay(m.Selection.End));
            frame.Selection = new Bounds(bounds.Left + scroll + x0, top, x1 - x0, lh);
        }
        frame.Caret = new Bounds(bounds.Left + scroll + caretX, top, CaretWidth, lh);
        return frame;
    }

    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref Frame frame, Window window, App cx)
    {
        var t = input.Read(cx);
        bool focused = t.FocusHandle.IsFocused(window);
        if (focused) window.HandleInput(t.FocusHandle, new ElementInputHandler<TextInput>(input, bounds), cx);
        var f = frame;
        var color = window.TextStyle().Color;
        window.WithContentMask(bounds, () =>
        {
            if (f.Selection is { } sel)
                window.PaintQuad(new PaintQuad(sel, Corners.Zero, focused ? new Rgba(0.2f, 0.5f, 1f, 0.35f) : new Rgba(0.5f, 0.5f, 0.5f, 0.25f), Edges.Zero, Rgba.Transparent));
            float x = bounds.Left + (f.Placeholder ? 0 : t.ScrollX);
            f.Line.Paint(new Point(x, bounds.Top + (bounds.Height - f.LineHeight) / 2), f.LineHeight, window, cx);
            if (focused && t.CaretVisible && f.Selection is null && f.Caret is { } caret)
                window.PaintQuad(new PaintQuad(caret, Corners.Zero, color, Edges.Zero, Rgba.Transparent));
        });
    }
}
