// Text field (behavior modeled on GPUI's examples/input.rs and the editor's single-line mode), single-line by default.
// Text is UTF-16; caret movement and deletion are grapheme-aware (TextEditModel). IME composition goes through
// IEntityInputHandler, so the platform's input method (marked text, candidate window, dead keys, emoji palette) drives it.
// Secure (password) mode: masked display, no copy/cut, value kept out of the accessibility tree; editing and IME unchanged.
// MultiLine: LF-separated lines, painted by TextInputMultiLineElement; with SoftWrap they wrap at the field's width into visual
// rows (TextWrapLayout). The single-line path is unchanged.
// ReadOnly and MaxLength live in TextEditModel.
using System.Collections.Immutable;
using System.Globalization;
using static Gpx.Components.TextInputActions;

namespace Gpx.Components;

/// <summary>Actions of <see cref="TextInput"/>, bound in the <c>TextInput</c> key context (see <see cref="TextInputActions.DefaultBindings"/>).
/// Their names are <c>input::Backspace</c> etc., so keymap JSON can rebind them.</summary>
public interface ITextInputAction : IAction
{
    string IAction.Name => "input::" + GetType().Name;
}

/// <summary>
/// <see cref="TextInput"/>'s actions and their default bindings. The actions are nested here so that <c>using Gpx.Components;</c>
/// does not put names such as <c>Copy</c>, <c>Undo</c> or <c>Delete</c> into scope next to an app's own actions.
/// </summary>
public static class TextInputActions
{
    /// <summary>The key context the default bindings use (set by <see cref="TextInput"/> on its element).</summary>
    public const string KeyContext = "TextInput";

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
    /// <summary>Submit (enter; cmd-enter or ctrl-enter in a multi-line field): raises TextInputSubmitted and the SetOnSubmit callback.</summary>
    public sealed record Submit : ITextInputAction;
    /// <summary>Multi-line: move the caret one line up, keeping its x (from the first line: to the start).</summary>
    public sealed record Up : ITextInputAction;
    /// <summary>Multi-line: move the caret one line down, keeping its x (from the last line: to the end).</summary>
    public sealed record Down : ITextInputAction;
    /// <summary>Multi-line: extend the selection one line up.</summary>
    public sealed record SelectUp : ITextInputAction;
    /// <summary>Multi-line: extend the selection one line down.</summary>
    public sealed record SelectDown : ITextInputAction;
    /// <summary>Multi-line: move to the start of the caret's line.</summary>
    public sealed record LineStart : ITextInputAction;
    /// <summary>Multi-line: move to the end of the caret's line.</summary>
    public sealed record LineEnd : ITextInputAction;
    /// <summary>Multi-line: extend the selection to the start of the caret's line.</summary>
    public sealed record SelectToLineStart : ITextInputAction;
    /// <summary>Multi-line: extend the selection to the end of the caret's line.</summary>
    public sealed record SelectToLineEnd : ITextInputAction;
    /// <summary>Multi-line: insert a line break (enter, shift-enter).</summary>
    public sealed record Newline : ITextInputAction;

    /// <summary>
    /// The key context predicate of the multi-line bindings. A field with <see cref="TextInput.MultiLine"/> set has the context
    /// <c>TextInput multiline</c>, so these bindings, which come after the single-line ones, win there and nowhere else.
    /// </summary>
    public const string MultiLineKeyContext = "TextInput && multiline";

    /// <summary>
    /// The default bindings for the current OS, all in the <c>TextInput</c> context: <see cref="MacBindings"/> on macOS,
    /// <see cref="WindowsLinuxBindings"/> elsewhere (ctrl-based clipboard, undo, select-all and word movement).
    /// </summary>
    public static IReadOnlyList<KeyBinding> DefaultBindings => OperatingSystem.IsMacOS() ? MacBindings : WindowsLinuxBindings;

    /// <summary>macOS conventions: cmd for clipboard/undo/select-all, alt for words, emacs-style ctrl-a/e/b/f/d.</summary>
    public static IReadOnlyList<KeyBinding> MacBindings { get; } =
    [
        new("backspace", new Backspace(), KeyContext),
        new("shift-backspace", new Backspace(), KeyContext),
        new("delete", new Delete(), KeyContext),
        new("ctrl-d", new Delete(), KeyContext),
        new("alt-backspace", new DeleteWordLeft(), KeyContext),
        new("alt-delete", new DeleteWordRight(), KeyContext),
        new("cmd-backspace", new DeleteToLineStart(), KeyContext),
        new("left", new Left(), KeyContext),
        new("right", new Right(), KeyContext),
        new("ctrl-b", new Left(), KeyContext),
        new("ctrl-f", new Right(), KeyContext),
        new("shift-left", new SelectLeft(), KeyContext),
        new("shift-right", new SelectRight(), KeyContext),
        new("alt-left", new WordLeft(), KeyContext),
        new("alt-right", new WordRight(), KeyContext),
        new("alt-shift-left", new SelectWordLeft(), KeyContext),
        new("alt-shift-right", new SelectWordRight(), KeyContext),
        new("cmd-left", new Home(), KeyContext),
        new("home", new Home(), KeyContext),
        new("ctrl-a", new Home(), KeyContext),
        new("up", new Home(), KeyContext),
        new("cmd-right", new End(), KeyContext),
        new("end", new End(), KeyContext),
        new("ctrl-e", new End(), KeyContext),
        new("down", new End(), KeyContext),
        new("cmd-shift-left", new SelectToHome(), KeyContext),
        new("shift-home", new SelectToHome(), KeyContext),
        new("cmd-shift-right", new SelectToEnd(), KeyContext),
        new("shift-end", new SelectToEnd(), KeyContext),
        new("cmd-a", new SelectAll(), KeyContext),
        new("cmd-c", new Copy(), KeyContext),
        new("cmd-x", new Cut(), KeyContext),
        new("cmd-v", new Paste(), KeyContext),
        new("cmd-z", new Undo(), KeyContext),
        new("cmd-shift-z", new Redo(), KeyContext),
        new("enter", new Submit(), KeyContext),
        // Multi-line fields: arrows move between lines, home/end and cmd-left/right stay on the line, cmd-up/down go to the ends,
        // enter inserts a line break and cmd-enter submits.
        new("up", new Up(), MultiLineKeyContext),
        new("down", new Down(), MultiLineKeyContext),
        new("ctrl-p", new Up(), MultiLineKeyContext),
        new("ctrl-n", new Down(), MultiLineKeyContext),
        new("shift-up", new SelectUp(), MultiLineKeyContext),
        new("shift-down", new SelectDown(), MultiLineKeyContext),
        new("home", new LineStart(), MultiLineKeyContext),
        new("cmd-left", new LineStart(), MultiLineKeyContext),
        new("ctrl-a", new LineStart(), MultiLineKeyContext),
        new("end", new LineEnd(), MultiLineKeyContext),
        new("cmd-right", new LineEnd(), MultiLineKeyContext),
        new("ctrl-e", new LineEnd(), MultiLineKeyContext),
        new("shift-home", new SelectToLineStart(), MultiLineKeyContext),
        new("cmd-shift-left", new SelectToLineStart(), MultiLineKeyContext),
        new("shift-end", new SelectToLineEnd(), MultiLineKeyContext),
        new("cmd-shift-right", new SelectToLineEnd(), MultiLineKeyContext),
        new("cmd-up", new Home(), MultiLineKeyContext),
        new("cmd-down", new End(), MultiLineKeyContext),
        new("cmd-shift-up", new SelectToHome(), MultiLineKeyContext),
        new("cmd-shift-down", new SelectToEnd(), MultiLineKeyContext),
        new("enter", new Newline(), MultiLineKeyContext),
        new("shift-enter", new Newline(), MultiLineKeyContext),
        new("cmd-enter", new Submit(), MultiLineKeyContext),
    ];

    /// <summary>Windows and Linux conventions: ctrl-a/c/x/v/z/y, ctrl-shift-z, ctrl-insert/shift-insert/shift-delete,
    /// ctrl-arrows for words, ctrl-backspace/ctrl-delete for word deletion, home/end for line start/end.</summary>
    public static IReadOnlyList<KeyBinding> WindowsLinuxBindings { get; } =
    [
        new("backspace", new Backspace(), KeyContext),
        new("shift-backspace", new Backspace(), KeyContext),
        new("delete", new Delete(), KeyContext),
        new("ctrl-backspace", new DeleteWordLeft(), KeyContext),
        new("ctrl-delete", new DeleteWordRight(), KeyContext),
        new("left", new Left(), KeyContext),
        new("right", new Right(), KeyContext),
        new("shift-left", new SelectLeft(), KeyContext),
        new("shift-right", new SelectRight(), KeyContext),
        new("ctrl-left", new WordLeft(), KeyContext),
        new("ctrl-right", new WordRight(), KeyContext),
        new("ctrl-shift-left", new SelectWordLeft(), KeyContext),
        new("ctrl-shift-right", new SelectWordRight(), KeyContext),
        new("home", new Home(), KeyContext),
        new("up", new Home(), KeyContext),
        new("end", new End(), KeyContext),
        new("down", new End(), KeyContext),
        new("shift-home", new SelectToHome(), KeyContext),
        new("shift-end", new SelectToEnd(), KeyContext),
        new("ctrl-a", new SelectAll(), KeyContext),
        new("ctrl-c", new Copy(), KeyContext),
        new("ctrl-insert", new Copy(), KeyContext),
        new("ctrl-x", new Cut(), KeyContext),
        new("shift-delete", new Cut(), KeyContext),
        new("ctrl-v", new Paste(), KeyContext),
        new("shift-insert", new Paste(), KeyContext),
        new("ctrl-z", new Undo(), KeyContext),
        new("ctrl-y", new Redo(), KeyContext),
        new("ctrl-shift-z", new Redo(), KeyContext),
        new("enter", new Submit(), KeyContext),
        // Multi-line fields: arrows move between lines, home/end stay on the line, ctrl-home/end go to the ends, enter inserts a
        // line break and ctrl-enter submits.
        new("up", new Up(), MultiLineKeyContext),
        new("down", new Down(), MultiLineKeyContext),
        new("shift-up", new SelectUp(), MultiLineKeyContext),
        new("shift-down", new SelectDown(), MultiLineKeyContext),
        new("home", new LineStart(), MultiLineKeyContext),
        new("end", new LineEnd(), MultiLineKeyContext),
        new("shift-home", new SelectToLineStart(), MultiLineKeyContext),
        new("shift-end", new SelectToLineEnd(), MultiLineKeyContext),
        new("ctrl-home", new Home(), MultiLineKeyContext),
        new("ctrl-end", new End(), MultiLineKeyContext),
        new("ctrl-shift-home", new SelectToHome(), MultiLineKeyContext),
        new("ctrl-shift-end", new SelectToEnd(), MultiLineKeyContext),
        new("enter", new Newline(), MultiLineKeyContext),
        new("shift-enter", new Newline(), MultiLineKeyContext),
        new("ctrl-enter", new Submit(), MultiLineKeyContext),
    ];

