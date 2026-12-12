namespace Gpx.Testing;

/// <summary>Single-view test host shared by input and Kit. The caller owns the returned context.</summary>
sealed class TestView(Func<Window, Context<TestView>, IIntoElement> render) : IRender<TestView>
{
    public IIntoElement Render(Window window, Context<TestView> cx) => render(window, cx);

    public delegate void KeyCheck<T>(string keys, T expected, string? message = null);

    public static KeyCheck<T> AfterKeys<T>(TestAppContext cx, Func<T> read) => (keys, expected, message) =>
    {
        cx.SimulateKeystrokes(keys);
        Assert.Equal(expected, read(), message ?? $"after {keys}");
    };

    public static TestAppContext Open(Func<Window, Context<TestView>, IIntoElement> render, Size size)
    {
        TextInput.DefaultBlinkInterval = null;
        var cx = TestAppContext.New(size);
        try
        {
            cx.OpenWindow(() => new TestView(render));
            cx.SimulateWindowActivation(true);
            return cx;
        }
        catch
        {
            cx.Dispose();
            throw;
        }
    }
}
