using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 3.3.4 (GPUI: Window::prompt, App::set_prompt_builder, window/prompts.rs).
static class PromptTests
{
    sealed class Page : IRender<Page>
    {
        public int Downs;
        public FocusHandle? Field;
        public IIntoElement Render(Window window, Context<Page> cx)
        {
            Field ??= cx.FocusHandle();
            return Ui.Div().Id("page").SizeFull().Bg(Rgba.FromRgb(0xff0000)).OnMouseDown(MouseButton.Left, (_, _, _) => Downs++)
                .Child(Ui.Div().Id("field").W(40).H(20).TrackFocus(Field));
        }
    }

    sealed class Custom : IRender<Custom>, IEventEmitter<PromptResponse>
    {
        public required string Text;
        public required FocusHandle Focus;
        public IIntoElement Render(Window window, Context<Custom> cx) => Ui.Div().Id("custom").TrackFocus(Focus).W(100).H(30).Child(Text);
    }

    static (TestAppContext Cx, WindowHandle<Page> H, Window W, Entity<Page> Page) Open()
    {
        var cx = TestAppContext.New(new Size(400, 300));
        var h = cx.OpenWindow(() => new Page());
        var w = h.Window;
        w.CollectInputNodes = true;
        cx.RunUntilParked();
        cx.Update(app => cx.Read(h.RootView).Field!.Focus(w));
        cx.RunUntilParked();
        return (cx, h, w, h.RootView);
    }

    static Bounds[] Buttons(Window w) => w.InputSnapshot().Nodes
        .Where(n => n.Id?.ToString()?.Contains("gpx-prompt-button") == true)
        .Select(n => n.Bounds).OrderBy(b => b.Top).ToArray();

    static Point Center(Bounds b) => new(b.Left + b.Width / 2, b.Top + b.Height / 2);

