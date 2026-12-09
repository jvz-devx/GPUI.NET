using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>Line captures record the shaped lines a scope used so a cached view can keep them in the line cache while it
/// replays. A scope that shapes nothing ends with no capture (null), which retains and attaches exactly what an empty capture
/// did: nothing.</summary>
static class TextLineCaptureTests
{
    public static void Register(TestRegistry tests) => tests.Group("text line captures", tests =>
    {
        tests.Test("nested empty captures end as null and attach nothing", () =>
        {
            var (text, _) = Create();
            var outerScope = text.BeginLineCapture();
            Assert.Null(outerScope);
            var innerScope = text.BeginLineCapture();
            Assert.Null(text.EndLineCapture(innerScope));
            text.RetainLines(null);
            Assert.Null(text.EndLineCapture(outerScope));
        });

        tests.Test("nested captures keep the lines shaped inside them while retained", () =>
        {
            var (text, font) = Create();
            var outerScope = text.BeginLineCapture();
            var innerScope = text.BeginLineCapture();
            Layout(text, font, "inner");
            var inner = text.EndLineCapture(innerScope);
            var emptyScope = text.BeginLineCapture();
            var empty = text.EndLineCapture(emptyScope);
            Layout(text, font, "outer");
            var outer = text.EndLineCapture(outerScope);
            Assert.Null(empty);
            Assert.NotNull(inner);
            Assert.NotNull(outer);
            Assert.Equal(1, inner!.Keys!.Count);
            Assert.Equal(1, outer!.Keys!.Count);
            Assert.True(outer.Children is [var child] && ReferenceEquals(child, inner), "only the non-empty inner capture is attached");
            text.FinishFrame(paintOnly: false);

            for (int frame = 0; frame < 4; frame++)
            {
                text.RetainLines(outer);
                text.RetainLines(empty);
                text.FinishFrame(paintOnly: false);
            }
            long misses = text.CacheMisses;
            Layout(text, font, "inner");
            Layout(text, font, "outer");
            Assert.Equal(misses, text.CacheMisses);

            // Not retained, the lines leave the cache after two frames.
            for (int frame = 0; frame < 2; frame++) text.FinishFrame(paintOnly: false);
            Layout(text, font, "inner");
            Assert.Equal(misses + 1, text.CacheMisses);
        });

        tests.Test("a capture that shapes nothing keeps the cached lines of the capture it replaces", () =>
        {
            var (text, font) = Create();
            var scope = text.BeginLineCapture();
            Layout(text, font, "kept");
            var kept = text.EndLineCapture(scope);
            text.FinishFrame(paintOnly: false);
            for (int frame = 0; frame < 4; frame++)
            {
                scope = text.BeginLineCapture();
                var next = text.EndLineCapture(scope, kept);
                Assert.NotNull(next);
                Assert.False(ReferenceEquals(kept, next));
                Assert.True(next!.Keys!.SetEquals(kept!.Keys!));
                kept = next;
                text.FinishFrame(paintOnly: false);
            }
            long misses = text.CacheMisses;
            Layout(text, font, "kept");
            Assert.Equal(misses, text.CacheMisses);

            scope = text.BeginLineCapture();
            Assert.Null(text.EndLineCapture(scope, kept: null));
        });

        tests.Test("retaining a capture inside an open capture attaches it", () =>
        {
            var (text, font) = Create();
            var scope = text.BeginLineCapture();
            Layout(text, font, "retained");
            var retained = text.EndLineCapture(scope);
            text.FinishFrame(paintOnly: false);

            scope = text.BeginLineCapture();
            text.RetainLines(retained);
            var outer = text.EndLineCapture(scope);
            Assert.True(outer is { Keys: null, Children: [var child] } && ReferenceEquals(child, retained));
        });

        tests.Test("empty capture scopes allocate nothing once warm", () =>
        {
            var (text, _) = Create();
            for (int round = 0; round < 4; round++) EmptyScopes(text);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int round = 0; round < 1000; round++) EmptyScopes(text);
            Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        });
    });

    static (TextSystem Text, FontId Font) Create()
    {
        var text = new TextSystem(new HeadlessTextSystem());
        text.SetLineFrame(new TextSystem.LineFrame());
        return (text, text.ResolveFont(new Font(Font.SystemUi)));
    }

    static void Layout(TextSystem text, FontId font, string line) => text.LayoutLine(line, 12, [new FontRun(line.Length, font)]);

    static void EmptyScopes(TextSystem text)
    {
        var outer = text.BeginLineCapture();
        var inner = text.BeginLineCapture();
        text.EndLineCapture(inner);
        text.EndLineCapture(outer);
    }
}
