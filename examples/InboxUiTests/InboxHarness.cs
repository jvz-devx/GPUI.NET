using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using InboxExample;
using R = Gpx.AccessibilityRole;

namespace InboxUiTests;

/// <summary>Inbox opened headless: the app context, a session on the main window and the mailbox.</summary>
sealed class InboxHarness : IDisposable
{
    public readonly TestAppContext Cx;
    public readonly UiSession Ui;
    public readonly WindowHandle<InboxView> Main;
    public int SvgRasterizations;

    public InboxHarness(string test, Size? size = null)
    {
        TextInput.DefaultBlinkInterval = null;
        Cx = TestAppContext.New(size ?? new Size(1180, 760));
        try
        {
            // Headless has no SVG renderer: draw every icon as an opaque square of the asked size.
            Cx.Platform.SvgRasterizer = (_, s) =>
            {
                SvgRasterizations++;
                var pixels = new byte[s.Width * s.Height * 4];
                Array.Fill(pixels, (byte)255);
                return new RgbaImage(s.Width, s.Height, pixels);
            };
            Cx.Update(InboxApp.Bind);
            Main = Cx.Update(app => InboxApp.Open(app));
            Ui = UiSession.Headless(Cx, Main.Window, Options(test));
        }
        catch { Cx.Dispose(); throw; }
    }

    public static UiTestOptions Options(string test)
    {
        var dir = Environment.GetEnvironmentVariable("GPX_TESTING_ARTIFACTS");
        return new UiTestOptions
        {
            TestName = "inbox-" + test,
            ArtifactsDirectory = dir is { Length: > 0 } ? dir : Path.Combine(AppContext.BaseDirectory, "ui-artifacts"),
            Artifacts = ArtifactPolicy.OnFailure,
        };
    }

    public InboxView View => Main.Read(Cx.App);
    public Mailbox Mail => View.Mail;
    public Message Selected => Mail.Get(View.SelectedId ?? throw new AssertionException("nothing selected"));

    public Locator List => Ui.GetByRole(R.List, "Messages");
    public Locator Items => List.GetByRole(R.ListItem);
    public Locator Filter => Ui.GetByLabel("Filter messages");
    public Locator Detail => Ui.GetByRole(R.Group, "Message");
    public Locator Item(Message m) => List.GetByRole(R.ListItem, m.Subject + ", " + m.From.Name);
    public Locator Status(int shown) => Ui.GetByText($"{shown:N0} of {Mail.Count:N0} messages", exact: true);

    /// <summary>The first message (in list order) that matches.</summary>
    public Message First(Func<Message, bool> match) => View.Rows.Select(r => r.Message).First(m => m is not null && match(m))!;

    /// <summary>Scrolls the list until the message's row is drawn, then clicks it.</summary>
    public void Open(Message m)
    {
        int index = View.Rows.Select((r, i) => (r, i)).First(p => p.r.Message?.Id == m.Id).i;
        Cx.Update(_ => View.List.ScrollToRevealItem(index));
        Main.Window.Refresh();
        Cx.RunUntilParked();
        Item(m).Click();
    }

    public void Dispose()
    {
        Ui.Dispose();
        Cx.Dispose();
    }
}