    /// <summary>Always binds <paramref name="bindings"/> (e.g. <see cref="WindowsLinuxBindings"/> to test them on macOS) and marks the
    /// defaults as installed, so <see cref="EnsureBindings"/> and <see cref="TextInput.New"/> do not add the OS defaults on top.</summary>
    public static void UseBindings(App cx, IReadOnlyList<KeyBinding> bindings)
    {
        cx.SetGlobal(new BindingsMarker());
        cx.BindKeys(bindings);
        foreach (var b in bindings)
            if (!cx.ActionRegistry.Contains(b.Action.Name)) cx.ActionRegistry.Register(b.Action);
    }

    sealed class BindingsMarker;

    /// <summary>Adds <see cref="DefaultBindings"/> to the keymap once per app (<see cref="TextInput.New"/> calls it). Call it at
    /// startup yourself if your own TextInput bindings must take precedence (later bindings win at equal context depth).</summary>
    public static void EnsureBindings(App cx)
    {
        if (cx.HasGlobal<BindingsMarker>()) return;
        UseBindings(cx, DefaultBindings);
    }
}

/// <summary>Emitted by <see cref="TextInput"/> after every change of its text (typing, IME commit, paste, undo...).</summary>
/// <param name="Text">The full text after the change.</param>
public sealed record TextInputChanged(string Text);
/// <summary>Emitted by <see cref="TextInput"/> on the <see cref="TextInputActions.Submit"/> action (Enter; cmd-enter or ctrl-enter
/// in a multi-line field).</summary>
/// <param name="Text">The full text when the field was submitted.</param>
public sealed record TextInputSubmitted(string Text);

