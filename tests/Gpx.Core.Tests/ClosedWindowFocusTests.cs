using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class ClosedWindowFocusTests
{
    // a43cfc1: Focus on a closed window set the focus, bumped FocusGeneration and ran focus bookkeeping on a dead window.
    public static void Register(TestRegistry tests) => tests.Test("regress/focus: focusing a closed window throws and leaves its focus unchanged", () =>
        Prop.ForAll(g => (Handles: g.Int(1, 4), Before: g.List(0, 4, g => g.Int(0, 3)), After: g.List(1, 4, g => g.Int(0, 3))), c =>
        {
            using var test = TestAppContext.New();
            var handles = Enumerable.Range(0, c.Handles).Select(_ => test.App.FocusHandle()).ToArray();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Children(handles.Select(h => Ui.Div().Size(4).TrackFocus(h))))).Window;
            foreach (int index in c.Before)
            {
                window.Focus(handles[index % c.Handles]);
                test.RunUntilParked();
            }
            window.Close();
            var (focused, generation) = (window.FocusedHandle, window.FocusGeneration);
            foreach (int index in c.After)
            {
                Assert.Throws<ObjectDisposedException>(() => window.Focus(handles[index % c.Handles]));
                Assert.Equal(focused, window.FocusedHandle);
                Assert.Equal(generation, window.FocusGeneration);
            }
            if (c.Before.Count == 0) Assert.Null(window.FocusedHandle);
        }, cases: 100));
}
