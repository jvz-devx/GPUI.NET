using Gpx.Desktop;
using NotesExample;

DesktopApp.Run(cx =>
{
    NotesKeys.Bind(cx);
    var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    var (main, _, settings) = NotesApp.Open(cx, () => documents);
    NotesApp.QuitWithMainWindow(cx, main, settings);
    if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
});
