namespace Gpx.Platform.Mac;

// Lane M3: secure event input while a secure text input has keyboard focus in the key window (NSSecureTextField convention; see
// MacSecureEventInput and docs/WINDOW-CHROME.md, "Secure text fields").
public sealed unsafe partial class MacWindow
{
    bool _secureTextFocus;

    /// <summary>Test hook: treat the window as key (true) or not key (false) for secure event input without activating anything.</summary>
    internal bool? SecureInputKeyOverride
    {
        get => _secureKeyOverride;
        set { _secureKeyOverride = value; _platform.UpdateSecureEventInput(); }
    }
    bool? _secureKeyOverride;

    /// <summary>True while the focused text input of this window is secure (a password field).</summary>
    internal bool SecureTextFocused => _secureTextFocus;

    /// <summary>Whether this window asks for secure event input now: a secure text input is focused, the window is key and open.</summary>
    internal bool WantsSecureEventInput => !_closed && _native != 0 && _secureTextFocus && (_secureKeyOverride ?? _active);

    /// <summary>
    /// Records whether the focused text input is secure. SetInputHandler calls it with IPlatformInputHandler.IsSecure on every focus
    /// change and frame (the core reports .AriaSecure() elements and handlers whose IsSecure is true; lane C3); tests call it directly.
    /// </summary>
    internal void SetSecureTextFocus(bool secure)
    {
        if (_secureTextFocus == secure) return;
        _secureTextFocus = secure;
        _platform.UpdateSecureEventInput();
    }
}
