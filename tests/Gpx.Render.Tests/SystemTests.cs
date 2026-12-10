using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>System services (PARITY 3.3): appearance + change notification, keyboard layout, open_url / reveal_path (intercepted:
/// nothing is opened), open/save panel configuration (panels are built and inspected, not shown). In-process only, no permissions.</summary>
static class SystemTests
{
    static MacPlatform P => WindowTests.P;

    public static void Register(TestRegistry t) => t.Group("system", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("appearance override changes effective appearance and notifies", () =>
        {
            int changes = 0;
            P.OnAppearanceChange(() => changes++);
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "appearance", Bounds = new Bounds(300, 120, 80, 40) });
            bool startsDark = P.Appearance is WindowAppearance.Dark or WindowAppearance.VibrantDark;
            var first = startsDark ? WindowAppearance.Light : WindowAppearance.Dark;   // a real change from the system setting
            var second = startsDark ? WindowAppearance.Dark : WindowAppearance.Light;
            try
            {
                P.SetAppearanceOverride(first);
                for (int i = 0; i < 20 && changes == 0; i++) P.PumpEvents(0.01);
                Assert.Equal(first, P.Appearance);
                Assert.Equal(first, w.Appearance, "window inherits the app appearance");
                int afterFirst = changes;
                Assert.True(afterFirst >= 1, $"OnAppearanceChange fired for {first}");
                P.SetAppearanceOverride(first); P.PumpEvents(0.05);
                Assert.Equal(afterFirst, changes, "no event when nothing changed");
                P.SetAppearanceOverride(second);
                for (int i = 0; i < 20 && changes == afterFirst; i++) P.PumpEvents(0.01);
                Assert.Equal(second, P.Appearance);
                Assert.True(changes > afterFirst, $"OnAppearanceChange fired for {second}");
                IPlatformBackend ip = P; IPlatformWindow iw = w;
                Assert.Equal(second, ip.Appearance); Assert.Equal(second, iw.Appearance);
            }
            finally { P.SetAppearanceOverride(null); P.PumpEvents(0.02); w.Dispose(); }
        });

        t.Test("GPX_BACKGROUND=0 overrides the GPX_NO_ACTIVATE background default", () =>
        {
            Assert.True(MacPlatform.ResolveBackground(null, null, noActivate: true), "NO_ACTIVATE → background");
            Assert.True(!MacPlatform.ResolveBackground(null, "0", noActivate: true), "GPX_BACKGROUND=0 → visible, not activated");
            Assert.True(MacPlatform.ResolveBackground(null, "1", noActivate: false), "GPX_BACKGROUND=1");
            Assert.True(!MacPlatform.ResolveBackground(null, null, noActivate: false), "default off");
            Assert.True(MacPlatform.ResolveBackground(true, "0", noActivate: false) && !MacPlatform.ResolveBackground(false, "1", true), "option wins");
        });

        t.Test("keyboard layout and scrollbar style are reported", () =>
        {
            var k = P.KeyboardLayout;
            Assert.True(k.Id.Length > 0 && k.Name.Length > 0, $"layout '{k.Id}' / '{k.Name}'");
            Assert.True(k.Id.Contains('.'), "reverse-DNS input source id");
            IPlatformBackend ip = P;
            Assert.Equal(k, ip.KeyboardLayout);
            Assert.Equal(P.ShouldAutoHideScrollbars, ip.ShouldAutoHideScrollbars);
        });

        t.Test("open_url validates and is intercepted (nothing opened)", () =>
        {
            var opened = new List<string>();
            P.OpenUrlHandler = u => { opened.Add(u); return true; };
            try
            {
                ((IPlatformBackend)P).OpenUrl("https://example.com/a?b=1");
                P.OpenUrl("mailto:someone@example.com");
                Assert.Equal(2, opened.Count); Assert.Equal("https://example.com/a?b=1", opened[0]);
                Assert.Throws<ArgumentException>(() => P.OpenUrl("not a url"));
                Assert.True(!MacPlatform.IsValidUrl("relative/path") && MacPlatform.IsValidUrl("file:///tmp"), "NSURL scheme check");
            }
            finally { P.OpenUrlHandler = null; }
        });

        t.Test("reveal_path checks existence and is intercepted (Finder not opened)", () =>
        {
            var revealed = new List<string>();
            P.RevealPathHandler = p => { revealed.Add(p); return true; };
            try
            {
                ((IPlatformBackend)P).RevealPath(AppContext.BaseDirectory);
                Assert.Equal(1, revealed.Count);
                Assert.Equal(Path.GetFullPath(AppContext.BaseDirectory), revealed[0]);
                Assert.Throws<FileNotFoundException>(() => P.RevealPath(Path.Combine(AppContext.BaseDirectory, "does-not-exist-" + Guid.NewGuid())));
            }
            finally { P.RevealPathHandler = null; }
        });

        t.Test("path prompts configure NSOpenPanel / NSSavePanel (not shown)", () =>
        {
            string dir = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('/');
            var open = MacPlatform.DescribePathPrompt(new PathPromptOptions(Files: false, Directories: true, Multiple: true, Directory: dir, Prompt: "Pick"));
            Assert.True(open.StartsWith("files=0;dirs=1;multiple=1;save=0;dir=" + dir), open);
            Assert.True(open.EndsWith(";prompt=Pick"), open);
            var save = MacPlatform.DescribePathPrompt(saveDirectory: dir, saveName: "out.txt");
            Assert.True(save.Contains("save=1;dir=" + dir) && save.Contains(";name=out.txt;"), save);
        });
    });
}
