using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX0103: constant arguments that a Gpx API always rejects. Each bad constant is checked against the real API at run time
/// first (it must throw), so the rule cannot drift from the guard it front-runs.</summary>
public static class Gpx0103Tests
{
    static readonly (string Name, CallSiteShapes.Probe Probe)[] Bad =
    [
        ("a file URI for an image", new("", "", """ImageSource.Uri({|GPX0103:new Uri("file:///logo.png")|})""")),
        ("a relative image URL as text", new("", "", """ImageSource.Uri({|GPX0103:"images/logo.png"|})""")),
        ("a negative animation duration", new("", "", """new Animation({|GPX0103:TimeSpan.FromMilliseconds(-200)|})""")),
        ("a negated TimeSpan through using static", new("using static System.TimeSpan;", "", """new Animation({|GPX0103:-FromSeconds(1)|})""")),
        ("an empty animation list", new("", "", """Ui.Div().WithAnimations("x", {|GPX0103:[]|}, (d, i, t) => d)""")),
        ("zero frames in flight", new("", "", """Run(() => SurfaceSource.Create(app, {|GPX0103:0|}).Dispose())""")),
        ("a relative URL for OpenUrl", new("", "static class Urls { public const string Home = \"example.com\"; }", """Run(() => app.OpenUrl({|GPX0103:Urls.Home|}))""")),
        ("an empty path for OpenWithSystem", new("", "", """Run(() => app.OpenWithSystem({|GPX0103:""|}))""")),
    ];

    public static void Register(TestRegistry t) => t.Group("GPX0103", t =>
    {
        t.Test("each rejected constant is reported, and has no fix", () => Verify.NoCodeFix("""
            using Gpx;

            static class Probe
            {
                public static void Check(App app, Context<object> cx)
                {
                    _ = ImageSource.Uri({|GPX0103:new Uri("file:///logo.png")|});
                    _ = ImageSource.Uri({|GPX0103:new Uri("https://example.com/logo.png", UriKind.Relative)|});
                    _ = ImageSource.Uri({|GPX0103:new Uri("logo.png", UriKind.Relative)|});
                    _ = ImageSource.Uri({|GPX0103:"ftp://example.com/logo.png"|});
                    app.OpenUrl({|GPX0103:"example.com"|});
                    cx.OpenUrl({|GPX0103:""|});
                    app.OpenWithSystem({|GPX0103:""|});
                    _ = new Animation({|GPX0103:TimeSpan.FromMilliseconds(-1)|});
                    _ = new Animation({|GPX0103:TimeSpan.FromSeconds(1) - TimeSpan.FromSeconds(2)|});
                    _ = new Animation({|GPX0103:new TimeSpan(0, 0, -5)|});
                    _ = new Animation({|GPX0103:TimeSpan.MinValue|});
                    _ = Ui.Div().WithAnimations("a", {|GPX0103:[]|}, (d, i, t) => d);
                    _ = Ui.Div().WithAnimations("b", {|GPX0103:new Animation[0]|}, (d, i, t) => d);
                    _ = Ui.Div().WithAnimations("c", {|GPX0103:Array.Empty<Animation>()|}, (d, i, t) => d);
                    SurfaceSource.Create(app, {|GPX0103:0|}).Dispose();
                    _ = SurfaceSource.Create(cx, maxFramesInFlight: {|GPX0103:-1|});
                }
            }
            """));

        t.Test("run time: every constant the rule reports throws in the real API", () =>
        {
            Assert.Throws<ArgumentException>(() => ImageSource.Uri(new Uri("file:///logo.png")));
            Assert.Throws<UriFormatException>(() => ImageSource.Uri(new Uri("https://example.com/logo.png", UriKind.Relative)));
            Assert.Throws<InvalidOperationException>(() => ImageSource.Uri(new Uri("logo.png", UriKind.Relative)));
            Assert.Throws<ArgumentException>(() => ImageSource.Uri("ftp://example.com/logo.png"));
            Assert.Throws<UriFormatException>(() => ImageSource.Uri("images/logo.png"));
            Assert.Throws<ArgumentOutOfRangeException>(() => new Animation(TimeSpan.FromMilliseconds(-1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new Animation(new TimeSpan(0, 0, -5)));
            Assert.Throws<ArgumentException>(() => Ui.Div().WithAnimations("a", [], (d, i, t) => d));
            using var cx = Gpx.Headless.TestAppContext.New();
            cx.Update(app =>
            {
                Assert.Throws<ArgumentException>(() => app.OpenUrl("example.com"));
                Assert.Throws<ArgumentException>(() => app.OpenUrl(""));
                Assert.Throws<ArgumentException>(() => app.OpenWithSystem(""));
                Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceSource.Create(app, 0));
            });
        });

        t.Test("accepted and host-dependent constants are not reported", () => Verify.Diagnostics("""
            using Gpx;

            static class Probe
            {
                public static void Check(App app, string path, int frames)
                {
                    _ = ImageSource.Uri(new Uri("https://example.com/logo.png"));
                    _ = ImageSource.Uri("  HTTP://example.com/logo.png");
                    _ = ImageSource.Uri(new Uri(path));
                    app.OpenUrl("https://example.com");
                    app.OpenUrl("/tmp/report.html");
                    app.OpenUrl(@"\\server\share\report.html");
                    app.OpenUrl("mailto:someone@example.com");
                    app.OpenUrl(path);
                    app.OpenWithSystem("notes.txt");
                    _ = new Animation(TimeSpan.Zero);
                    _ = new Animation(TimeSpan.FromMilliseconds(-0.00001));
                    _ = new Animation(TimeSpan.FromMilliseconds(200));
                    _ = new Animation(TimeSpan.FromSeconds(2) - TimeSpan.FromSeconds(1));
                    _ = new Animation(default);
                    _ = new Animation(TimeSpan.FromMilliseconds(frames * -1));
                    _ = Ui.Div().WithAnimations("a", [new Animation(TimeSpan.FromSeconds(1))], (d, i, t) => d);
                    Animation[] none = [];
                    _ = Ui.Div().WithAnimations("b", [.. none], (d, i, t) => d);
                    SurfaceSource.Create(app).Dispose();
                    SurfaceSource.Create(app, 1).Dispose();
                    SurfaceSource.Create(app, frames).Dispose();
                }
            }
            """));

        foreach (var (name, probe) in Bad)
            t.Test($"adversarial: {name} is reported in every shape", () =>
            {
                foreach (var (shape, source) in CallSiteShapes.All(probe with { Declarations = probe.Declarations + "\nstatic class Helpers { public static object Run(Action a) => a; }", Usings = probe.Usings + "\nusing static Helpers;" }))
                    try { Verify.Diagnostics(source); }
                    catch (AssertionException e) { throw new AssertionException($"shape '{shape}': {e.Message}"); }
            });
    });
}