/// <summary>
/// A text field view, single-line unless <see cref="MultiLine"/> is set. Create it with <see cref="New"/>, render it as a child (<c>.Child(input)</c>), and listen with
/// <c>cx.Subscribe&lt;TextInput, TextInputChanged&gt;(input, ...)</c> or register callbacks with <see cref="SetOnChange(Action{string, Window, App})"/>/<see cref="SetOnSubmit(Action{string, Window, App})"/>.
/// <code>
/// var name = TextInput.New(cx, placeholder: "Your name");
/// name.Update(cx, (t, c) => t.SetOnSubmit((text, w, app) => Console.WriteLine(text)));
/// </code>
/// Supports grapheme-aware editing, word movement (alt-arrows), selection with shift and the mouse (double click = word,
/// triple click = all), clipboard, undo/redo, IME composition with an underlined marked range, a placeholder, horizontal
/// scrolling that keeps the caret visible, and a blinking caret. <see cref="ReadOnly"/>, <see cref="MaxLength"/>,
/// <see cref="MultiLine"/> and <see cref="SelectionColor"/> are set like <see cref="Secure"/>:
/// <c>name.Update(cx, (t, c) => { t.MaxLength = 40; t.ReadOnly = locked; })</c>.
/// </summary>
public sealed class TextInput : IRender<TextInput>, IEntityInputHandler<TextInput>,
    IEventEmitter<TextInputChanged>, IEventEmitter<TextInputSubmitted>
{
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

    /// <summary>
    /// Read-only (<see cref="TextEditModel.ReadOnly"/>): the field still takes focus, moves the caret, selects and copies, but typing,
    /// paste, cut, deletion, undo/redo, line breaks and IME composition change nothing. <see cref="SetText"/> still works.
    /// </summary>
    public bool ReadOnly { get => Model.ReadOnly; set => Model.ReadOnly = value; }

    /// <summary>
    /// Maximum length in UTF-16 code units, or null for none (<see cref="TextEditModel.MaxLength"/>): typing, paste and IME commits
    /// insert only the whole graphemes that fit. <see cref="SetText"/> is not clamped.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative value.</exception>
    public int? MaxLength { get => Model.MaxLength; set => Model.MaxLength = value; }

    /// <summary>
    /// Multi-line entry: line breaks are kept (CRLF and CR become LF), enter and shift-enter insert one, cmd-enter (macOS) or
    /// ctrl-enter submits, up/down move between lines keeping the caret's x, home/end (and cmd-left/right) stay on the line, and
    /// cmd-up/down (ctrl-home/end) go to the start and end. The field is one line-height per line tall; lines do not wrap and long
    /// ones scroll horizontally. A <see cref="Secure"/> field keeps the single-line layout and keys. Turning it off does not remove
    /// line breaks already in the text. Set it before the frame renders, or call <c>cx.Notify()</c> on the input.
    /// </summary>
    public bool MultiLine { get => !Model.SingleLine; set => Model.SingleLine = !value; }

    /// <summary>
    /// Soft wrap for a <see cref="MultiLine"/> field (default off): lines longer than the field wrap at word boundaries (a
    /// word longer than the field breaks between characters) and the field grows a line height per visual row instead of
    /// scrolling sideways. Up/down move by visual row keeping the caret's x, home/end go to the row's start and end (on a
    /// wrapped row, end stops before the space the row breaks at, or before the last character of a word broken in the
    /// middle), and clicks, selection and IME bounds follow the rows. Deleting to the line start (cmd-backspace) still
    /// deletes to the start of the LF-separated line. No effect on a single-line or <see cref="Secure"/> field.
    /// </summary>
    public bool SoftWrap { get; set; }

    /// <summary>
    /// Fill of the selection while the field is focused. Null (the default): the active theme's accent at 35 % alpha, or with the
    /// built-in light accent (and without a theme) the field's classic blue, RGBA (0.2, 0.5, 1, 0.35). An unfocused selection is
    /// always neutral gray.
    /// </summary>
    public Rgba? SelectionColor { get; set; }

    internal static readonly Rgba DefaultSelectionColor = new(0.2f, 0.5f, 1f, 0.35f);
    internal static readonly Rgba InactiveSelectionColor = new(0.5f, 0.5f, 0.5f, 0.25f);

    /// <summary>The focused selection fill: <see cref="SelectionColor"/>, else the theme accent, else the classic blue.</summary>
    internal Rgba FocusedSelectionColor(App cx)
    {
        if (SelectionColor is { } color) return color;
        var accent = global::Gpx.Styling.ThemeExtensions.Theme(cx).Colors.Accent;
        return accent == global::Gpx.Styling.Theme.Light.Colors.Accent ? DefaultSelectionColor : accent with { A = accent.A * DefaultSelectionColor.A };
    }

    // The multi-line layout and keys apply (a secure field stays on one line).
    internal bool MultiLineLayout => MultiLine && !Secure;
    // Soft-wrapped rows apply (multi-line layout with SoftWrap).
    internal bool WrapLayout => MultiLineLayout && SoftWrap;
    const string MultiLineContext = TextInputActions.KeyContext + " multiline";
    Action<string, Window, App>? _onChange;
    Action<string, Window, App>? _onSubmit;

    /// <summary>Sets the callback invoked after a text change, in addition to the <see cref="TextInputChanged"/> event.</summary>
    /// <remarks>It runs for edits made in the field (typing, deletion, paste, cut, undo/redo, IME), after the event is
    /// emitted. <see cref="SetText"/> emits the event but does not call it.</remarks>
    /// <param name="callback">Receives the new text, the window and the app, on the UI thread. A later call replaces
    /// it.</param>
    public void SetOnChange(Action<string, Window, App> callback) => _onChange = callback;

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void SetOnChange(Func<string, Window, App, ValueTask> callback) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Sets the callback invoked on Enter, in addition to the <see cref="TextInputSubmitted"/> event.</summary>
    /// <remarks>In a <see cref="MultiLine"/> field Enter inserts a line break, and cmd-enter (macOS) or ctrl-enter submits
    /// instead.</remarks>
    /// <param name="callback">Receives the current text, the window and the app, on the UI thread, after the event is
    /// emitted. A later call replaces it.</param>
    public void SetOnSubmit(Action<string, Window, App> callback) => _onSubmit = callback;

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void SetOnSubmit(Func<string, Window, App, ValueTask> callback) => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Caret blink half-period; null = steady caret.</summary>
    public TimeSpan? BlinkInterval { get; set; } = DefaultBlinkInterval;

    /// <summary>The current text.</summary>
    public string Text => Model.Text;

    // Layout of the last frame, used for mouse hit testing and IME geometry.
    internal TextInputLine? LastLine;
    internal readonly TextInputShaper Shaper = new();
    // Bounds of the text line in the last frame (window logical px), or null before the first paint.
    internal Bounds? LastBounds { get; set; }
    // Horizontal scroll of the text in the last frame (≤ 0; negative when the start is scrolled out of view).
    internal float ScrollX { get; set; }
    internal float LastLineHeight;
    // Multi-line layout of the last frame: one shaped line per LF-separated line and the UTF-16 offset it starts at.
    internal ShapedLine[]? LastLines;
    internal int[]? LastLineStarts;
    // Soft-wrapped rows of the last frame (null without SoftWrap, and while the placeholder shows).
    internal TextWrapLayout? LastWrap;
    // Model text of the last frame; it differs from Text between an edit and the next frame.
    internal string? LastText;
    // Font size and base run of the last frame: up/down shape the lines they cross with them, and IME bounds the unpainted text.
    float _lineFontSize;
    TextRun _lineRun;
    // Caret x that up/down keep across lines of different lengths; any other move or edit clears it.
    float? _goalX;
    bool _selecting;
    bool _blinkOn = true;
    int _blinkEpoch;
    bool _focusedLastRender;

    TextInput(FocusHandle focus) { FocusHandle = focus; }

    /// <summary>Creates a text input entity. Binds the default keys (<see cref="TextInputActions.DefaultBindings"/>) the first time per app.</summary>
    /// <remarks>The keys are not bound when <see cref="TextInputActions.UseBindings"/> ran first. Called on a
    /// <see cref="Context{T}"/>, the new entity is owned by that entity, as with <see cref="App.New{T}(Func{Context{T}, T})"/>.</remarks>
    /// <param name="cx">The app (or a context, which then owns the input).</param>
    /// <param name="text">The initial text. A new input is single-line, so line breaks in it become spaces.</param>
    /// <param name="placeholder">Text shown while the input is empty.</param>
    /// <returns>The new input entity; it is a tab stop.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or after the app started quitting.</exception>
    public static Entity<TextInput> New(App cx, string text = "", string placeholder = "")
    {
        TextInputActions.EnsureBindings(cx);
        return cx.New<TextInput>(c =>
        {
            var t = new TextInput(c.FocusHandle().TabStop(true)) { Placeholder = placeholder };
            t.Model.SetText(text);
            return t;
        });
    }

    /// <summary>Replaces the whole text (caret to the end, history cleared) and emits <see cref="TextInputChanged"/>.</summary>
    /// <remarks>The <see cref="SetOnChange(Action{string, Window, App})"/> callback is not called. The text is not clamped to <see cref="MaxLength"/>,
    /// <see cref="ReadOnly"/> does not block it, and the view is notified.</remarks>
    /// <param name="text">The new text; in a single-line input line breaks become spaces.</param>
    /// <param name="cx">The input's context (from <c>input.Update(app, (t, c) =&gt; t.SetText("...", c))</c>).</param>
    public void SetText(string text, Context<TextInput> cx)
    {
        Model.SetText(text);
        cx.Emit(new TextInputChanged(Model.Text));
        cx.Notify();
    }

    void Changed(Window window, Context<TextInput> cx)
    {
        _goalX = null;
        ResetBlink(cx);
        var text = Model.Text;
        cx.Emit(new TextInputChanged(text));
        _onChange?.Invoke(text, window, cx);
        cx.Notify();
    }

    void Moved(Context<TextInput> cx) { _goalX = null; ResetBlink(cx); cx.Notify(); }

    void Edit(Func<TextEditModel, bool> f, Window w, Context<TextInput> cx) { if (f(Model)) Changed(w, cx); else Moved(cx); }
    void Move(Action<TextEditModel> f, Context<TextInput> cx) { f(Model); Moved(cx); }

    // The text the field paints (placeholder aside): Text, or in Secure mode one MaskChar per grapheme.
    internal string DisplayText => Secure ? new string(MaskChar, GraphemeCount(Model.Text)) : Model.Text;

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

    /// <inheritdoc/>
    public IIntoElement Render(Window window, Context<TextInput> cx)
    {
        bool focused = FocusHandle.IsFocused(window);
        if (focused && !_focusedLastRender) ResetBlink(cx);
        _focusedLastRender = focused;
        var self = cx.Entity;
        bool multiLine = MultiLineLayout;
        var root = Ui.Div()
            .Id(("text-input", (int)cx.EntityId.Value))
            .Role(AccessibilityRole.TextInput).AriaValue(Model.Text).AriaSecure(Secure).AriaPlaceholder(Placeholder)   // secure: core exports the length only
            .AriaLabel(AccessibleLabel!).AriaDescription(AccessibleDescription!).AriaDisabled(AccessibleDisabled)   // null: no label/description
            .KeyContext(multiLine ? MultiLineContext : TextInputActions.KeyContext)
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
            // Secure fields never put their text on the clipboard (copy and cut are no-ops, as in NSSecureTextField). Read-only fields
            // copy but do not cut or paste.
            .OnAction<Copy>(cx.Listener<Copy>((t, _, w, c) => { if (!t.Secure && t.Model.SelectedText is { Length: > 0 } s) c.WriteClipboardText(s); }))
            .OnAction<Cut>(cx.Listener<Cut>((t, _, w, c) =>
            {
                if (t.Secure || t.ReadOnly || t.Model.SelectedText is not { Length: > 0 } s) return;
                c.WriteClipboardText(s);
                t.Edit(m => m.Cut() is { Length: > 0 }, w, c);
            }))
            .OnAction<Paste>(cx.Listener<Paste>((t, _, w, c) => { if (!t.ReadOnly && c.ReadClipboardText() is { } s) t.Edit(m => m.Paste(s), w, c); }))
            .OnAction<Undo>(cx.Listener<Undo>((t, _, w, c) => t.Edit(m => m.Undo(), w, c)))
            .OnAction<Redo>(cx.Listener<Redo>((t, _, w, c) => t.Edit(m => m.Redo(), w, c)))
            .OnAction<Submit>(cx.Listener<Submit>((t, _, w, c) =>
            {
                var text = t.Model.Text;
                c.Emit(new TextInputSubmitted(text));
                t._onSubmit?.Invoke(text, w, c);
            }))
            .OnMouseDown(MouseButton.Left, cx.Listener<MouseDownEvent>((t, e, w, c) => t.MouseDown(e, w, c)))
            .OnAnyMouseMove(cx.Listener<MouseMoveEvent>((t, e, w, c) => t.MouseDrag(e, c)))
            .OnAnyMouseUp(cx.Listener<MouseUpEvent>((t, e, w, c) => t._selecting = false));
        if (!multiLine) return root.Child(new TextInputElement(self));
        WireMultiLine(root, cx);
        return root.Child(new TextInputMultiLineElement(self));
    }

    // Multi-line actions; a single-line field registers none of them.
    static void WireMultiLine(Div root, Context<TextInput> cx) => root
        .OnAction<Up>(cx.Listener<Up>((t, _, w, c) => t.VerticalMove(-1, false, w, c)))
        .OnAction<Down>(cx.Listener<Down>((t, _, w, c) => t.VerticalMove(1, false, w, c)))
        .OnAction<SelectUp>(cx.Listener<SelectUp>((t, _, w, c) => t.VerticalMove(-1, true, w, c)))
        .OnAction<SelectDown>(cx.Listener<SelectDown>((t, _, w, c) => t.VerticalMove(1, true, w, c)))
        .OnAction<LineStart>(cx.Listener<LineStart>((t, _, w, c) => t.RowMove(false, false, w, c)))
        .OnAction<LineEnd>(cx.Listener<LineEnd>((t, _, w, c) => t.RowMove(true, false, w, c)))
        .OnAction<SelectToLineStart>(cx.Listener<SelectToLineStart>((t, _, w, c) => t.RowMove(false, true, w, c)))
        .OnAction<SelectToLineEnd>(cx.Listener<SelectToLineEnd>((t, _, w, c) => t.RowMove(true, true, w, c)))
        .OnAction<Newline>(cx.Listener<Newline>((t, _, w, c) => t.Edit(m => m.Insert("\n"), w, c)));

    /// <summary>Index of the line that contains offset: the last line start at or before it.</summary>
    internal static int LineOf(int[] starts, int offset)
    {
        int lo = 0, hi = starts.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (starts[mid] <= offset) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    /// <summary>Width of the painted caret (logical px).</summary>
    internal const float CaretWidth = 1.5f;

    /// <summary>Horizontal scroll (≤ 0) that keeps the caret inside a field of the given width, changing scroll as little as
    /// possible and never scrolling past the end of content of contentWidth.</summary>
    internal static float ScrollToCaret(float scroll, float caretX, float width, float contentWidth)
    {
        float avail = MathF.Max(0, width - CaretWidth);
        if (caretX + scroll > avail) scroll = avail - caretX;
        if (caretX + scroll < 0) scroll = -caretX;
        return Math.Clamp(scroll, MathF.Min(0, avail - contentWidth), 0);
    }

    /// <summary>Runs for text of length characters with [start, end) underlined (the IME's marked range); start &lt; end.</summary>
    internal static void AddMarkedRuns(List<TextRun> runs, TextRun baseRun, int start, int end, int length)
    {
        if (start > 0) runs.Add(baseRun with { Length = start });
        runs.Add(baseRun with { Length = end - start, Underline = new UnderlineStyle(1, baseRun.Color) });
        if (end < length) runs.Add(baseRun with { Length = length - end });
    }

    internal void SetLineStyle(float fontSize, TextRun run) { _lineFontSize = fontSize; _lineRun = run; }

    // The model's text [start, end) shaped like the last frame, or null before the first one.
    ShapedLine? ShapeModelLine(Window window, int start, int end)
    {
        if (!(_lineFontSize > 0)) return null;
        string text = Model.Text.Substring(start, end - start);
        return window.TextSystem.ShapeLine(text, _lineFontSize, [_lineRun with { Length = text.Length }]);
    }

    // Soft-wrapped rows of the current text: the last frame's, or, between an edit and the next frame, the current text wrapped
    // at the last frame's width. Null before the first wrapped frame.
    TextWrapLayout? CurrentWrap(Window window)
    {
        if (LastWrap is not { } last) return null;
        if (last.Text == Model.Text || !(_lineFontSize > 0)) return last;
        return TextWrapLayout.Build(window.TextSystem, Model.Text, _lineFontSize, _lineRun, Model.MarkedRange, last.WrapWidth, last.LineHeight, last);
    }

    // Home/end: the visual row's start or end with soft wrap, else the LF-separated line's.
    void RowMove(bool end, bool extend, Window window, Context<TextInput> cx)
    {
        if (WrapLayout && CurrentWrap(window) is { } wrap)
        {
            int row = wrap.RowOf(Model.Caret, Model.CaretUpstream);
            var (target, upstream) = end ? wrap.RowEnd(row) : (wrap.RowStart(row), false);
            Model.MoveTo(target, extend);
            Model.CaretUpstream = upstream;
            Moved(cx);
        }
        else if (end) Move(m => m.MoveLineEnd(extend), cx);
        else Move(m => m.MoveLineStart(extend), cx);
    }

    // Up/down by visual row: the closest index at the kept x on the row above or below; from the first row up goes to the
    // start, from the last row down to the end.
    bool WrappedVerticalMove(int dir, bool extend, Window window, Context<TextInput> cx)
    {
        if (!WrapLayout || CurrentWrap(window) is not { } wrap) return false;
        var m = Model;
        var sel = m.Selection;
        int from = !extend && !sel.IsEmpty ? (dir < 0 ? sel.Start : sel.End) : m.Caret;
        int row = wrap.RowOf(from, from == m.Caret && m.CaretUpstream);
        float x = _goalX ?? wrap.XInRow(row, from);
        int next = row + dir;
        var (target, upstream) = next < 0 ? (0, false) : next >= wrap.Rows.Length ? (m.Text.Length, false) : wrap.IndexInRowWithEnd(next, x);
        m.MoveTo(target, extend);
        m.CaretUpstream = upstream;
        Moved(cx);
        _goalX = x;
        return true;
    }

    // Up/down: from the caret (or, collapsing, the selection's start/end) to the closest offset at the same x on the next line. From
    // the first line up goes to the start, from the last line down to the end. The x carries over consecutive up/down presses.
    void VerticalMove(int dir, bool extend, Window window, Context<TextInput> cx)
    {
        if (WrappedVerticalMove(dir, extend, window, cx)) return;
        var m = Model;
        var sel = m.Selection;
        int from = !extend && !sel.IsEmpty ? (dir < 0 ? sel.Start : sel.End) : m.Caret;
        int ls = m.LineStart(from), le = m.LineEnd(from);
        var line = ShapeModelLine(window, ls, le);
        float x = _goalX ?? (line is null ? from - ls : line.XForIndex(from - ls));
        int target;
        if (dir < 0 ? ls == 0 : le >= m.Text.Length) target = dir < 0 ? 0 : m.Text.Length;
        else
        {
            int ns = dir < 0 ? m.LineStart(ls - 1) : le + 1, ne = dir < 0 ? ls - 1 : m.LineEnd(le + 1);
            var next = ShapeModelLine(window, ns, ne);
            int col = next is null ? (int)MathF.Round(x) : next.ClosestIndexForX(x);
            target = ns + Math.Clamp(col, 0, ne - ns);
        }
        m.MoveTo(target, extend);
        Moved(cx);
        if (line is not null) _goalX = x;
    }

    int IndexForPosition(Point p, out bool upstream)
    {
        upstream = false;
        if (WrapLayout && LastWrap is { } wrapped && LastBounds is { } wb)
        {
            if (Model.Text.Length == 0) return 0;
            var hit = wrapped.IndexAt(new Point(p.X - wb.Left, p.Y - wb.Top));
            upstream = hit.Upstream && wrapped.Text == Model.Text;
            return Math.Clamp(hit.Index, 0, Model.Text.Length);
        }
        if (MultiLineLayout)
        {
            if (LastLines is not { Length: > 0 } lines || LastLineStarts is not { } starts || LastBounds is not { } mb) return Model.Caret;
            if (Model.Text.Length == 0) return 0;
            float lh = LastLineHeight > 0 ? LastLineHeight : mb.Height;
            int li = lh > 0 ? Math.Clamp((int)MathF.Floor((p.Y - mb.Top) / lh), 0, Math.Min(lines.Length, starts.Length) - 1) : 0;
            return Math.Clamp(starts[li] + lines[li].ClosestIndexForX(p.X - mb.Left - ScrollX), 0, Model.Text.Length);
        }
        if (LastLine is not { } line || LastBounds is not { } b) return Model.Caret;
        if (Model.Text.Length == 0) return 0;
        return Math.Clamp(ToModel(line.ClosestIndexForX(p.X - b.Left - ScrollX)), 0, Model.Text.Length);
    }

    void MouseDown(MouseDownEvent e, Window window, Context<TextInput> cx)
    {
        FocusHandle.Focus(window);
        int ix = IndexForPosition(e.Position, out bool upstream);
        switch (e.ClickCount)
        {
            case 2 when Secure: Model.SelectAll(); break;
            case 2: { var r = Model.WordRangeAt(ix); Model.SetSelection(r.Start, r.End); break; }
            case >= 3: Model.SelectAll(); break;
            default: Model.MoveTo(ix, e.Modifiers.Shift); break;
        }
        _selecting = e.ClickCount == 1;
        if (_selecting) Model.CaretUpstream = upstream;
        Moved(cx);
    }

    void MouseDrag(MouseMoveEvent e, Context<TextInput> cx)
    {
        if (!_selecting) return;
        if (e.PressedButton != MouseButton.Left) { _selecting = false; return; }
        Model.MoveTo(IndexForPosition(e.Position, out bool upstream), true);
        Model.CaretUpstream = upstream;
        Moved(cx);
    }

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

    // True in Secure mode: the input recorder redacts the text sent here and the platform may protect the keyboard
    // (macOS secure event input). (The element's .AriaSecure() gives the core the same answer.)
    bool IEntityInputHandler<TextInput>.IsSecure(Window window, Context<TextInput> cx) => Secure;

    string? IEntityInputHandler<TextInput>.TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, Context<TextInput> cx)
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

    Utf16Selection? IEntityInputHandler<TextInput>.SelectedTextRange(bool ignoreDisabledInput, Window window, Context<TextInput> cx)
        => new Utf16Selection(Model.Selection, Model.SelectionReversed);

    Utf16Range? IEntityInputHandler<TextInput>.MarkedTextRange(Window window, Context<TextInput> cx) => Model.MarkedRange;

    void IEntityInputHandler<TextInput>.UnmarkText(Window window, Context<TextInput> cx)
    {
        var before = Model.Text;
        Model.UnmarkText();   // with MaxLength it may trim marked text that does not fit
        if (!ReferenceEquals(before, Model.Text)) Changed(window, cx); else cx.Notify();
    }

    // Read-only fields ignore the input method's edits (the model would refuse them too; this also keeps Changed from firing).
    void IEntityInputHandler<TextInput>.ReplaceTextInRange(Utf16Range? range, string text, Window window, Context<TextInput> cx)
    {
        if (ReadOnly) return;
        bool hadMarked = Model.MarkedRange is not null;
        if (Model.ReplaceTextInRange(range, text) || hadMarked) Changed(window, cx);
    }

    void IEntityInputHandler<TextInput>.CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval, Window window, Context<TextInput> cx)
    {
        if (ReadOnly) return;
        if (Model.CommitComposition(replacementRange, text, followsPreeditRemoval)) Changed(window, cx);
    }

    void IEntityInputHandler<TextInput>.ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, Context<TextInput> cx)
    {
        if (ReadOnly) return;
        Model.ReplaceAndMarkTextInRange(range, newText, newSelectedRange);
        Changed(window, cx);
    }

    Bounds? IEntityInputHandler<TextInput>.BoundsForRange(Utf16Range range, Bounds elementBounds, Window window, Context<TextInput> cx)
    {
        if (WrapLayout && CurrentWrap(window) is { } wrap) return WrappedBoundsForRange(wrap, range, elementBounds);
        if (MultiLineLayout) return MultiLineBoundsForRange(range, elementBounds, window);
        if (LastLine is not { } painted) return null;
        var b = LastBounds ?? elementBounds;
        int len = Model.Text.Length;
        int s = Math.Clamp(range.Start, 0, len), e = Math.Clamp(range.End, s, len);
        // Between an edit and the next frame the painted line shows older text (Windows asks right after the edit): measure the
        // current text, through the field's shaper so a long line reshapes only the chunks the edit touched. The scroll stays the
        // last frame's.
        var line = painted;
        if (Model.Text != LastText && _lineFontSize > 0)
        {
            string display = DisplayText;
            line = Shaper.Shape(window.TextSystem, display, _lineFontSize, [_lineRun with { Length = display.Length }]);
        }
        float x0 = len == 0 ? 0 : line.XForIndex(ToDisplay(s)), x1 = len == 0 ? 0 : line.XForIndex(ToDisplay(e));
        float lh = LastLineHeight > 0 ? LastLineHeight : b.Height;
        return new Bounds(b.Left + ScrollX + x0, b.Top + (b.Height - lh) / 2, x1 - x0, lh);
    }

    // Multi-line: the range on the line where it starts (to that line's end when it runs past it), in the last frame's layout, or,
    // between an edit and the next frame, in the current text's lines shaped like the last frame.
    Bounds? MultiLineBoundsForRange(Utf16Range range, Bounds elementBounds, Window window)
    {
        if (LastLines is not { Length: > 0 } lines || LastLineStarts is not { } starts || starts.Length != lines.Length) return null;
        var b = LastBounds ?? elementBounds;
        var text = Model.Text;
        int len = text.Length;
        int s = Math.Clamp(range.Start, 0, len), e = Math.Clamp(range.End, s, len);
        int li, ls;
        ShapedLine line;
        if (text != LastText && ShapeModelLine(window, ls = Model.LineStart(s), Model.LineEnd(s)) is { } current)
        {
            line = current;
            li = text.AsSpan(0, ls).Count('\n');
        }
        else
        {
            li = LineOf(starts, s);
            line = lines[li];
            ls = starts[li];
        }
        int le = ls + line.Length;
        float x0 = len == 0 ? 0 : line.XForIndex(Math.Clamp(s - ls, 0, line.Length));
        float x1 = len == 0 ? 0 : e <= le ? line.XForIndex(Math.Clamp(e - ls, 0, line.Length)) : line.Width;
        float lh = LastLineHeight > 0 ? LastLineHeight : b.Height / lines.Length;
        return new Bounds(b.Left + ScrollX + MathF.Min(x0, x1), b.Top + li * lh, MathF.Abs(x1 - x0), lh);
    }

    // Soft wrap: the range on the row where it starts (to that row's end when it runs past it).
    Bounds? WrappedBoundsForRange(TextWrapLayout wrap, Utf16Range range, Bounds elementBounds)
    {
        var b = LastBounds ?? elementBounds;
        int len = Model.Text.Length;
        int s = Math.Clamp(range.Start, 0, len), e = Math.Clamp(range.End, s, len);
        // The caret itself, at the end of a row broken inside a word, is where it is painted.
        int row = wrap.RowOf(s, e == s && s == Model.Caret && Model.CaretUpstream);
        var r = wrap.Rows[row];
        float x0 = wrap.XInRow(row, s), x1 = wrap.XInRow(row, Math.Min(e, r.End));
        if (e > r.End && !r.LastOfParagraph) x1 = wrap.XInRow(row, r.End);
        return new Bounds(b.Left + MathF.Min(x0, x1), b.Top + row * wrap.LineHeight, MathF.Abs(x1 - x0), wrap.LineHeight);
    }

    int? IEntityInputHandler<TextInput>.CharacterIndexForPoint(Point point, Window window, Context<TextInput> cx)
    {
        bool laidOut = WrapLayout && LastWrap is not null || (MultiLineLayout ? LastLines is not null : LastLine is not null);
        if (!laidOut || LastBounds is not { } b || !b.Contains(point)) return null;
        // The point maps through the last frame, which after an edit can put the offset inside a cluster of the current text.
        return Model.SnapToBoundary(IndexForPosition(point, out _));
    }
}

