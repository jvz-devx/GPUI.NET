using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using NotesExample;
using R = Gpx.AccessibilityRole;

namespace NotesUiTests;

/// <summary>Notes opened headless: the app context (for the file dialog stub and the window close button), a session on the
/// main window, the shared entities and a temporary folder for files.</summary>
sealed class NotesHarness : IDisposable
{
    public readonly TestAppContext Cx;
    public readonly UiSession Ui;
    public readonly WindowHandle<NotesView> Main;
    public readonly Entity<NotesStore> Store;
    public readonly Entity<NotesSettings> Settings;
    public readonly string Folder;

    public NotesHarness(string test)
    {
        Folder = Directory.CreateTempSubdirectory("notes-ui-").FullName;
        TextInput.DefaultBlinkInterval = null;
        Cx = TestAppContext.New(new Size(1000, 700));
        try
        {
            Cx.Update(NotesKeys.Bind);
            var folder = Folder;
            (Main, Store, Settings) = Cx.Update(app => NotesApp.Open(app, () => folder));
            Ui = UiSession.Headless(Cx, Main.Window, Options(test));
        }
        catch { Cx.Dispose(); throw; }
    }

    public static UiTestOptions Options(string test)
    {
        var dir = Environment.GetEnvironmentVariable("GPX_TESTING_ARTIFACTS");
        return new UiTestOptions
        {
            TestName = "notes-" + test,
            ArtifactsDirectory = dir is { Length: > 0 } ? dir : Path.Combine(AppContext.BaseDirectory, "ui-artifacts"),
            Artifacts = ArtifactPolicy.OnFailure,
        };
    }

    public NotesView View => Main.Read(Cx.App);
    public NotesStore S => Store.Read(Cx.App);
    public NotesSettings Prefs => Settings.Read(Cx.App);
    public string EditorText => View.Editor.Read(Cx.App).Text;
    public bool Dirty => View.IsDirty(Cx.App);

    public Locator List => Ui.GetByRole(R.List, "Notes");
    public Locator Editor => Ui.GetByLabel("Note");
    public Locator SearchField => Ui.GetByLabel("Search notes");
    public Locator Confirm => Ui.GetByRole(R.AlertDialog, "Unsaved changes");
    public Locator Item(string title) => List.GetByRole(R.ListItem, title);

    /// <summary>A headless session on the open settings window.</summary>
    public UiSession SettingsSession()
    {
        var handle = Prefs.Window ?? throw new AssertionException("the settings window is not open");
        return UiSession.Headless(Cx, handle.Window, Options("settings"));
    }

    public void Dispose()
    {
        Ui.Dispose();
        Cx.Dispose();
        try { Directory.Delete(Folder, true); } catch (IOException) { }
    }
}
