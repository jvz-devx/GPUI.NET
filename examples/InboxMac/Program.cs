using Gpx.Desktop;
using InboxExample;

DesktopApp.Run(cx =>
{
    InboxApp.Bind(cx);
    var main = InboxApp.Open(cx);
    cx.OnWindowClosed((app, id) => { if (id == main.Id) app.Quit(); });
    if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
});