/// <summary>Paints a <see cref="TextInput"/>'s line: selection, text with the marked range underlined, caret; registers the
/// IME handler while focused.</summary>
internal sealed class TextInputElement(Entity<TextInput> input) : Element<bool, TextInputElement.Frame>
{
    internal sealed class Frame
    {
        public TextInputLine Line = null!;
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
            TextInput.AddMarkedRuns(runs, baseRun, mr.Start, mr.End, display.Length);
        else runs.Add(baseRun);
        var line = t.Shaper.Shape(window.TextSystem, display, fontSize, runs);

        float caretX = placeholder ? 0 : line.XForIndex(t.ToDisplay(m.Caret));
        float scroll = TextInput.ScrollToCaret(t.ScrollX, caretX, bounds.Width, placeholder ? 0 : line.Width);
        t.ScrollX = scroll; t.LastLine = placeholder ? t.Shaper.Empty(window.TextSystem.ShapeLine("", fontSize, [baseRun with { Length = 0 }])) : line;
        t.LastBounds = bounds; t.LastLineHeight = lh; t.LastText = m.Text;
        t.SetLineStyle(fontSize, baseRun);

        float top = bounds.Top + (bounds.Height - lh) / 2;
        var frame = new Frame { Line = line, LineHeight = lh, Placeholder = placeholder };
        if (!placeholder && !m.Selection.IsEmpty)
        {
            float x0 = line.XForIndex(t.ToDisplay(m.Selection.Start)), x1 = line.XForIndex(t.ToDisplay(m.Selection.End));
            frame.Selection = new Bounds(bounds.Left + scroll + x0, top, x1 - x0, lh);
        }
        frame.Caret = new Bounds(bounds.Left + scroll + caretX, top, TextInput.CaretWidth, lh);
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
                window.PaintQuad(new PaintQuad(sel, Corners.Zero, focused ? t.FocusedSelectionColor(cx) : TextInput.InactiveSelectionColor, Edges.Zero, Rgba.Transparent));
            float x = bounds.Left + (f.Placeholder ? 0 : t.ScrollX);
            f.Line.Paint(new Point(x, bounds.Top + (bounds.Height - f.LineHeight) / 2), f.LineHeight, window, cx);
            if (focused && t.CaretVisible && f.Selection is null && f.Caret is { } caret)
                window.PaintQuad(new PaintQuad(caret, Corners.Zero, color, Edges.Zero, Rgba.Transparent));
        });
    }
}

