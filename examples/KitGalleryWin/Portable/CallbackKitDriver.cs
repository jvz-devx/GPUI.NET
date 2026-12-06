using Gpx;

namespace KitGalleryExample;

sealed class CallbackKitDriver(IPlatformWindow native, Func<PlatformInput, DispatchEventResult> dispatch,
    Func<IPlatformInputHandler?> input, string name, bool privateClipboard) : IKitDriver
{
    public string Name => name;
    public string Injection => "Synthetic Gpx events sent to this window's input callback. Text uses its focused input handler.";
    public IPlatformWindow Native => native;
    public bool PrivateClipboard => privateClipboard;
    // Every click is a single click: the self-test never double-clicks and awaits frames between clicks.
    public void Click(Point p)
    {
        dispatch(new MouseMoveEvent(p, null, Modifiers.None));
        dispatch(new MouseDownEvent(MouseButton.Left, p, Modifiers.None, 1));
        dispatch(new MouseUpEvent(MouseButton.Left, p, Modifiers.None, 1));
    }

    public void Keys(string keystrokes) { foreach (var k in KitKeys.Parse(keystrokes)) Send(k); }

    public void Text(string text)
    {
        foreach (var c in text)
            Send(new Keystroke(new Modifiers(Shift: char.IsAsciiLetterUpper(c)), c == ' ' ? "space" : char.ToLowerInvariant(c).ToString(), c.ToString()));
    }

    void Send(Keystroke k)
    {
        string? ch = k.KeyChar ?? k.Key switch
        {
            "space" => " ",
            { Length: 1 } s when s[0] >= 0x20 && s[0] < 0x7f => k.Modifiers.Shift && char.IsAsciiLetter(s[0]) ? s.ToUpperInvariant() : s,
            _ => null,
        };
        k = k with { KeyChar = ch };
        var r = dispatch(new KeyDownEvent(k));
        if (r.Propagate && ch is { Length: > 0 } && !k.Modifiers.Control && !k.Modifiers.Platform) input()?.ReplaceTextInRange(null, ch);
        dispatch(new KeyUpEvent(k));
    }

    public Task<NativeA11ySnapshot?> NativeAccessibility(TimeSpan timeout) => Task.FromResult<NativeA11ySnapshot?>(null);
}
