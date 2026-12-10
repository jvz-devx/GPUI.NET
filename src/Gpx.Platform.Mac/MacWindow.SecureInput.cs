namespace Gpx.Platform.Mac;

// Secure event input; see MacSecureEventInput.
internal sealed unsafe partial class MacWindow
{
    bool _secureTextFocus;

    /// <summary>Test hook: overrides key status without activating anything.</summary>
    internal bool? SecureInputKeyOverride
    {
        get => _secureKeyOverride;
        set { _secureKeyOverride = value; _platform.UpdateSecureEventInput(); }
    }
    bool? _secureKeyOverride;

    internal bool SecureTextFocused => _secureTextFocus;

    internal bool WantsSecureEventInput => !_closed && _native != 0 && _secureTextFocus && (_secureKeyOverride ?? _active);

    /// <summary>SetInputHandler calls it on every focus change and frame.</summary>
    internal void SetSecureTextFocus(bool secure)
    {
        if (_secureTextFocus == secure) return;
        _secureTextFocus = secure;
        _platform.UpdateSecureEventInput();
    }
}