/// <summary>
/// Paints a multi-line <see cref="TextInput"/> (<see cref="TextInput.MultiLine"/>): one shaped line per LF-separated line, one line
/// height apart, with a selection rectangle per line, the marked range underlined and the caret on its line. Without
/// <see cref="TextInput.SoftWrap"/> lines do not wrap and the field scrolls horizontally to keep the caret visible; with it, lines
/// wrap at the field's width (less the caret) into rows (<see cref="TextWrapLayout"/>) and the field is one line height per row
/// tall. Registers the IME handler while focused.
/// </summary>
internal sealed class TextInputMultiLineElement(Entity<TextInput> input) : Element<bool, TextInputMultiLineElement.Frame>
{
    internal sealed class Frame
    {
        public ShapedLine[] Lines = [];
        public TextWrapLayout? Wrap;
        public float LineHeight;
        public List<Bounds> Selection = [];
        public Bounds? Caret;
        public bool Placeholder;
    }

    public override (LayoutId LayoutId, bool State) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        float lh = window.TextStyle().LineHeightPx(window.RemSize);
        var t = input.Read(cx);
        var text = t.Model.Text;
        if (t.WrapLayout && text.Length > 0)
        {
            // Height for the width layout gives the field: the rows the text wraps into there.
            var ts = window.TextStyle();
            float fontSize = ts.FontSizePx(window.RemSize);
            var baseRun = ts.ToRun(0);
            var marked = t.Model.MarkedRange;
            var system = window.TextSystem;
            return (window.RequestMeasuredLayout(new Style { Width = Length.Full }, cx, (known, avail, _, _) =>
            {
                float? width = known.Width ?? (avail.Width.IsDefinite ? avail.Width.Value : null);
                if (width is not { } w) return new Size(0, lh * (1 + text.AsSpan().Count('\n')));
                // Kept for prepaint, which wraps at the same width.
                var wrap = t.LastWrap = TextWrapLayout.Build(system, text, fontSize, baseRun, marked, w - TextInput.CaretWidth, lh, t.LastWrap);
                return new Size(w, wrap.Height);
            }), true);
        }
        int lines = text.Length == 0 ? 1 : 1 + text.AsSpan().Count('\n');
        var style = new Style { Width = Length.Full, Height = Length.Px(lh * lines) };
        return (window.RequestLayout(style, [], cx), true);
    }

    public override Frame Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
    {
        var t = input.Read(cx);
        var m = t.Model;
        var ts = window.TextStyle();
        var system = window.TextSystem;
        float rem = window.RemSize, fontSize = ts.FontSizePx(rem), lh = ts.LineHeightPx(rem);
        string text = m.Text;
        bool placeholder = text.Length == 0;
        var baseRun = ts.ToRun(0);
        ShapedLine[] lines;
        int[] starts;
        if (placeholder)
        {
            string p = t.Placeholder;
            lines = [system.ShapeLine(p, fontSize, [baseRun with { Length = p.Length, Color = baseRun.Color with { A = baseRun.Color.A * 0.45f } }])];
            starts = [0];
        }
        else
        {
            int count = 1 + text.AsSpan().Count('\n');
            lines = new ShapedLine[count];
            starts = new int[count];
            var marked = m.MarkedRange;
            for (int i = 0, start = 0; i < count; i++)
            {
                int end = i == count - 1 ? text.Length : text.IndexOf('\n', start);
                starts[i] = start;
                lines[i] = Shape(system, text, start, end, fontSize, baseRun, marked);
                start = end + 1;
            }
        }

        if (!placeholder && t.WrapLayout)
        {
            var wrap = TextWrapLayout.Build(system, text, fontSize, baseRun, m.MarkedRange, bounds.Width - TextInput.CaretWidth, lh, t.LastWrap);
            t.ScrollX = 0;
            t.LastWrap = wrap;
            t.LastLines = lines; t.LastLineStarts = starts;
            t.LastBounds = bounds; t.LastLineHeight = lh; t.LastText = text;
            t.SetLineStyle(fontSize, baseRun);
            var wf = new Frame { Lines = lines, Wrap = wrap, LineHeight = lh };
            var wsel = m.Selection;
            if (!wsel.IsEmpty)
                foreach (var r in wrap.SelectionRects(wsel.Start, wsel.End, fontSize * 0.25f))
                    wf.Selection.Add(new Bounds(bounds.Left + r.Left, bounds.Top + r.Top, r.Width, r.Height));
            var cp = wrap.CaretPosition(m.Caret, m.CaretUpstream);
            wf.Caret = new Bounds(bounds.Left + cp.X, bounds.Top + cp.Y, TextInput.CaretWidth, lh);
            return wf;
        }
        t.LastWrap = null;
        int caretLine = placeholder ? 0 : TextInput.LineOf(starts, m.Caret);
        float caretX = placeholder ? 0 : lines[caretLine].XForIndex(m.Caret - starts[caretLine]);
        float widest = 0;
        if (!placeholder) foreach (var line in lines) widest = MathF.Max(widest, line.Width);
        float scroll = TextInput.ScrollToCaret(t.ScrollX, caretX, bounds.Width, widest);
        t.ScrollX = scroll;
        // While the placeholder shows, hit testing sees one empty line.
        t.LastLines = placeholder ? [system.ShapeLine("", fontSize, [baseRun with { Length = 0 }])] : lines;
        t.LastLineStarts = starts;
        t.LastBounds = bounds; t.LastLineHeight = lh; t.LastText = text;
        t.SetLineStyle(fontSize, baseRun);

        var frame = new Frame { Lines = lines, LineHeight = lh, Placeholder = placeholder };
        var sel = m.Selection;
        if (!placeholder && !sel.IsEmpty)
        {
            // A selected line break shows as a quarter em past the end of its line.
            float breakWidth = fontSize * 0.25f;
            for (int i = TextInput.LineOf(starts, sel.Start); i < lines.Length && starts[i] <= sel.End; i++)
            {
                var line = lines[i];
                int ls = starts[i], le = ls + line.Length;
                float x0 = line.XForIndex(Math.Clamp(sel.Start - ls, 0, line.Length)), x1 = line.XForIndex(Math.Clamp(sel.End - ls, 0, line.Length));
                float left = MathF.Min(x0, x1), right = MathF.Max(x0, x1);
                if (sel.End > le) right = MathF.Max(right, line.Width) + breakWidth;
                if (right > left) frame.Selection.Add(new Bounds(bounds.Left + scroll + left, bounds.Top + i * lh, right - left, lh));
            }
        }
        frame.Caret = new Bounds(bounds.Left + scroll + caretX, bounds.Top + caretLine * lh, TextInput.CaretWidth, lh);
        return frame;
    }

    // Text [start, end) as one line, with the part inside the marked range underlined.
    static ShapedLine Shape(TextSystem system, string text, int start, int end, float fontSize, TextRun baseRun, Utf16Range? marked)
    {
        string s = text.Substring(start, end - start);
        if (marked is { } mr && mr.Start < end && mr.End > start && s.Length > 0)
        {
            var runs = new List<TextRun>(3);
            TextInput.AddMarkedRuns(runs, baseRun, Math.Max(mr.Start, start) - start, Math.Min(mr.End, end) - start, s.Length);
            return system.ShapeLine(s, fontSize, runs);
        }
        return system.ShapeLine(s, fontSize, [baseRun with { Length = s.Length }]);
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
            if (f.Selection.Count > 0)
            {
                var fill = focused ? t.FocusedSelectionColor(cx) : TextInput.InactiveSelectionColor;
                foreach (var sel in f.Selection) window.PaintQuad(new PaintQuad(sel, Corners.Zero, fill, Edges.Zero, Rgba.Transparent));
            }
            var mask = window.ContentMask;
            float x = bounds.Left + (f.Placeholder ? 0 : t.ScrollX);
            if (f.Wrap is { } wrap) wrap.Paint(new Point(bounds.Left, bounds.Top), mask, window, cx);
            else for (int i = 0; i < f.Lines.Length; i++)
            {
                // Rows more than a line height outside the mask paint nothing (the margin covers ink that overhangs its row).
                float y = bounds.Top + i * f.LineHeight;
                if (y + 2 * f.LineHeight < mask.Top) continue;
                if (y - f.LineHeight > mask.Bottom) break;
                f.Lines[i].Paint(new Point(x, y), f.LineHeight, window, cx);
            }
            if (focused && t.CaretVisible && f.Selection.Count == 0 && f.Caret is { } caret)
                window.PaintQuad(new PaintQuad(caret, Corners.Zero, color, Edges.Zero, Rgba.Transparent));
        });
    }
}

