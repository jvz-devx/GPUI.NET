// Headless UI tests for examples/Inbox. Every test opens a fresh app (5,000 generated messages), finds controls by role and
// accessible name, and drives them through the window's own input path.
using Gpx;
using Gpx.ComponentKit;
using Gpx.Testing;
using InboxExample;
using InboxUiTests;
using R = Gpx.AccessibilityRole;

return TestRunner.Run("InboxUiTests", args, InboxTests.List, InboxTests.Detail, InboxTests.Toolbar, InboxTests.Dialogs, InboxStutter.Register);

static class InboxTests
{
    static void Case(TestRegistry t, string name, Action<InboxHarness> body) => t.Test(name, () =>
    {
        using var h = new InboxHarness(name);
        h.Ui.Run(() => body(h));
    });

    public static void List(TestRegistry t) => t.Group("list", t =>
    {
        Case(t, "5,000 messages, only the visible rows are in the tree, and rows have different heights", h =>
        {
            Assert.Equal(Mailbox.DefaultCount, h.Mail.Count);
            h.Ui.Expect(h.Status(Mailbox.DefaultCount)).ToBeVisible();
            var rows = h.Ui.Frame().Nodes.Where(n => n.Role == R.ListItem).ToList();
            Assert.True(rows.Count is > 4 and < 40, $"expected a window of rows, got {rows.Count}");
            var heights = rows.Select(n => MathF.Round(n.Bounds.Height)).Distinct().Count();
            Assert.True(heights >= 2, $"one-line and preview rows differ in height: {string.Join(", ", rows.Select(n => n.Bounds.Height))}");
            // Day headers are rows of the list too (text, no list item).
            Assert.True(h.View.Rows.Count > h.Mail.Count, "the list has day headers");
        });

        Case(t, "scrollbar pages and drags to the last message without selecting a row", h =>
        {
            var selected = h.Selected;
            var b = h.List.Element().Bounds;
            float x = b.Right - 6;
            var w = h.Main.Window;
            h.Cx.SimulateClick(new Point(x, b.Center.Y), window: w);
            Assert.Equal(selected.Id, h.View.SelectedId);
            Assert.True(h.View.List.VisibleRange.Start > 0, "track paged down");
            h.Cx.SimulateMouseDown(new Point(x, b.Top + 10), window: w);
            h.Cx.SimulateMouseMove(new Point(x, b.Bottom), MouseButton.Left, window: w);
            h.Cx.SimulateMouseUp(new Point(x, b.Bottom), window: w);
            Assert.Equal(selected.Id, h.View.SelectedId);
            h.Ui.Expect(h.Item(h.View.Rows[^1].Message!)).ToBeVisible();
        });

        Case(t, "clicking a message selects it, shows it in the detail pane and marks it read", h =>
        {
            var m = h.First(x => x.Unread && x.Id != h.View.SelectedId);
            h.Open(m);
            h.Ui.Expect(h.Item(m)).ToBeSelected();
            Assert.Equal(m.Id, h.View.SelectedId);
            Assert.False(m.Unread, "opening a message marks it read");
            h.Ui.Expect(h.Detail.GetByText(m.Subject, exact: true)).ToBeVisible();
        });

        Case(t, "Down and Up move the selection past day headers and keep it in view", h =>
        {
            var first = h.Selected;
            h.Ui.Expect(h.Item(first)).ToBeSelected();
            for (int i = 0; i < 40; i++) h.Ui.Keyboard.Press("down");
            var moved = h.Selected;
            Assert.NotEqual(first.Id, moved.Id);
            h.Ui.Expect(h.Item(moved)).ToBeVisible();
            h.Ui.Expect(h.Item(moved)).ToBeSelected();
            for (int i = 0; i < 40; i++) h.Ui.Keyboard.Press("up");
            Assert.Equal(first.Id, h.Selected.Id);
            h.Ui.Expect(h.Item(first)).ToBeVisible();
        });

        Case(t, "the filter narrows the list by sender, subject or text", h =>
        {
            h.Filter.Fill("Grace");
            int count = h.Mail.All.Count(m => m.Subject.Contains("Grace", StringComparison.OrdinalIgnoreCase)
                || m.From.Name.Contains("Grace", StringComparison.OrdinalIgnoreCase) || m.Body.Contains("Grace", StringComparison.OrdinalIgnoreCase));
            Assert.True(count is > 0 and < Mailbox.DefaultCount, count.ToString());
            h.Ui.Expect(h.Status(count)).ToBeVisible();
            var item = h.Items.First();
            h.Ui.Expect(item).ToHaveAccessibleName(new System.Text.RegularExpressions.Regex("Grace Hopper$"));
            h.Filter.Fill("no such message anywhere");
            h.Ui.Expect(h.Status(0)).ToBeVisible();
            h.Ui.Expect(h.Items).ToHaveCount(0);
        });
    });

