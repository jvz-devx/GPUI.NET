using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class ClosedWindowFocusTests
{
    public static void Register(TestRegistry tests) => tests.Test("focusing a closed window throws before changing focus", () =>
    {
        using var test = TestAppContext.New();
        var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
        var focus = test.App.FocusHandle();
        window.Close();
        var generation = window.FocusGeneration;

        Assert.Throws<ObjectDisposedException>(() => window.Focus(focus));
        Assert.Null(window.FocusedHandle);
        Assert.Equal(generation, window.FocusGeneration);
    });
}