/// <summary>
/// The line a <see cref="TextInput"/> paints and hit-tests: one <see cref="ShapedLine"/>, or a long line shaped as chunks that
/// <see cref="TextInputShaper"/> has checked against the whole line's glyphs and positions, bit for bit, around every cut. Caret x, hit
/// testing and the painted primitives equal those of the whole <see cref="ShapedLine"/>. When glyph x never decreases in logical order
/// (always for chunks), painting skips glyphs whose origin lies further outside the content mask than the line's widest advance plus
/// 6 em + 8 px; the scene would cull them anyway.
/// </summary>
internal sealed class TextInputLine
{
    readonly ShapedLine[] _lines;     // the whole line, or the chunks in logical order
    readonly int[] _starts;           // UTF-16 start of each chunk
    readonly float[] _xs;             // x of each chunk's origin within the whole line (exact)
    readonly ImmutableArray<DecorationRun> _decorations;
    readonly bool _chunked, _monotone;
    readonly float _reach;            // widest glyph advance (x to the next glyph, or to the width for the last), at least 0

    TextInputLine(ShapedLine[] lines, int[] starts, float[] xs, ImmutableArray<DecorationRun> decorations, bool chunked, bool monotone, float reach, int length,
        float width)
    {
        _lines = lines; _starts = starts; _xs = xs; _decorations = decorations; _chunked = chunked; _monotone = monotone; _reach = reach;
        Length = length; Width = width;
    }

    internal static TextInputLine Whole(ShapedLine line)
    {
        var glyphs = line.Glyphs;
        bool monotone = true;
        float reach = glyphs.Length > 0 ? line.Width - glyphs[^1].X : 0;
        for (int i = 1; i < glyphs.Length && monotone; i++)
        {
            monotone = glyphs[i].X >= glyphs[i - 1].X;
            reach = MathF.Max(reach, glyphs[i].X - glyphs[i - 1].X);
        }
        return new([line], [0], [0], line.Decorations, false, monotone, MathF.Max(0, reach), line.Length, line.Width);
    }

    /// <summary>A line of chunks; <paramref name="reach"/> is the widest glyph advance over all chunks.</summary>
    internal static TextInputLine Chunked(ShapedLine[] lines, int[] starts, float[] xs, ImmutableArray<DecorationRun> decorations, float reach, int length,
        float width)
        => new(lines, starts, xs, decorations, true, true, reach, length, width);

    public int Length { get; }
    public float Width { get; }
    public float Ascent => _lines[0].Ascent;
    public float Descent => _lines[0].Descent;
    float FontSize => _lines[0].Layout.FontSize;

    // Chunk c starts at _xs[c]; chunk 0 adds nothing, so its values keep their exact bits (signed zeros included).
    float ChunkX(int c, float x) => c == 0 ? x : _xs[c] + x;

    /// <summary><see cref="ShapedLine.XForIndex"/> of the whole line.</summary>
    public float XForIndex(int index)
    {
        if (!_chunked) return _lines[0].XForIndex(index);
        int c = TextInput.LineOf(_starts, index);
        return ChunkX(c, _lines[c].XForIndex(index - _starts[c]));
    }

    /// <summary><see cref="ShapedLine.ClosestIndexForX"/> of the whole line. Chunk glyphs run left to right, so each cluster's end caret is
    /// the next cluster's start caret and only the starts need visiting, in the same order and with the same tie rule.</summary>
    public int ClosestIndexForX(float x)
    {
        if (!_chunked) return _lines[0].ClosestIndexForX(x);
        int best = Length;
        float bestD = MathF.Abs(XForIndex(Length) - x);
        for (int c = 0; c < _lines.Length; c++)
        {
            var glyphs = _lines[c].Glyphs;
            for (int i = 0; i < glyphs.Length; i++)
            {
                if (i > 0 && glyphs[i].Index == glyphs[i - 1].Index) continue;
                float d = MathF.Abs(ChunkX(c, glyphs[i].X) - x);
                if (d < bestD) { bestD = d; best = _starts[c] + glyphs[i].Index; }
            }
        }
        return best;
    }

