// Include the sample attributes even when the suite runs in Release.
#define DEBUG
using Gpx.ComponentKit;
using Gpx.Headless;
using Gpx.Previewing;
using Gpx.Styling;
using Gpx.Testing;

namespace Gpx.DevTools.Tests;

static class PreviewTests
{
    sealed class Count { public int Value; }

    [Preview("Counter", Width = 340, Height = 180, Theme = ThemeAppearance.Dark)]
    static IIntoElement Sample(Window window, App app)
    {
        var count = window.UseState(app, () => new Count());
        return Kit.Button($"Count {count.Read(app).Value}").Id("count")
            .OnClick((_, _, a) => count.Update(a, (s, c) => { s.Value++; c.Notify(); }));
    }

    [Preview]
    static IIntoElement Broken() => throw new InvalidOperationException("Bad sample");

    static PreviewItem[] Items() => PreviewItem.Discover(typeof(PreviewTests).Assembly);

    static UiSession Open(string name, out PreviewView view)
    {
        var items = Items();
        var root = view = new PreviewView(items, name);
        return UiSession.OpenHeadless<PreviewView>((_, _) => root, out _, setup: root.ApplyTheme);
    }

    public static void Register(TestRegistry t) => t.Group("preview", t =>
    {
        t.Test("discovery orders factories and selects by type or file and line", () =>
        {
            var items = Items();
            Assert.SequenceEqual(new[] { "Broken", "Counter" }, items.Select(i => i.Label).ToArray());
            Assert.Equal(items[0], PreviewItem.Select(Items(), nameof(PreviewTests)));
            Assert.Equal(items[1], PreviewItem.Select(items, "PreviewTests.cs", items[1].Options.Line));
            Assert.Null(PreviewItem.Select(items, "Missing.cs"));
        });

        t.Test("each preview slot opens its window offset from the previous one", () =>
        {
            Assert.Equal(new Bounds(80, 80, 960, 640), PreviewItem.WindowBounds(null));
            Assert.Equal(new Bounds(80, 80, 960, 640), PreviewItem.WindowBounds("not a number"));
            Assert.Equal(new Bounds(112, 112, 960, 640), PreviewItem.WindowBounds("1"));
            Assert.Equal(new Bounds(80, 80, 960, 640), PreviewItem.WindowBounds("8"));
        });

        t.Test("live sample keeps state across theme and size changes", () =>
        {
            using var ui = Open("Sample", out _);
            ui.GetByRole(AccessibilityRole.Button, "Count 0").Click();
            ui.GetByRole(AccessibilityRole.Button, "Dark").Click();
            ui.GetByRole(AccessibilityRole.Button, "340 × 180").Click();
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Light")).ToBeVisible();
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "320 × 480")).ToBeVisible();
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Count 1")).ToBeVisible();
        });

        t.Test("failed factory leaves the picker usable", () =>
        {
            using var ui = Open("Broken", out _);
            ui.Expect(ui.GetByRole(AccessibilityRole.AlertDialog, "Bad sample")).ToBeVisible();
            ui.GetByRole(AccessibilityRole.Button, "Counter").Click();
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Count 0")).ToBeVisible();
        });

        t.Test("compiler diagnostic clears without losing the sample", () =>
        {
            using var cx = TestAppContext.New();
            var view = new PreviewView(Items(), "Sample");
            cx.OpenWindow(() => view);
            using var ui = UiSession.Headless(cx);
            ui.GetByRole(AccessibilityRole.Button, "Count 0").Click();
            view.Diagnostic = "error CS1002: ; expected";
            cx.Window!.Refresh();
            ui.Expect(ui.GetByRole(AccessibilityRole.AlertDialog, view.Diagnostic)).ToBeVisible();
            view.Diagnostic = null;
            cx.Window.Refresh();
            ui.Expect(ui.GetByRole(AccessibilityRole.AlertDialog)).ToHaveCount(0);
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Count 1")).ToBeVisible();
        });
    });
}
