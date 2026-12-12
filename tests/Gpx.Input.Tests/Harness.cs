namespace Gpx.Input.Tests;

static class Harness
{
    // "secondary" is cmd on macOS and ctrl elsewhere. Word motion and line start use host-specific bindings.
    public static readonly string Word = OperatingSystem.IsMacOS() ? "alt" : "ctrl";
    public static readonly string LineStart = OperatingSystem.IsMacOS() ? "cmd-left" : "home";

    public static (TestAppContext cx, Entity<TextInput> input) OpenInput(string text = "", string placeholder = "",
        Func<Div>? container = null, Action<TextInput>? configure = null, bool accessibility = false)
    {
        Entity<TextInput> input = null!;
        var (cx, _) = Open((_, ctx) =>
        {
            if (input is null)
            {
                input = TextInput.New(ctx, text, placeholder);
                configure?.Invoke(input.Read(ctx));
            }
            return (container?.Invoke() ?? Div().W(200).H(30)).Child(input);
        });
        if (accessibility) cx.Window!.AccessibilityActive = true;
        cx.Update(app => input.Read(app).FocusHandle.Focus(cx.Window!));
        cx.RunUntilParked();
        return (cx, input);
    }

    // Configure the editor before setting its text so multiline fields retain line breaks.
    public static (TestAppContext cx, Entity<TextInput> input) OpenEditor(string text = "", Action<TextInput>? configure = null, float height = 30) =>
        OpenInput(container: () => Div().W(200).H(height), configure: field =>
        {
            configure?.Invoke(field);
            field.Model.SetText(text);
        });

    public delegate void CaretCheck(string keys, int expected, string? message = null);

    public static CaretCheck CaretAfterKeys(TestAppContext cx, Entity<TextInput> input) => (keys, expected, message) =>
    {
        cx.SimulateKeystrokes(keys);
        Assert.Equal(expected, cx.Read(input).Model.Caret, message ?? $"after {keys}");
    };

    public static void OpenGrid(TestAppContext cx, Func<Div, Div> wire)
    {
        FocusHandle? focus = null;
        cx.OpenWindow(() => new TestView((_, ctx) =>
        {
            focus ??= ctx.FocusHandle().TabStop(true);
            return wire(Div().Id("grid").KeyContext(GridActions.KeyContext).Size(Length.Full).TrackFocus(focus));
        }));
        cx.SimulateWindowActivation(true);
        cx.Update(_ => focus!.Focus(cx.Window!));
        cx.RunUntilParked();
    }

    public static (TestAppContext cx, WindowHandle<TestView> h) Open(Func<Window, Context<TestView>, IIntoElement> render, Size? size = null)
    {
        TextInput.DefaultBlinkInterval = null; // deterministic frames
        var cx = TestAppContext.New(size ?? new Size(400, 300));
        var h = cx.OpenWindow(() => new TestView(render));
        cx.SimulateWindowActivation(true);
        return (cx, h);
    }
}
