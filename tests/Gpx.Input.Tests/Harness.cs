namespace Gpx.Input.Tests;

static class Harness
{
    // "secondary" is cmd on macOS and ctrl elsewhere. Word motion and line start use host-specific bindings.
    public static readonly string Word = OperatingSystem.IsMacOS() ? "alt" : "ctrl";
    public static readonly string LineStart = OperatingSystem.IsMacOS() ? "cmd-left" : "home";

    public static TestAppContext OpenInput(out Entity<TextInput> fieldEntity, string text = "", string placeholder = "",
        Func<Div>? container = null, Action<TextInput>? configure = null, bool accessibility = false)
    {
        Entity<TextInput> input = null!;
        var cx = Open((_, ctx) =>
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
        fieldEntity = input;
        return cx;
    }

    // Configure the editor before setting its text so multiline fields retain line breaks.
    public static TestAppContext OpenEditor(out Entity<TextInput> fieldEntity, string text = "", Action<TextInput>? configure = null, float height = 30) =>
        OpenInput(out fieldEntity, container: () => Div().W(200).H(height), configure: field =>
        {
            configure?.Invoke(field);
            field.Model.SetText(text);
        });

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

    public static TestAppContext Open(Func<Window, Context<TestView>, IIntoElement> render, Size? size = null) =>
        TestView.Open(render, size ?? new Size(400, 300));
}
