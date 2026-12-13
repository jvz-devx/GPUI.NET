// TextArea adds Kit styling and a scrolling box to a multi-line TextInput, which handles editing, IME, clipboard and undo.
using Gpx.ComponentKit.Base;
using Gpx.Styling;
using Gpx.Components;

namespace Gpx.ComponentKit;

/// <summary>
/// A labeled multi-line text box around an app-owned <see cref="TextInput"/> entity:
/// <c>Kit.TextArea(notes).Label("Notes").Height(Length.Rems(8))</c>. The box scrolls when the text is taller than it and keeps
/// the caret in view while typing. Create the input once (in your view's constructor) with
/// <see cref="TextInput.NewMultiLine"/>; read it with <c>input.Read(cx).Text</c> or subscribe to <see cref="TextInputChanged"/>.
/// </summary>
public sealed class TextArea : IRenderOnce
{
    readonly Entity<TextInput> _input;
    string? _label, _ariaLabel, _description, _error;
    bool _disabled, _fill, _softWrap = true;
    bool? _readOnly;
    int? _maxLength;
    bool _maxLengthSet;
    Length _height = Length.Rems(8);
    Length? _width, _textSize;
    ScrollHandle? _scroll;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="input">The app-owned input entity (create it once with <see cref="TextInput.NewMultiLine"/>). The text area
    /// reads it while rendering and writes its accessible label, description, disabled state, <see cref="TextInput.MultiLine"/>,
    /// <see cref="TextInput.SoftWrap"/> and the settings this builder was given to it; rendering a released input throws
    /// <see cref="EntityReleasedException"/>.</param>
    public TextArea(Entity<TextInput> input) { _input = input; }

    /// <summary>Label above the box.</summary>
    /// <param name="label">The visible label; also the input's accessible name.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea Label(string label) { _label = label; return this; }
    /// <summary>Accessible name without a visible label; overrides <see cref="Label"/> as the accessible name.</summary>
    /// <param name="label">The name screen readers announce and <c>GetByLabel</c> finds.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Muted help text under the box.</summary>
    /// <param name="text">The help text; also the input's accessible description while no <see cref="Error"/> is set.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea Description(string text) { _description = text; return this; }
    /// <summary>Validation message (destructive color, replaces the description); null clears it.</summary>
    /// <param name="message">The message shown under the box and exported as the accessible description, or null for none.
    /// While set, the border uses the destructive color.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea Error(string? message) { _error = message; return this; }
    /// <summary>Disabled: not focusable by Tab or mouse, dimmed. Focus is removed if the box had it.</summary>
    /// <remarks>Focus is removed through a deferred <see cref="Window.Blur"/> after the render that sees the box disabled.</remarks>
    /// <param name="disabled">True to disable; false re-enables.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Read-only: sets the input's <see cref="TextInput.ReadOnly"/> (focusable, selectable and copyable, but not editable).
    /// Without this call the input's own setting is left as it is.</summary>
    /// <param name="readOnly">The value written to <see cref="TextInput.ReadOnly"/> on each render.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea ReadOnly(bool readOnly = true) { _readOnly = readOnly; return this; }
    /// <summary>Maximum length in UTF-16 code units (null: no limit): sets the input's <see cref="TextInput.MaxLength"/>. Without this
    /// call the input's own setting is left as it is.</summary>
    /// <param name="maxLength">The value written to <see cref="TextInput.MaxLength"/> on each render, or null for none.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea MaxLength(int? maxLength) { _maxLength = maxLength; _maxLengthSet = true; return this; }
    /// <summary>Soft wrap (default on): long lines wrap at the box's width. Off, they scroll sideways inside the input.</summary>
    /// <param name="softWrap">The value written to <see cref="TextInput.SoftWrap"/> on each render.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea SoftWrap(bool softWrap = true) { _softWrap = softWrap; return this; }
    /// <summary>Height of the box (default 8 rem); taller text scrolls.</summary>
    /// <param name="height">The box height, without the label and help text.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea Height(Length height) { _height = height; return this; }
    /// <summary>Fill the parent's remaining height (a flex column) instead of a fixed height.</summary>
    /// <param name="fill">True to fill; false uses <see cref="Height"/>.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea Fill(bool fill = true) { _fill = fill; return this; }
    /// <summary>Fixed width (default: fill the parent).</summary>
    /// <param name="width">The width of the box, label and help text together.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea Width(Length width) { _width = width; return this; }
    /// <summary>Text size in the box (default: the theme's small size), for an editor whose font size is a setting.</summary>
    /// <param name="size">The text size of the input.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea TextSize(Length size) { _textSize = size; return this; }
    /// <summary>Uses this scroll handle for the box, to read or set its scroll position.</summary>
    /// <param name="handle">The handle the box's scroll container tracks.</param>
    /// <returns>This text area, for chaining.</returns>
    public TextArea TrackScroll(ScrollHandle handle) { _scroll = handle; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var input = _input.Read(cx);
        var handle = input.FocusHandle;
        // The input itself owns the accessible name, description and disabled state.
        input.AccessibleLabel = _ariaLabel ?? _label;
        input.AccessibleDescription = _error ?? _description;
        input.AccessibleDisabled = _disabled;
        input.MultiLine = true;
        input.SoftWrap = _softWrap;
        if (_readOnly is { } readOnly) input.ReadOnly = readOnly;
        if (_maxLengthSet) input.MaxLength = _maxLength;
        handle.TabStop(!_disabled);
        if (_disabled && handle.IsFocused(window)) cx.Defer(_ => window.Blur());
        if (!_disabled) KitState.RegisterFocusable(handle);
        bool focused = handle.IsFocused(window);
        var box = Ui.Div().Id(("kit-textarea", (int)_input.Id.Value)).Relative().W(Length.Full).OverflowYScroll()
            .Px(Length.Rems(0.75f)).Py(Length.Rems(0.5f))
            .Rounded(t.Radius.Md).Border(1).BorderColor(_error is not null ? c.Destructive : c.Input).Bg(c.Card)
            .TextColor(c.Foreground).TextSize(_textSize ?? t.Typography.Sm)
            .Child(_input);
        if (_scroll is { } scroll) box.TrackScroll(scroll);
        if (_fill) box.Flex1().MinH(0); else box.H(_height);
        if (focused) box.Apply(KitStyle.FocusRing(t));
        if (_error is not null && focused) box.BorderColor(c.Destructive);
        if (_disabled)
            box.Opacity(0.5f).Child(Ui.Div().Id("kit-textarea-block").Absolute().Inset(0).Occlude().CursorNotAllowed());
        else
            box.CursorText().OnMouseDown(MouseButton.Left, (_, w, _) => handle.Focus(w));
        var col = Ui.Div().Flex().FlexCol().Gap(Length.Rems(0.375f));
        if (_width is { } wd) col.W(wd); else col.W(Length.Full);
        if (_fill) col.Flex1().MinH(0);
        if (_label is not null) col.Child(Ui.Div().FontWeight(t.Typography.Medium).TextSize(t.Typography.Sm).Child(_label));
        col.Child(box);
        if (_error is not null) col.Child(Ui.Div().TextColor(c.Destructive).TextSize(t.Typography.Sm).Child(_error));
        else if (_description is not null) col.Child(KitStyle.Muted(Ui.Div(), t).Child(_description));
        return col;
    }
}
