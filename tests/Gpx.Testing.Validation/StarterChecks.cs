namespace Gpx.Testing.Validation;

static class StarterChecks
{
    sealed class Counter : IRender<Counter>
    {
        public IIntoElement Render(Window window, Context<Counter> context) => Ui.Div().Child("0");
    }

    public static void Register(TestRegistry tests) => tests.Test("OpenHeadless XML starter compiles and owns a view", () =>
    {
        using var ui = UiSession.OpenHeadless<Counter>((w, c) => new Counter(), out var view, new() { TestName = "counter" });
        Assert.Equal(UiTestMode.Headless, ui.Mode);
        Assert.NotNull(view.Read(ui.App));
    });
}
