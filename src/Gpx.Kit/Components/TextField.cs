// TextField adds Kit styling to TextInput, which handles editing, IME, clipboard and undo.
using Gpx.ComponentKit.Base;
using Gpx.Styling;
using Gpx.Components;

namespace Gpx.ComponentKit;

/// <summary>
/// A labeled single-line text field around an app-owned <see cref="TextInput"/> entity:
/// <c>Kit.TextField(nameInput).Label("Name").Description("Shown on your profile")</c>.
/// Create the input once (in your view's constructor): <c>TextInput.New(cx, "", "Placeholder")</c>; read it with
/// <c>input.Read(cx).Text</c> or subscribe to <see cref="TextInputChanged"/>.
/// </summary>
public sealed class TextField : IRenderOnce
{
    readonly Entity<TextInput> _input;
    string? _label, _ariaLabel, _description, _error;
    bool _disabled;
    bool? _secure, _readOnly;
    int? _maxLength;
    bool _maxLengthSet;
    KitSize _size = KitSize.Medium;
    Length? _width;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="input">The app-owned input entity (create it once with <see cref="TextInput.New"/>). The field reads it
    /// while rendering and writes its accessible label, description and disabled state, plus the settings this builder was
    /// given, to it; rendering a released input throws <see cref="EntityReleasedException"/>.</param>
    public TextField(Entity<TextInput> input) { _input = input; }

    /// <summary>Label above the field.</summary>
    /// <param name="label">The visible label; also the input's accessible name.</param>
    /// <returns>This text field, for chaining.</returns>
    public TextField Label(string label) { _label = label; return this; }
    /// <summary>Accessible name without a visible label, for a field whose purpose shows otherwise (a search box with a
    /// placeholder); overrides <see cref="Label"/> as the accessible name.</summary>
    /// <param name="label">The name screen readers announce and <c>GetByLabel</c> finds.</param>
    /// <returns>This text field, for chaining.</returns>
    public TextField AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Muted help text under the field.</summary>
    /// <param name="text">The help text; also the input's accessible description while no <see cref="Error"/> is set.</param>
    /// <returns>This text field, for chaining.</returns>
    public TextField Description(string text) { _description = text; return this; }
    /// <summary>Validation message (destructive color, replaces the description); null clears it.</summary>
    /// <param name="message">The message shown under the field and exported as the accessible description, or null for none.
    /// While set, the border uses the destructive color.</param>
    /// <returns>This text field, for chaining.</returns>
    public TextField Error(string? message) { _error = message; return this; }
    /// <summary>Disabled: not focusable by Tab or mouse, dimmed. Focus is removed if the field had it.</summary>
    /// <remarks>Focus is removed through a deferred <see cref="Window.Blur"/> after the render that sees the field disabled.</remarks>
    /// <param name="disabled">True to disable; false re-enables.</param>
    /// <returns>This text field, for chaining.</returns>
    public TextField Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Password entry: sets the input's <see cref="TextInput.Secure"/> (masked bullets, no copy/cut, value kept out of the
    /// accessibility tree, only its length). Without this call the input's own Secure setting is left as it is.</summary>
    /// <param name="secure">The value written to <see cref="TextInput.Secure"/> on each render.</param>
    /// <returns>This text field, for chaining.</returns>
    public TextField Secure(bool secure = true) { _secure = secure; return this; }
    /// <summary>Read-only: sets the input's <see cref="TextInput.ReadOnly"/> (focusable, selectable and copyable, but not editable).
    /// Without this call the input's own setting is left as it is.</summary>
    /// <param name="readOnly">The value written to <see cref="TextInput.ReadOnly"/> on each render.</param>
    /// <returns>This text field, for chaining.</returns>
    public TextField ReadOnly(bool readOnly = true) { _readOnly = readOnly; return this; }
    /// <summary>Maximum length in UTF-16 code units (null: no limit): sets the input's <see cref="TextInput.MaxLength"/>. Without this
    /// call the input's own setting is left as it is.</summary>
    /// <param name="maxLength">The value written to <see cref="TextInput.MaxLength"/> on each render: a limit in UTF-16 code
    /// units, or null for none. A negative value makes the render throw <see cref="ArgumentOutOfRangeException"/> (the
    /// <see cref="TextInput.MaxLength"/> setter's check).</param>
    /// <returns>This text field, for chaining.</returns>
    public TextField MaxLength(int? maxLength) { _maxLength = maxLength; _maxLengthSet = true; return this; }
    /// <summary>Height scale.</summary>
    /// <param name="size">The box height (<see cref="KitStyle.Height"/>); default <see cref="KitSize.Medium"/>.</param>
    /// <returns>This text field, for chaining.</returns>
    public TextField Size(KitSize size) { _size = size; return this; }
    /// <summary>Fixed width (default: fill the parent).</summary>
    /// <param name="width">The width of the field, label and help text together.</param>
    /// <returns>This text field, for chaining.</returns>
    public TextField Width(Length width) { _width = width; return this; }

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
        if (_secure is { } secure) input.Secure = secure;
        if (_readOnly is { } readOnly) input.ReadOnly = readOnly;
        if (_maxLengthSet) input.MaxLength = _maxLength;
        handle.TabStop(!_disabled);
        if (_disabled && handle.IsFocused(window)) cx.Defer(_ => window.Blur());
        if (!_disabled) KitState.RegisterFocusable(handle);
        bool focused = handle.IsFocused(window);
        var box = Ui.Div().Relative().Flex().FlexRow().ItemsCenter()
            .H(_size == KitSize.Medium && t.ControlHeight is { } h ? h : KitStyle.Height(_size)).Px(Length.Rems(0.75f)).W(Length.Full)
            .Rounded(t.Radius.Md).Border(1).BorderColor(_error is not null ? c.Destructive : c.Input).Bg(c.Card)
            .TextColor(c.Foreground).TextSize(t.Typography.Sm)
            .Child(_input);
        if (focused) box.Apply(KitStyle.FocusRing(t));
        if (_error is not null && focused) box.BorderColor(c.Destructive);
        if (_disabled)
            box.Opacity(0.5f).Child(Ui.Div().Id("kit-textfield-block").Absolute().Inset(0).Occlude().CursorNotAllowed());
        else
            box.Id(("kit-textfield", (int)_input.Id.Value)).OnMouseDown(MouseButton.Left, (_, w, _) => handle.Focus(w));
        var col = Ui.Div().Flex().FlexCol().Gap(Length.Rems(0.375f));
        // A Notify during layout only invalidates a later frame. Give secure inputs a separate view path so this
        // frame cannot reuse the other mode's accessibility node, input handlers or paint, even when disabled.
        if (input.Secure) col.Id(new ElementId("kit-textfield-secure", (long)_input.Id.Value));
        if (_width is { } wd) col.W(wd); else col.W(Length.Full);
        if (_label is not null) col.Child(Ui.Div().FontWeight(t.Typography.Medium).TextSize(t.Typography.Sm).Child(_label));
        col.Child(box);
        if (_error is not null) col.Child(Ui.Div().TextColor(c.Destructive).TextSize(t.Typography.Sm).Child(_error));
        else if (_description is not null) col.Child(KitStyle.Muted(Ui.Div(), t).Child(_description));
        return col;
    }
}