    public static void Detail(TestRegistry t) => t.Group("detail", t =>
    {
        Case(t, "a message with a photo shows the image decoded from the embedded PNG", h =>
        {
            var m = h.First(x => x.Photo is not null);
            h.Open(m);
            h.Ui.Expect(h.Detail.GetByRole(R.Image, "Photo")).ToBeVisible();
            Assert.Equal(ImageLoadState.Loaded, h.Cx.App.ImageState(ImageSource.Path(m.Photo!)));
            Assert.Equal(ImageLoadState.Loaded, h.Cx.App.ImageState(ImageSource.Path(m.From.Avatar)));
        });

        Case(t, "icons come from the embedded SVGs", h =>
        {
            Assert.True(h.SvgRasterizations > 0, "the toolbar and rows draw SVG icons");
            Assert.NotNull(h.Cx.App.LoadAsset("icons/star.svg"));
            Assert.Equal(7, h.Cx.App.AssetSource!.List("icons/").Count);
        });

        Case(t, "the star button stars the message and the row shows it", h =>
        {
            var m = h.First(x => !x.Starred);
            h.Open(m);
            h.Detail.GetByRole(R.Button, "Star").Click();
            Assert.True(m.Starred, "starred");
            h.Ui.Expect(h.Detail.GetByRole(R.Button, "Remove star")).ToBeVisible();
        });
    });

    public static void Toolbar(TestRegistry t) => t.Group("toolbar", t =>
    {
        Case(t, "the sort menu orders the list oldest first", h =>
        {
            h.Ui.GetByRole(R.Button, "Sort: Newest").Click();
            h.Ui.GetByRole(R.MenuItem, "Oldest first").Click();
            Assert.Equal(SortOrder.Oldest, h.View.Order);
            var oldest = h.Mail.All.MinBy(m => m.Received)!;
            Assert.Equal(oldest.Id, h.View.Rows.First(r => r.Message is not null).Message!.Id);
            h.Ui.Expect(h.Ui.GetByRole(R.Button, "Sort: Oldest")).ToBeVisible();
        });

        Case(t, "the filters popover shows only unread messages", h =>
        {
            h.Ui.GetByRole(R.Button, "Filters").Click();
            h.Ui.GetByRole(R.Switch, "Unread only").Click();
            int unread = h.Mail.All.Count(m => m.Unread);
            h.Ui.Expect(h.Status(unread)).ToBeVisible();
            Assert.True(h.View.Rows.All(r => r.Message is null || r.Message.Unread));
        });

        Case(t, "the theme switch turns the app dark", h =>
        {
            h.Ui.GetByRole(R.Switch, "Dark").Click();
            h.Ui.Expect(h.Ui.GetByRole(R.Switch, "Dark")).ToBeChecked();
            Assert.True(h.View.Dark);
            Assert.True(h.Cx.App.KitTheme().Colors.Background == KitTheme.Dark.Colors.Background, "the app theme is dark");
        });
    });

    public static void Dialogs(TestRegistry t) => t.Group("dialogs", t =>
    {
        Case(t, "compose: Send is disabled until there is a recipient, then sends and closes", h =>
        {
            h.Ui.GetByRole(R.Button, "Compose").Click();
            var dialog = h.Ui.GetByRole(R.Dialog, "New message");
            h.Ui.Expect(dialog).ToBeVisible();
            var send = dialog.GetByRole(R.Button, "Send");
            h.Ui.Expect(send).ToBeDisabled();
            dialog.GetByLabel("To").Fill("ada@example.com");
            dialog.GetByLabel("Subject").Fill("Hi");
            h.Ui.Expect(send).ToBeEnabled();
            send.Click();
            h.Ui.Expect(dialog).ToBeHidden();
            h.Ui.Expect(h.Ui.GetByText("Sent to ada@example.com", exact: true)).ToBeVisible();
        });

        Case(t, "reply fills in the sender and the subject", h =>
        {
            var m = h.Selected;
            h.Detail.GetByRole(R.Button, "Reply").Click();
            var dialog = h.Ui.GetByRole(R.Dialog, "New message");
            h.Ui.Expect(dialog.GetByLabel("To")).ToHaveValue(m.From.Email);
            h.Ui.Expect(dialog.GetByLabel("Subject")).ToHaveValue("Re: " + m.Subject);
            h.Ui.Keyboard.Press("escape");
            h.Ui.Expect(dialog).ToBeHidden();
        });

        Case(t, "delete from the context menu asks first, then removes the message and selects the next", h =>
        {
            var m = h.Selected;
            h.Ui.GetByRole(R.Group, "Message actions").Click(new ClickOptions { Button = MouseButton.Right });
            h.Ui.GetByRole(R.MenuItem, "Delete…").Click();
            var confirm = h.Ui.GetByRole(R.AlertDialog, "Delete message");
            h.Ui.Expect(confirm).ToBeVisible();
            confirm.GetByRole(R.Button, "Cancel").Click();
            Assert.Equal(Mailbox.DefaultCount, h.Mail.Count);
            h.Detail.GetByRole(R.Button, "Delete").Click();
            h.Ui.GetByRole(R.AlertDialog, "Delete message").GetByRole(R.Button, "Delete").Click();
            Assert.Equal(Mailbox.DefaultCount - 1, h.Mail.Count);
            Assert.True(h.View.SelectedId is { } next && next != m.Id, "the next message is selected");
            h.Ui.Expect(h.Status(Mailbox.DefaultCount - 1)).ToBeVisible();
        });
    });
}
