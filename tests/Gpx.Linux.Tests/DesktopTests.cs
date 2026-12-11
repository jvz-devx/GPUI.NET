using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.DBus;
using Gpx.Platform.Linux.Interop;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Lane L1: cursor theme rules (portable) and the Linux desktop services on a real host: session bus, portal Settings,
/// PromptForPaths fallback, PRIMARY selection, themed cursors. Linux tests skip on macOS; bus tests skip without a session bus.</summary>
static class DesktopTests
{
    static bool HasSessionBus => Env.IsLinux && DBusConnection.SessionBusAddress(out _) is not null;
    static void BusTest(this TestRegistry t, string name, Action body)
    {
        if (!Env.IsLinux) t.Skip(name, "Linux only");
        else if (!HasSessionBus) t.Skip(name, "no session bus (DBUS_SESSION_BUS_ADDRESS unset, no $XDG_RUNTIME_DIR/bus)");
        else t.Test(name, body);
    }

    public static void Register(TestRegistry t)
    {
        t.Group("cursor-theme", t =>
        {
            t.Test("resolve: env beats resources beats Xft.dpi beats screen size", () =>
            {
                var env = new Dictionary<string, string> { ["XCURSOR_THEME"] = "Adwaita", ["XCURSOR_SIZE"] = "32" };
                const string res = "Xft.dpi:\t144\nXcursor.theme:\tbreeze_cursors\nXcursor.size:\t48\n";
                Assert.Equal(new XcursorSettings("Adwaita", 32, "XCURSOR_THEME", "XCURSOR_SIZE"), XcursorTheme.Resolve(k => env.GetValueOrDefault(k), res, 1920, 1080));
                Assert.Equal(new XcursorSettings("breeze_cursors", 48, "Xcursor.theme", "Xcursor.size"), XcursorTheme.Resolve(_ => null, res, 1920, 1080));
                Assert.Equal(new XcursorSettings("default", 32, "default", "Xft.dpi"), XcursorTheme.Resolve(_ => null, "Xft.dpi: 144", 1920, 1080));
                Assert.Equal(new XcursorSettings("default", 22, "default", "screen"), XcursorTheme.Resolve(_ => null, null, 1920, 1080));
                Assert.Equal(24, XcursorTheme.Resolve(k => k == "XCURSOR_SIZE" ? "abc" : null, null, 0, 0).Size, "invalid size ignored, 24 last resort");
            });
            t.Test("search path: XCURSOR_PATH with ~, else XDG data home, ~/.icons, /usr/share/icons, /usr/share/pixmaps", () =>
            {
                Assert.SequenceEqual(new[] { "/h/.local/share/icons", "/h/.icons", "/usr/share/icons", "/usr/share/pixmaps" }, XcursorTheme.SearchPath(k => k == "HOME" ? "/h" : null));
                Assert.SequenceEqual(new[] { "/h/c", "/opt/icons" }, XcursorTheme.SearchPath(k => k switch { "HOME" => "/h", "XCURSOR_PATH" => "~/c:/opt/icons", _ => null }));
            });
            t.Test("theme lookup: earlier directories win, Inherits is followed, cycles end", () =>
            {
                var files = new Dictionary<string, string>
                {
                    ["/usr/share/icons/Adwaita/cursors/text"] = "",
                    ["/usr/share/icons/Adwaita/cursors/left_ptr"] = "",
                    ["/usr/share/icons/default/index.theme"] = "[Icon Theme]\nName=Default\nInherits=Adwaita\n",
                    ["/h/.icons/default/cursors/left_ptr"] = "",
                    ["/usr/share/icons/A/index.theme"] = "[Icon Theme]\nInherits=B\n",
                    ["/usr/share/icons/B/index.theme"] = "[Other]\nInherits=X\n[Icon Theme]\nInherits = A, Adwaita\n",
                };
                string[] dirs = ["/h/.icons", "/usr/share/icons"];
                string? Find(string theme, string name) => XcursorTheme.FindCursorFile(theme, name, dirs, files.ContainsKey, p => files.GetValueOrDefault(p));
                Assert.Equal("/usr/share/icons/Adwaita/cursors/text", Find("default", "text"), "inherited");
                Assert.Equal("/h/.icons/default/cursors/left_ptr", Find("default", "left_ptr"), "user directory first");
                Assert.Null(Find("default", "vertical-text"));
                Assert.Equal("/usr/share/icons/Adwaita/cursors/text", Find("A", "text"), "A → B → (A seen) → Adwaita");
                Assert.Null(Find("A", "nope"), "cycle A ↔ B terminates");
                Assert.SequenceEqual(new[] { "A", "Adwaita" }, XcursorTheme.Inherits("B", dirs, p => files.GetValueOrDefault(p)), "only [Icon Theme] counts");
            });
            t.Test("names per style follow upstream; every style has a core fallback shape", () =>
            {
                Assert.SequenceEqual(new[] { "left_ptr" }, XcursorTheme.Names(CursorStyle.Arrow));
                Assert.SequenceEqual(new[] { "text", "xterm" }, XcursorTheme.Names(CursorStyle.IBeam));
                Assert.SequenceEqual(new[] { "pointer", "hand", "hand2" }, XcursorTheme.Names(CursorStyle.PointingHand));
                Assert.SequenceEqual(new[] { "not-allowed", "crossed_circle" }, XcursorTheme.Names(CursorStyle.OperationNotAllowed));
                foreach (var s in Enum.GetValues<CursorStyle>())
                {
                    Assert.True(XcursorTheme.Names(s).Count > 0, s.ToString());
                    uint shape = XcursorTheme.CoreShape(s);
                    Assert.True(shape < 154 && shape % 2 == 0, $"{s}: core shape {shape} is a cursorfont glyph (even, < XC_num_glyphs)");
                }
                Assert.Equal(152u, XcursorTheme.CoreShape(CursorStyle.IBeam));
                Assert.Equal(68u, XcursorTheme.CoreShape(CursorStyle.Arrow));
                Assert.Equal("Breeze", XcursorTheme.Resource("Xcursor.theme: Adwaita\nXcursor.theme:\tBreeze", "Xcursor.theme"), "last definition wins");
            });
        });

        // R14 finding 9: with no display, DesktopApp.Run let LinuxPlatform's exception escape Main and the template app aborted
        // with a core dump (exit 134). Run now prints the message and exits 1; this pins the part that decides that.
        t.Group("desktop-app", t =>
        {
            t.Test("regress/no display: Run reports the platform's own message instead of throwing out of Main", () =>
            {
                var error = new StringWriter();
                var platform = Gpx.Desktop.DesktopApp.CreatePlatformOrReport(() =>
                {
                    Gpx.Platform.Linux.Wayland.LinuxBackendSelection.Select(_ => null, () => false);
                    throw new InvalidOperationException("Select returned without a display");
                }, error);
                Assert.Null(platform, "no platform without a display");
                Assert.Equal("No usable display. Check WAYLAND_DISPLAY, WAYLAND_SOCKET and libwayland-client.so.0, or set DISPLAY for X11.",
                    error.ToString().TrimEnd());

                error = new StringWriter();
                Assert.Null(Gpx.Desktop.DesktopApp.CreatePlatformOrReport(() => throw new PlatformNotSupportedException("no backend"), error));
                Assert.Equal("no backend", error.ToString().TrimEnd(), "an unsupported OS or CPU is reported the same way");
                error = new StringWriter();
                Assert.Null(Gpx.Desktop.DesktopApp.CreatePlatformOrReport(() => throw new DllNotFoundException("no libX11"), error));
                Assert.Equal("no libX11", error.ToString().TrimEnd(), "a missing native library is reported the same way");
            });
            t.Test("regress/no display: a bug while creating the platform still propagates with its stack", () =>
            {
                var error = new StringWriter();
                Assert.Throws<NullReferenceException>(() => Gpx.Desktop.DesktopApp.CreatePlatformOrReport(() => throw new NullReferenceException(), error));
                Assert.Equal("", error.ToString(), "nothing is written for an unexpected exception");
            });
        });

        if (OperatingSystem.IsLinux()) t.Group("desktop", Linux);
        else foreach (var n in LinuxNames) t.Skip("desktop/" + n, "Linux only");
    }

