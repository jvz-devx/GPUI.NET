// Each window tracks the settings it reads from the shared entity.
using Gpx;
using Gpx.ComponentKit;
using Gpx.Styling;

namespace NotesExample;

/// <summary>App-level settings. The theme applies to every window (Kit's app theme); the font size to the editor.</summary>
public sealed class NotesSettings
{
    public const float MinFontSize = 10, MaxFontSize = 28;

    readonly State<bool> _dark = new(false, nameof(Dark));
    readonly State<float> _fontSize = new(14, nameof(FontSize));
    public bool Dark => _dark.Value;
    public float FontSize => _fontSize.Value;

    /// <summary>The open settings window, if any (there is at most one).</summary>
    public WindowHandle<SettingsView>? Window { get; internal set; }

    public void SetDark(bool dark, Context<NotesSettings> cx)
    {
        if (Dark == dark) return;
        _dark.Value = dark;
        cx.SetKitAppearance(dark ? ThemeAppearance.Dark : ThemeAppearance.Light);
    }

    public void SetFontSize(float size) => _fontSize.Value = Math.Clamp(MathF.Round(size), MinFontSize, MaxFontSize);
}
