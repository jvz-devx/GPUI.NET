// The settings window. It edits the same NotesSettings entity the main window observes, so changes show there at once.
using Gpx;
using Gpx.ComponentKit;

namespace NotesExample;

public sealed class SettingsView : IRender<SettingsView>
{
    [Preview("Notes settings", Width = 420, Height = 300)]
    static IIntoElement Settings(Window window, App app)
    {
        var settings = window.UseState(app, () => new NotesSettings());
        return window.UseState<SettingsView>(app, (w, c) => new SettingsView(settings, w, c));
    }

    readonly Entity<NotesSettings> _settings;
    readonly FocusHandle _focus;

    public SettingsView(Entity<NotesSettings> settings, Window window, Context<SettingsView> cx)
    {
        _settings = settings;
        _focus = cx.FocusHandle();
        cx.Observe(settings, (_, _, c) => c.Notify());
        window.Focus(_focus);
    }

    public IIntoElement Render(Window window, Context<SettingsView> cx)
    {
        var s = _settings.Read(cx);
        var settings = _settings;
        return Kit.Root(Ui.Div().Id("settings").KeyContext(NotesKeys.SettingsContext).TrackFocus(_focus)
            .OnAction(cx.Listener<CloseWindow>((_, _, w, _) => w.Close()))
            .SizeFull().Flex().FlexCol().Gap(16).P(16)
            .Child(Ui.Div().FontWeight(FontWeight.Semibold).Child("Settings"))
            .Child(Kit.Switch("dark", s.Dark).Label("Dark theme")
                .OnChange((on, _, app) => settings.Update(app, (m, c) => m.SetDark(on, c))))
            .Child(Ui.Div().Child($"Editor font size: {s.FontSize:0} px"))
            .Child(Kit.Slider("font-size", s.FontSize).Range(NotesSettings.MinFontSize, NotesSettings.MaxFontSize).Step(1)
                .AriaLabel("Editor font size").ValueText(v => $"{v:0} px")
                .OnChange((v, _, app) => settings.Update(app, (m, c) => m.SetFontSize((float)v, c))))
            .Child(Ui.Div().Flex().FlexRow().JustifyEnd()
                .Child(Kit.Button("Close").Id("close-settings").OnClick((_, w, _) => w.Close()))));
    }
}