    public static void Register(TestRegistry t) => t.Group("prompt", t =>
    {
        t.Test("window.Prompt without a native dialog draws the in-window prompt over the root, blocks the mouse behind it, takes focus, and a click answers and restores focus", () =>
        {
            var (cx, h, w, page) = Open();
            using var _ = cx;
            var field = cx.Read(page).Field!;
            Task<int> task = null!;
            cx.Update(app => task = w.Prompt(PromptLevel.Warning, "Discard changes?", "This cannot be undone.",
                PromptButton.Ok("Discard"), PromptButton.Cancel("Keep"), "Later"));
            cx.RunUntilParked();
            Assert.True(w.HasActivePrompt, "prompt active");
            Assert.False(task.IsCompleted, "waits for an answer");
            Assert.False(field.IsFocused(w), "focus moved to the prompt");
            var px = cx.Capture(w)!.GetPixel(5, 5);
            Assert.True(MathF.Abs(px.R - 0.7f) < 0.06f && MathF.Abs(px.G - 0.3f) < 0.06f, $"backdrop dims the red page (0.5 grey at 60%), got {px}");
            var buttons = Buttons(w);
            Assert.Equal(3, buttons.Length, "one hit-testable button per answer");
            Assert.True(buttons[0].Left > 50 && buttons[0].Left + buttons[0].Width < 350, $"card is centered: {buttons[0]}");

            cx.SimulateClick(new Point(5, 5));
            Assert.Equal(0, cx.Read(page).Downs, "backdrop blocks clicks to the page");
            Assert.False(task.IsCompleted, "a backdrop click is not an answer");

            cx.SimulateClick(Center(buttons[2]));
            cx.RunUntilParked();
            Assert.True(task.IsCompletedSuccessfully, "answered");
            Assert.Equal(2, task.Result, "index of the clicked button");
            Assert.False(w.HasActivePrompt, "prompt removed");
            Assert.True(field.IsFocused(w), "focus is back on the element that had it");
            Assert.Equal(0, Buttons(w).Length, "prompt no longer drawn");
            var after = cx.Capture(w)!.GetPixel(5, 5);
            Assert.True(after.R > 0.95f && after.G < 0.05f, $"page undimmed, got {after}");
            cx.SimulateClick(new Point(5, 5));
            Assert.Equal(1, cx.Read(page).Downs, "page gets clicks again");
        });

        t.Test("in-window prompt keys: Enter picks the first Ok button, Escape the Cancel button; no Cancel button ignores Escape", () =>
        {
            var (cx, h, w, page) = Open();
            using var _ = cx;
            Task<int> a = null!, b = null!, c = null!;
            cx.Update(app => a = w.Prompt(PromptLevel.Info, "Save?", null, "Other", PromptButton.Ok("Save"), PromptButton.Cancel("Cancel")));
            cx.RunUntilParked();
            cx.SimulateKeystrokes("enter"); cx.RunUntilParked();
            Assert.Equal(1, a.Result, "Enter = Ok button");
            cx.Update(app => b = w.Prompt(PromptLevel.Info, "Save?", null, "Other", PromptButton.Ok("Save"), PromptButton.Cancel("Cancel")));
            cx.RunUntilParked();
            cx.SimulateKeystrokes("escape"); cx.RunUntilParked();
            Assert.Equal(2, b.Result, "Escape = Cancel button");
            cx.Update(app => c = w.Prompt(PromptLevel.Critical, "Failed", null, "Retry", "Quit"));
            cx.RunUntilParked();
            cx.SimulateKeystrokes("escape"); cx.RunUntilParked();
            Assert.False(c.IsCompleted, "no Cancel button: Escape does nothing");
            cx.SimulateKeystrokes("enter"); cx.RunUntilParked();
            Assert.Equal(0, c.Result, "no Ok button: Enter = first button");
            Assert.True(cx.Read(page).Field!.IsFocused(w), "focus restored after keyboard answers");
        });

        t.Test("in-window prompt accessibility: a dialog (alert dialog for Critical) named by the message with one button per answer; the button action answers", () =>
        {
            var (cx, h, w, page) = Open();
            using var _ = cx;
            w.AccessibilityActive = true;
            Task<int> task = null!;
            cx.Update(app => task = w.Prompt(PromptLevel.Critical, "Disk full", "Free some space.", "Retry", PromptButton.Cancel("Quit")));
            cx.RunUntilParked();
            var tree = w.AccessibilityTree;
            var dlg = tree.Nodes.Single(n => n.Role == AccessibilityRole.AlertDialog);
            Assert.Equal(("Disk full", "Free some space."), (dlg.Label, dlg.Description), "dialog name and description");
            Assert.True(dlg.Focused, "the dialog has focus");
            var buttons = tree.Nodes.Where(n => n.Role == AccessibilityRole.Button && n.Parent == dlg.Index).Select(n => n.Label).ToArray();
            Assert.Equal("Retry,Quit", string.Join(",", buttons), "one button per answer, in order");
            var quit = tree.Nodes.Single(n => n.Label == "Quit");
            Assert.True(w.PerformAccessibilityAction(quit.Id, AccessibilityAction.Click, cx.App), "button action handled");
            cx.RunUntilParked();
            Assert.Equal(1, task.Result, "answered through the accessibility action");
            cx.Update(app => task = w.Prompt(PromptLevel.Info, "Hi", null, "Ok"));
            cx.RunUntilParked();
            Assert.True(w.AccessibilityTree.Nodes.Any(n => n.Role == AccessibilityRole.Dialog && n.Label == "Hi"), "Info/Warning: plain dialog role");
        });

        t.Test("a platform with a native prompt gets the request and answers it; no in-window prompt is drawn", () =>
        {
            var (cx, h, w, page) = Open();
            using var _ = cx;
            var hw = cx.PlatformWindow(w);
            hw.PromptResponder = (level, msg, detail, answers) => Task.FromResult(answers.Count - 1);
            Task<int> task = null!;
            cx.Update(app => task = w.Prompt(PromptLevel.Critical, "Disk full", "Free some space.", "Retry", PromptButton.Cancel("Quit")));
            cx.RunUntilParked();
            Assert.Equal(1, task.Result, "native answer");
            Assert.False(w.HasActivePrompt, "no in-window prompt");
            Assert.Equal(1, hw.NativePrompts.Count, "native prompt shown once");
            var np = hw.NativePrompts[0];
            Assert.Equal((PromptLevel.Critical, "Disk full", "Free some space."), (np.Level, np.Message, np.Detail), "level, message, detail passed through");
            Assert.True(np.Answers[1].IsCancel && np.Answers[0].Label == "Retry", "buttons passed through with kinds");
            // A custom builder wins over the native dialog (GPUI: PromptBuilder::Custom skips platform_window.prompt).
            cx.Update(app => app.SetPromptBuilder(FallbackPrompt.Builder));
            cx.Update(app => task = w.Prompt(PromptLevel.Info, "Hi", null, "Ok"));
            cx.RunUntilParked();
            Assert.True(w.HasActivePrompt && hw.NativePrompts.Count == 1, "FallbackPrompt.Builder forces the in-window prompt");
            cx.SimulateKeystrokes("enter"); cx.RunUntilParked();
            Assert.Equal(0, task.Result, "answered in-window");
            cx.Update(app => app.ResetPromptBuilder());
            cx.Update(app => task = w.Prompt(PromptLevel.Info, "Hi", null, "Ok", "No"));
            cx.RunUntilParked();
            Assert.True(!w.HasActivePrompt && hw.NativePrompts.Count == 2 && task.Result == 1, "reset: native again");
        });

        t.Test("custom prompt builder renders its own view; its PromptResponse answers; a new prompt cancels the old one; closing the window cancels", () =>
        {
            var (cx, h, w, page) = Open();
            using var _ = cx;
            Entity<Custom>? view = null;
            (PromptLevel, string, string?, int)? seen = null;
            cx.Update(app => app.SetPromptBuilder((level, msg, detail, answers, handle, win, a) =>
            {
                seen = (level, msg, detail, answers.Count);
                var focus = a.FocusHandle();
                view = a.New(() => new Custom { Text = msg, Focus = focus });
                return handle.WithView(view, focus, win, a);
            }));
            Task<int> first = null!, second = null!;
            cx.Update(app => first = w.Prompt(PromptLevel.Warning, "First", "d", "A", "B"));
            cx.RunUntilParked();
            Assert.Equal((PromptLevel.Warning, "First", "d", 2), seen!.Value, "builder got the request");
            Assert.True(w.InputSnapshot().Nodes.Any(n => n.Id?.ToString()?.Contains("custom") == true), "custom view drawn");
            Assert.True(cx.Read(view!).Focus.IsFocused(w), "custom view focused");
            var firstView = view!;
            cx.Update(app => second = w.Prompt(PromptLevel.Info, "Second", null, "X", "Y"));
            cx.RunUntilParked();
            Assert.True(first.IsCanceled, "replaced prompt's Task is cancelled");
            cx.Update(app => firstView.Update(app, (_, c) => c.Emit(new PromptResponse(0))));
            cx.RunUntilParked();
            Assert.True(w.HasActivePrompt && !second.IsCompleted, "the replaced view's late answer is ignored");
            cx.Update(app => view!.Update(app, (_, c) => c.Emit(new PromptResponse(1))));
            cx.RunUntilParked();
            Assert.Equal(1, second.Result, "custom view's PromptResponse answers");
            Assert.False(w.HasActivePrompt, "removed");
            Task<int> third = null!;
            cx.Update(app => third = w.Prompt(PromptLevel.Info, "Third", null, "Z"));
            cx.RunUntilParked();
            cx.Update(app => w.Close());
            cx.RunUntilParked();
            Assert.True(third.IsCanceled, "closing the window cancels its prompt");
        });
    });
}
