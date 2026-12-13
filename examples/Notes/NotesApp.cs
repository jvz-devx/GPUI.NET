// Composition shared by the desktop hosts and the UI tests: the shared entities, the main window and the settings window.
using Gpx;

namespace NotesExample;

public static class NotesApp
{
    public const int NoteCount = 10_000;

    /// <summary>Creates the shared store and settings and opens the main window.</summary>
    /// <param name="folder">The folder the file dialogs start in.</param>
    public static (WindowHandle<NotesView> Main, Entity<NotesStore> Store, Entity<NotesSettings> Settings) Open(App cx, Func<string> folder,
        WindowOptions? options = null)
    {
        var store = cx.New(() => NotesStore.Generated(NoteCount));
        var settings = cx.New(() => new NotesSettings());
        var main = cx.OpenWindow(options ?? new WindowOptions { Title = "Notes", Bounds = new Bounds(120, 100, 1000, 700) },
            (w, c) => c.New<NotesView>(vc => new NotesView(store, settings, folder, w, vc)));
        return (main, store, settings);
    }

    /// <summary>Closing the main window closes the settings window and quits the app.</summary>
    public static Subscription QuitWithMainWindow(App cx, WindowHandle<NotesView> main, Entity<NotesSettings> settings) =>
        cx.OnWindowClosed((app, id) =>
        {
            if (id != main.Id) return;
            if (settings.Read(app).Window is { IsOpen: true } s) s.Window.Close();
            app.Quit();
        });

    /// <summary>Opens the settings window, or brings the open one to the front.</summary>
    public static void OpenSettings(App cx, Entity<NotesSettings> settings)
    {
        if (settings.Read(cx).Window is { IsOpen: true } open)
        {
            open.Window.Activate();
            return;
        }
        var handle = cx.OpenWindow(new WindowOptions { Title = "Notes settings", Bounds = new Bounds(200, 160, 420, 320) },
            (w, c) => c.New<SettingsView>(vc => new SettingsView(settings, w, vc)));
        settings.Update(cx, (s, _) => s.Window = handle);
    }
}
