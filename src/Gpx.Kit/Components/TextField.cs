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
    string? _label, _description, _error;
    bool _disabled;
    bool? _secure, _readOnly;
    int? _maxLength;
    bool _maxLengthSet;
    KitSize _size = KitSize.Medium;
    Length? _width;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    public TextField(Entity<TextInput> input) { _input = input; }

    /// <summary>Label above the field.</summary>
    public TextField Label(string label) { _label = label; return this; }
    /// <summary>Muted help text under the field.</summary>
    public TextField Description(string text) { _description = text; return this; }
    /// <summary>Validation message (destructive color, replaces the description); null clears it.</summary>
    public TextField Error(string? message) { _error = message; return this; }
    /// <summary>Disabled: not focusable by Tab or mouse, dimmed. Focus is removed if the field had it.</summary>
    public TextField Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Password entry: sets the input's <see cref="TextInput.Secure"/> (masked bullets, no copy/cut, value kept out of the
    /// accessibility tree, only its length). Without this call the input's own Secure setting is left as it is.</summary>
    public TextField Secure(bool secure = true) { _secure = secure; return this; }
    /// <summary>Read-only: sets the input's <see cref="TextInput.ReadOnly"/> (focusable, selectable and copyable, but not editable).
    /// Without this call the input's own setting is left as it is.</summary>
    public TextField ReadOnly(bool readOnly = true) { _readOnly = readOnly; return this; }
    /// <summary>Maximum length in UTF-16 code units (null: no limit): sets the input's <see cref="TextInput.MaxLength"/>. Without this
    /// call the input's own setting is left as it is.</summary>
    public TextField MaxLength(int? maxLength) { _maxLength = maxLength; _maxLengthSet = true; return this; }
    /// <summary>Height scale.</summary>
    public TextField Size(KitSize size) { _size = size; return this; }
    /// <summary>Fixed width (default: fill the parent).</summary>
    public TextField Width(Length width) { _width = width; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var input = _input.Read(cx);
        var handle = input.FocusHandle;
        // Accessibility: the label, help/error text and disabled state go on the TextInput node itself ("Name, text field"), through
        // TextInput.AccessibleLabel/AccessibleDescription/AccessibleDisabled. The input entity renders after this component in the same
        // frame, so plain assignment is enough.
        input.AccessibleLabel = _label;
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
            .H(KitStyle.Height(_size)).Px(Length.Rems(0.75f)).W(Length.Full)
            .Rounded(t.Radius.Md).Border(1).BorderColor(_error is not null ? c.Destructive : c.Input).Bg(Rgba.Transparent)
            .TextColor(c.Foreground).TextSize(t.Typography.Sm)
            .Child(_input);
        if (focused) box.Apply(KitStyle.FocusRing(t));
        if (_error is not null && focused) box.BorderColor(c.Destructive);
        if (_disabled)
            box.Opacity(0.5f).Child(Ui.Div().Id("kit-textfield-block").Absolute().Inset(0).Occlude().CursorNotAllowed());
        else
            box.Id(("kit-textfield", (int)_input.Id.Value)).OnMouseDown(MouseButton.Left, (_, w, _) => handle.Focus(w));
        var col = Ui.Div().Flex().FlexCol().Gap(Length.Rems(0.375f));
        if (_width is { } wd) col.W(wd); else col.W(Length.Full);
        if (_label is not null) col.Child(Ui.Div().FontWeight(t.Typography.Medium).TextSize(t.Typography.Sm).Child(_label));
        col.Child(box);
        if (_error is not null) col.Child(Ui.Div().TextColor(c.Destructive).TextSize(t.Typography.Sm).Child(_error));
        else if (_description is not null) col.Child(KitStyle.Muted(Ui.Div(), t).Child(_description));
        return col;
    }
}