    /// <summary>Paints like <see cref="ShapedLine.Paint"/> of the whole line, minus glyphs the content mask would cull.</summary>
    public void Paint(Point origin, float lineHeight, Window window, App cx)
    {
        if (!_monotone) { _lines[0].Paint(origin, lineHeight, window, cx); return; }
        float ascent = Ascent, descent = Descent;
        float padTop = (lineHeight - ascent - descent) / 2;
        float baseline = origin.Y + padTop + ascent;
        float fontSize = FontSize;
        int ds = 0;
        foreach (var d in _decorations)
        {
            int rs = Math.Max(ds, 0), re = Math.Min(ds + d.Length, Length);
            ds += d.Length;
            if (rs >= re) continue;
            float x0 = origin.X + XForIndex(rs), x1 = origin.X + XForIndex(re);
            if (re == Length) x1 = origin.X + Width;
            if (d.BackgroundColor is { } bg && !bg.IsTransparent)
                window.PaintQuad(new PaintQuad(new Bounds(x0, origin.Y, x1 - x0, lineHeight), Corners.Zero, bg, Edges.Zero, Rgba.Transparent));
            if (d.Underline is { } u)
                window.PaintUnderline(new Point(x0, baseline + descent * 0.618f), x1 - x0, u, d.Color);
            if (d.Strikethrough is { } st)
                window.PaintStrikethrough(new Point(x0, baseline - ascent * 0.35f), x1 - x0, st, d.Color);
        }

        // A glyph's ink spans about its advance and overhangs it by at most a few ems, so a glyph whose origin lies further outside the mask
        // than the widest advance plus 6 em + 8 px paints nothing. Wide glyphs need the advance term: U+FDFD is 9.75 em wide in Noto Sans
        // Arabic and 12.2 em in Noto Naskh Arabic.
        var mask = window.ContentMask;
        float margin = 6 * fontSize + 8 + _reach, lo = mask.Left - margin, hi = mask.Right + margin;
        var decorations = _decorations;
        int run = 0, runStart = 0;
        for (int c = 0; c < _lines.Length; c++)
        {
            var glyphs = _lines[c].Glyphs;
            if (glyphs.Length == 0) continue;
            if (origin.X + ChunkX(c, glyphs[0].X) > hi) break;
            if (origin.X + ChunkX(c, glyphs[^1].X) < lo) continue;
            int first = 0, last = glyphs.Length;
            while (first < last)
            {
                int mid = (first + last) >> 1;
                if (origin.X + ChunkX(c, glyphs[mid].X) < lo) first = mid + 1; else last = mid;
            }
            int start = _starts[c];
            for (int i = first; i < glyphs.Length; i++)
            {
                var g = glyphs[i];
                float px = origin.X + ChunkX(c, g.X);
                if (px > hi) return;
                var p = new Point(px, baseline + g.Y);
                if (g.IsEmoji) { window.PaintEmoji(p, g.FontId, g.GlyphId, fontSize); continue; }
                // ShapedLine.DecorationAt: the first run that ends after the index, else the last run (black without runs).
                int index = start + g.Index;
                while (run < decorations.Length && index >= runStart + decorations[run].Length) { runStart += decorations[run].Length; run++; }
                var color = run < decorations.Length ? decorations[run].Color : decorations.Length > 0 ? decorations[^1].Color : Rgba.Black;
                window.PaintGlyph(p, g.FontId, g.GlyphId, fontSize, color);
            }
        }
    }
}

/// <summary>
/// Shapes a <see cref="TextInput"/>'s line. Long printable-ASCII text in one font is shaped as chunks of about
/// <see cref="ChunkTarget"/> UTF-16 units cut after spaces, so an edit reshapes only the chunks it touches and the rest come from the
/// text system's line cache. A chunked line is used only when these checks pass:
/// <list type="bullet">
/// <item>every cut is verified by shaping <see cref="SeamReach"/> units each side of it whole and in two halves (a cut that changes any
/// glyph, offset or width is dropped by merging its chunks). This equals the whole line only while no shaping rule of the font looks
/// further than that across a cut, which the check cannot see;</item>
/// <item>every chunk contains a letter (the same script guess as the whole line), starts at x 0 and keeps x non-decreasing;</item>
/// <item>every x and width is a multiple of 2^-m (m ≤ <see cref="MaxBits"/>) and the line is narrower than 2^(24-m), so adding chunk
/// offsets is exact and gives the whole line's float positions bit for bit;</item>
/// <item>all chunks have the same ascent and descent.</item>
/// </list>
/// Anything else (RTL, combining marks, emoji, non-ASCII, several fonts, a non-dyadic size, a very wide line) shapes the whole line.
/// </summary>
internal sealed class TextInputShaper
{
    internal const int MinChunkedLength = 1024;
    internal const int ChunkTarget = 256;
    internal const int SeamReach = 32;
    const int MaxBits = 10;
    const int SeamCacheLimit = 4096;
    const int Unusable = -1, NotDyadic = -2;

    sealed class Chunk(int start, string text)
    {
        public int Start = start;
        public readonly string Text = text;
        public int End => Start + Text.Length;
        public TextRun[]? Runs;
        public ShapedLine? Line;
        public int Bits;
        public float Reach;
    }

    List<Chunk> _chunks = [], _spare = [];
    string? _text;
    Font? _font;
    float _fontSize = float.NaN;
    int _tooWide;                          // text length at which this font and size last exceeded the exact width
    bool _sawNotDyadic;                    // a seam check found positions that are not dyadic
    Font? _rejectedFont;                   // font and size whose positions are not dyadic
    float _rejectedSize = float.NaN;
    TextRun[] _runs = [];
    TextInputLine? _line;
    ShapedLine? _wholeSource, _emptySource;
    TextInputLine? _whole, _empty;
    readonly Dictionary<string, bool> _seams = new(StringComparer.Ordinal);
    readonly Dictionary<string, bool>.AlternateLookup<ReadOnlySpan<char>> _seamLookup;
    readonly char[] _seamKey = new char[2 * SeamReach + 1];

    internal TextInputShaper() => _seamLookup = _seams.GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>The line of text with runs, as <see cref="TextSystem.ShapeLine"/> would shape it.</summary>
    internal TextInputLine Shape(TextSystem ts, string text, float fontSize, List<TextRun> runs)
    {
        // Text that cannot be chunked drops the chunks of earlier text at once instead of holding them until the field goes away.
        if (Eligible(text, fontSize, runs) is not { } font) Reset();
        else if (ShapeChunked(ts, text, fontSize, font, runs) is { } line) return line;
        var whole = ts.ShapeLine(text, fontSize, runs);
        if (!ReferenceEquals(whole, _wholeSource)) { _wholeSource = whole; _whole = TextInputLine.Whole(whole); }
        return _whole!;
    }

    /// <summary>Wraps the empty line used for hit testing while the placeholder shows.</summary>
    internal TextInputLine Empty(ShapedLine line)
    {
        if (!ReferenceEquals(line, _emptySource)) { _emptySource = line; _empty = TextInputLine.Whole(line); }
        return _empty!;
    }

    Font? Eligible(string text, float fontSize, List<TextRun> runs)
    {
        if (text.Length < MinChunkedLength || runs.Count == 0) return null;
        if (text.AsSpan().IndexOfAnyExceptInRange(' ', '~') >= 0) return null;
        var font = runs[0].Font;
        long total = 0;
        foreach (var r in runs)
        {
            if (r.Length <= 0 || !Equals(r.Font, font)) return null;
            total += r.Length;
        }
        if (total != text.Length) return null;
        if (fontSize.Equals(_rejectedSize) && Equals(font, _rejectedFont)) return null;
        return font;
    }

    void Reset()
    {
        _chunks.Clear();
        _text = null;
        _runs = [];
        _line = null;
    }

    TextInputLine? ShapeChunked(TextSystem ts, string text, float fontSize, Font font, List<TextRun> runs)
    {
        if (!fontSize.Equals(_fontSize) || !Equals(font, _font))
        {
            Reset();
            _seams.Clear();
            _font = font; _fontSize = fontSize; _tooWide = 0;
        }
        if (_tooWide > 0 && text.Length * 4L >= _tooWide * 3L) return null;
        bool changed = false;
        if (!ReferenceEquals(text, _text) && !string.Equals(text, _text, StringComparison.Ordinal))
        {
            _sawNotDyadic = false;
            Rechunk(ts, text, fontSize, font);
            if (_sawNotDyadic) return Reject(font, fontSize);
            changed = true;
        }
        bool runsChanged = !RunsEqual(runs, _runs);
        if (runsChanged)
        {
            _runs = [.. runs];
            changed = true;
        }

        int bits = 0;
        float ascent = 0, descent = 0;
        for (int i = 0; i < _chunks.Count; i++)
        {
            var ch = _chunks[i];
            if (ch.Runs is null || runsChanged && !SliceEquals(_runs, ch.Start, ch.End, ch.Runs)) ch.Runs = SliceRuns(_runs, ch.Start, ch.End);
            var line = ts.ShapeLine(ch.Text, fontSize, ch.Runs);
            if (!ReferenceEquals(line, ch.Line)) { ch.Line = line; ch.Bits = Check(line, out ch.Reach); changed = true; }
            if (ch.Bits == NotDyadic) return Reject(font, fontSize);
            if (ch.Bits == Unusable) return null;
            bits = Math.Max(bits, ch.Bits);
            if (i == 0) { ascent = line.Ascent; descent = line.Descent; }
            else if (!line.Ascent.Equals(ascent) || !line.Descent.Equals(descent)) return null;
        }
        if (!changed && _line is not null) return _line;
        _line = null;

        float chunkLimit = MathF.ScaleB(1f, 23 - bits), totalLimit = MathF.ScaleB(1f, 24 - bits);
        var lines = new ShapedLine[_chunks.Count];
        var starts = new int[_chunks.Count];
        var xs = new float[_chunks.Count];
        float x = 0, reach = 0;
        for (int i = 0; i < _chunks.Count; i++)
        {
            var line = _chunks[i].Line!;
            if (!(line.Width < chunkLimit)) return null;
            lines[i] = line; starts[i] = _chunks[i].Start; xs[i] = x;
            reach = MathF.Max(reach, _chunks[i].Reach);
            x += line.Width;
            if (!(x < totalLimit))
            {
                _tooWide = text.Length;
                Reset();
                return null;
            }
        }
        var decorations = ImmutableArray.CreateBuilder<DecorationRun>(_runs.Length);
        for (int i = 0; i < _runs.Length; i++)
        {
            var r = _runs[i];
            decorations.Add(new DecorationRun(r.Length, r.Color, r.BackgroundColor, r.Underline, r.Strikethrough));
        }
        _line = TextInputLine.Chunked(lines, starts, xs, decorations.MoveToImmutable(), reach, text.Length, x);
        return _line;
    }

