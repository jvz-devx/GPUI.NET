// Settings shared by the main window and the settings window: both hold the same entity and observe it.
using Gpx;
using Gpx.ComponentKit;
using Gpx.Styling;

namespace NotesExample;

/// <summary>App-level settings. The theme applies to every window (Kit's app theme); the font size to the editor.</summary>
public sealed class NotesSettings
{
    public const float MinFontSize = 10, MaxFontSize = 28;

    public bool Dark { get; private set; }
    public float FontSize { get; private set; } = 14;

    /// <summary>The open settings window, if any (there is at most one).</summary>
    public WindowHandle<SettingsView>? Window { get; internal set; }

    public void SetDark(bool dark, Context<NotesSettings> cx)
    {
        if (Dark == dark) return;
        Dark = dark;
        cx.SetKitAppearance(dark ? ThemeAppearance.Dark : ThemeAppearance.Light);
        cx.Notify();
    }

    public void SetFontSize(float size, Context<NotesSettings> cx)
    {
        size = Math.Clamp(MathF.Round(size), MinFontSize, MaxFontSize);
        if (FontSize == size) return;
        FontSize = size;
        cx.Notify();
    }
}