    static readonly string[] LinuxNames =
    [
        "bus/session bus: EXTERNAL auth, Hello, GetId, ListNames",
        "bus/signal round trip through the real bus (emit to ourselves via a match rule)",
        "portal/Settings color-scheme is readable (or the portal is clearly missing)",
        "appearance/platform Appearance follows the portal (or Light with a reason)",
        "prompt/no session bus: PromptForPaths and PromptForNewPath fail fast with the portal message",
        "prompt/portal FileChooser dialog opens (Request handle) and Close cancels it",
        "primary/round trip between two X connections, independent of CLIPBOARD",
        "cursor/theme resolved; every style loads (theme or core) without X errors",
    ];

    [SupportedOSPlatform("linux")]
    static void Linux(TestRegistry t)
    {
        {
            t.BusTest("bus/session bus: EXTERNAL auth, Hello, GetId, ListNames", () =>
            {
                using var c = DBusConnection.ConnectSessionBus(timeout: TimeSpan.FromSeconds(3));
                Assert.True(c.UniqueName?.StartsWith(':') == true, c.UniqueName ?? "null");
                var id = (string)c.Call(DBusMessage.MethodCall(DBusNames.Bus, DBusNames.BusPath, DBusNames.Bus, "GetId"))[0];
                Assert.Equal(32, id.Length, "bus id is 32 hex chars");
                var names = ((object[])c.Call(DBusMessage.MethodCall(DBusNames.Bus, DBusNames.BusPath, DBusNames.Bus, "ListNames"))[0]).Cast<string>().ToArray();
                Assert.True(names.Contains(DBusNames.Bus) && names.Contains(c.UniqueName!), "ListNames has the bus and us");
                Report.Add("desktop.bus.unique_name", c.UniqueName!);
                Report.Add("desktop.bus.portal_present", names.Contains(Portal.BusName));
            });
            t.BusTest("bus/signal round trip through the real bus (emit to ourselves via a match rule)", () =>
            {
                using var c = DBusConnection.ConnectSessionBus(timeout: TimeSpan.FromSeconds(3));
                var got = new ManualResetEventSlim(); string? value = null;
                using var sub = c.Subscribe(new DBusMatchRule { Interface = "org.gpx.Test", Member = "Ping", Path = "/org/gpx/Test" }, m => { value = (string)m.ReadBody()[0]; got.Set(); });
                c.EmitSignal("/org/gpx/Test", "org.gpx.Test", "Ping", "s", "über");
                Assert.True(got.Wait(3000), "signal came back through the bus");
                Assert.Equal("über", value);
            });
            t.BusTest("portal/Settings color-scheme is readable (or the portal is clearly missing)", () =>
            {
                using var c = DBusConnection.ConnectSessionBus(timeout: TimeSpan.FromSeconds(3));
                try
                {
                    uint v = XdgSettings.ReadColorScheme(c, TimeSpan.FromSeconds(3));
                    Assert.True(v <= 2, "color-scheme " + v);
                    Report.Add("desktop.portal.color_scheme", v);
                }
                catch (DBusErrorException e) when (e.ErrorName is DBusNames.ErrorServiceUnknown)
                {
                    Report.Add("desktop.portal.color_scheme", "no portal: " + e.Message);
                }
            });
            t.DesktopTest("appearance/platform Appearance follows the portal (or Light with a reason)", () =>
            {
                using var p = new LinuxPlatform();
                var a = p.Appearance;
                Report.Add("desktop.appearance", a + " (" + p.AppearanceSource + ")");
                Assert.True(p.AppearanceSource != "not read yet", p.AppearanceSource);
                if (p.ColorScheme is { } cs) Assert.Equal(Portal.AppearanceFromColorScheme(cs), a);
                else { Assert.Equal(WindowAppearance.Light, a); Assert.True(p.AppearanceSource.StartsWith("default Light: "), p.AppearanceSource); }
            });
            t.DisplayTest("prompt/no session bus: PromptForPaths and PromptForNewPath fail fast with the portal message", () =>
            {
                var saved = (Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"), Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"));
                try
                {
                    Environment.SetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS", "unix:path=/nonexistent/gpx-no-bus");
                    Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", null);
                    using var p = new LinuxPlatform();
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var open = p.PromptForPaths(new PathPromptOptions());
                    var save = p.PromptForNewPath("/tmp", "x.txt");
                    Assert.True(p.RunUntil(() => open.IsCompleted && save.IsCompleted, TimeSpan.FromSeconds(5)), "completed (no hang)");
                    foreach (var task in new Task[] { open, save })
                    {
                        Assert.True(task.IsFaulted, "faulted");
                        var e = task.Exception!.InnerException!;
                        Assert.True(e is PortalNotFoundException && e.Message.StartsWith(Portal.FilePickerMissing, StringComparison.Ordinal), e.ToString());
                    }
                    Assert.True(sw.ElapsedMilliseconds < 5000, sw.ElapsedMilliseconds + " ms");
                    Assert.Equal(WindowAppearance.Light, p.Appearance);
                    Assert.True(p.AppearanceSource.StartsWith("default Light: "), p.AppearanceSource);
                }
                finally
                {
                    Environment.SetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS", saved.Item1);
                    Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", saved.Item2);
                }
            });
            if (Env.HasDisplay && HasSessionBus && Environment.GetEnvironmentVariable("GPX_LINUX_PORTAL_DIALOG") == "1")
                t.Test("prompt/portal FileChooser dialog opens (Request handle) and Close cancels it", () =>
                {
                    using var p = new LinuxPlatform();
                    var w = p.OpenX11Window(new WindowOptions { Title = "gpx portal parent" });
                    var task = p.PromptForPaths(new PathPromptOptions(Prompt: "Gpx test"));
                    Assert.True(p.RunUntil(() => p.OpenPortalDialogs == 1 || task.IsCompleted, TimeSpan.FromSeconds(10)), "dialog requested");
                    Assert.False(task.IsCompleted, task.IsFaulted ? task.Exception!.InnerException!.Message : "completed early");
                    p.RunUntil(() => false, TimeSpan.FromSeconds(1));
                    p.ClosePortalDialogs();
                    Assert.True(p.RunUntil(() => task.IsCompleted, TimeSpan.FromSeconds(5)));
                    Assert.Null(task.Result, "closed = cancelled");
                    w.Close();
                });
            else t.Skip("prompt/portal FileChooser dialog opens (Request handle) and Close cancels it", "opens a real dialog: set GPX_LINUX_PORTAL_DIALOG=1 on a desktop session with a portal");
            t.DisplayTest("primary/round trip between two X connections, independent of CLIPBOARD", () => Primary());
            t.DisplayTest("cursor/theme resolved; every style loads (theme or core) without X errors", () =>
            {
                using var p = new LinuxPlatform();
                var s = p.CursorSettings;
                Report.Add("desktop.cursor.settings", $"{s.Theme} ({s.ThemeSource}) size {s.Size} ({s.SizeSource})");
                int before = LinuxPlatform.XErrors.Count;
                foreach (var style in Enum.GetValues<CursorStyle>())
                {
                    var src = p.CursorSource(style);
                    Assert.True(src.StartsWith("theme ") || src.StartsWith("libXcursor ") || src.StartsWith("core "), src);
                    Report.Add("desktop.cursor." + style, src);
                    p.SetCursorStyle(style);
                }
                p.PumpEvents();
                Assert.Equal(before, LinuxPlatform.XErrors.Count);
            });
        }
    }

    [SupportedOSPlatform("linux")]
    static void Primary()
    {
        using var a = new LinuxPlatform();
        using var b = new LinuxPlatform();
        a.WriteClipboardText("clipboard text");
        a.WritePrimaryText("primary ✓ selection");
        Assert.Equal("primary ✓ selection", a.ReadPrimaryText(), "own PRIMARY");
        Assert.Equal("primary ✓ selection", b.X11!.Clipboard.Read(X.XA_PRIMARY, a.PumpEvents), "other connection converts our PRIMARY");
        Assert.Equal("clipboard text", b.X11!.Clipboard.Read(a.PumpEvents), "CLIPBOARD unaffected");
        b.WritePrimaryText("from b");
        a.PumpEvents();
        Assert.Equal("from b", a.X11!.Clipboard.Read(X.XA_PRIMARY, b.PumpEvents), "we convert the other owner's PRIMARY");
        Assert.Equal("clipboard text", a.ReadClipboardText(), "still own CLIPBOARD");
    }
}