    TextInputLine? Reject(Font font, float fontSize)
    {
        _rejectedFont = font; _rejectedSize = fontSize;
        Reset();
        return null;
    }

    static bool RunsEqual(List<TextRun> runs, TextRun[] previous)
    {
        if (runs.Count != previous.Length) return false;
        for (int i = 0; i < previous.Length; i++)
            if (runs[i] != previous[i]) return false;
        return true;
    }

    static bool SliceEquals(TextRun[] runs, int start, int end, TextRun[] slice)
    {
        int k = 0, pos = 0;
        foreach (var r in runs)
        {
            int s = Math.Max(pos, start), e = Math.Min(pos + r.Length, end);
            if (e > s)
            {
                if (k >= slice.Length || slice[k] != r with { Length = e - s }) return false;
                k++;
            }
            pos += r.Length;
            if (pos >= end) break;
        }
        return k == slice.Length;
    }

    static TextRun[] SliceRuns(TextRun[] runs, int start, int end)
    {
        if (runs.Length == 1) return [runs[0] with { Length = end - start }];
        var res = new List<TextRun>(2);
        int pos = 0;
        foreach (var r in runs)
        {
            int s = Math.Max(pos, start), e = Math.Min(pos + r.Length, end);
            if (e > s) res.Add(r with { Length = e - s });
            pos += r.Length;
            if (pos >= end) break;
        }
        return [.. res];
    }

    // Structure every chunk needs, and the binary digits its positions use: Unusable, NotDyadic, or m. Also the chunk's widest advance (x to
    // the next glyph, or to the width for the last glyph), which a usable chunk's non-decreasing x keeps at 0 or more.
    static int Check(ShapedLine line, out float reach)
    {
        var glyphs = line.Glyphs;
        reach = 0;
        if (glyphs.Length == 0 || glyphs[0].Index != 0 || glyphs[0].X != 0) return Unusable;
        float width = line.Width;
        int bits = Bits(width);
        reach = width - glyphs[^1].X;
        for (int i = 0; i < glyphs.Length && bits != NotDyadic; i++)
        {
            var g = glyphs[i];
            if (!(g.X <= width) || (uint)g.Index >= (uint)line.Length) return Unusable;
            if (i > 0 && (g.X < glyphs[i - 1].X || g.X == glyphs[i - 1].X && g.Index == glyphs[i - 1].Index)) return Unusable;
            if (i > 0) reach = MathF.Max(reach, g.X - glyphs[i - 1].X);
            int b = Bits(g.X);
            bits = b == NotDyadic ? NotDyadic : Math.Max(bits, b);
        }
        return bits;
    }

    static int Bits(float v)
    {
        if (!float.IsFinite(v)) return NotDyadic;
        for (int m = 0; m <= MaxBits; m++)
        {
            float scaled = MathF.ScaleB(v, m);
            if (scaled == MathF.Truncate(scaled)) return m;
        }
        return NotDyadic;
    }

    void Rechunk(TextSystem ts, string text, float fontSize, Font font)
    {
        var old = _text;
        int keepHead = 0, keepTail = 0, delta = 0;
        if (old is not null && _chunks.Count > 0)
        {
            int p = text.AsSpan().CommonPrefixLength(old);
            int max = Math.Min(text.Length, old.Length) - p, s = 0;
            while (s < max && text[text.Length - 1 - s] == old[old.Length - 1 - s]) s++;
            delta = text.Length - old.Length;
            // Head chunks wholly before the edit (and not touching it) keep their text and line; so do tail chunks wholly after it whose
            // preceding character is unchanged too.
            while (keepHead < _chunks.Count - 1 && _chunks[keepHead].End < p) keepHead++;
            while (keepTail < _chunks.Count - keepHead && _chunks[_chunks.Count - 1 - keepTail].Start >= old.Length - s + 1) keepTail++;
        }
        (_spare, _chunks) = (_chunks, _spare);
        _chunks.Clear();
        for (int i = 0; i < keepHead; i++) _chunks.Add(_spare[i]);
        int from = keepHead > 0 ? _chunks[^1].End : 0;
        int to = keepTail > 0 ? _spare[_spare.Count - keepTail].Start + delta : text.Length;
        Split(text, from, to);
        for (int i = _spare.Count - keepTail; i < _spare.Count; i++)
        {
            var ch = _spare[i];
            ch.Start += delta;
            ch.Runs = null;
            _chunks.Add(ch);
        }
        _spare.Clear();
        _text = text;
        Normalize(ts, text, fontSize, font);
    }

    // Greedy cuts in [from, to): after a space before a non-space, no earlier than ChunkTarget into the chunk, leaving at least half a
    // chunk behind.
    void Split(string text, int from, int to)
    {
        int start = from;
        while (to - start >= ChunkTarget + ChunkTarget / 2)
        {
            int cut = -1;
            for (int q = start + ChunkTarget; q <= to - ChunkTarget / 2; q++)
                if (text[q - 1] == ' ' && text[q] != ' ') { cut = q; break; }
            if (cut < 0) break;
            _chunks.Add(new Chunk(start, text.Substring(start, cut - start)));
            start = cut;
        }
        if (to > start) _chunks.Add(new Chunk(start, text.Substring(start, to - start)));
    }

    // Merges chunks without a letter into a neighbor and chunks whose cut changes the shaping.
    void Normalize(TextSystem ts, string text, float fontSize, Font font)
    {
        for (int i = 0; i < _chunks.Count && _chunks.Count > 1;)
        {
            if (_chunks[i].Text.AsSpan().IndexOfAnyInRange('A', 'Z') >= 0 || _chunks[i].Text.AsSpan().IndexOfAnyInRange('a', 'z') >= 0) { i++; continue; }
            if (i > 0) { Merge(text, i - 1); i--; } else Merge(text, 0);
        }
        for (int i = 0; i + 1 < _chunks.Count && !_sawNotDyadic;)
        {
            if (SeamOk(ts, text, fontSize, font, _chunks[i].Start, _chunks[i + 1].Start, _chunks[i + 1].End)) { i++; continue; }
            Merge(text, i);
            if (i > 0) i--;   // the previous cut's check may have ended at the merged chunk's old end
        }
    }

    void Merge(string text, int i)
    {
        var a = _chunks[i];
        var b = _chunks[i + 1];
        _chunks[i] = new Chunk(a.Start, text.Substring(a.Start, b.End - a.Start));
        _chunks.RemoveAt(i + 1);
    }

    // The cut at `cut` (chunk [left, cut) then [cut, right)) leaves shaping unchanged: the text within SeamReach of the cut, shaped whole,
    // equals its halves shaped apart and placed side by side.
    bool SeamOk(TextSystem ts, string text, float fontSize, Font font, int left, int cut, int right)
    {
        int w0 = Math.Max(left, cut - SeamReach), w1 = Math.Min(right, cut + SeamReach);
        var key = _seamKey.AsSpan(0, 1 + w1 - w0);
        key[0] = (char)(cut - w0);
        text.AsSpan(w0, w1 - w0).CopyTo(key[1..]);
        if (_seamLookup.TryGetValue(key, out bool ok)) return ok;
        ok = ShapesAlike(ts, text, fontSize, font, w0, cut, w1);
        if (_seams.Count >= SeamCacheLimit) _seams.Clear();
        _seams[new string(key)] = ok;
        return ok;
    }

    bool ShapesAlike(TextSystem ts, string text, float fontSize, Font font, int w0, int cut, int w1)
    {
        var whole = ts.ShapeLine(text.Substring(w0, w1 - w0), fontSize, [new TextRun(w1 - w0, font, Rgba.Black)]);
        if (Check(whole, out _) == NotDyadic) { _sawNotDyadic = true; return false; }
        var left = ts.ShapeLine(text.Substring(w0, cut - w0), fontSize, [new TextRun(cut - w0, font, Rgba.Black)]);
        var right = ts.ShapeLine(text.Substring(cut, w1 - cut), fontSize, [new TextRun(w1 - cut, font, Rgba.Black)]);
        if (!whole.Ascent.Equals(left.Ascent) || !whole.Ascent.Equals(right.Ascent) || !whole.Descent.Equals(left.Descent) ||
            !whole.Descent.Equals(right.Descent)) return false;
        if (!(left.Width + right.Width).Equals(whole.Width)) return false;
        var g = whole.Glyphs; var l = left.Glyphs; var r = right.Glyphs;
        if (g.Length != l.Length + r.Length) return false;
        for (int i = 0; i < l.Length; i++)
            if (g[i] != l[i]) return false;
        int shift = cut - w0;
        for (int i = 0; i < r.Length; i++)
            if (g[l.Length + i] != r[i] with { X = left.Width + r[i].X, Index = r[i].Index + shift }) return false;
        return true;
    }
}
