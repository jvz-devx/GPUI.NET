using System.Runtime.CompilerServices;
using Gpx.Platform.Linux;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

// Lane C4, G13 (ACCEPTANCE WC7): the X11 backend rejects WindowKind.AnchoredPopup with PopupNotSupportedException and opens no window,
// as upstream gpui_linux x11/window.rs:484 (X11WindowState::new returns PopupNotSupportedError before creating anything) @7c643f45.
static class PopupTests
{
    static WindowOptions PopupOptions() => new()
    {
        Kind = WindowKind.AnchoredPopup,
        Bounds = new Bounds(Point.Zero, new Size(120, 80)),
        Popup = new PopupOptions(null!, new Bounds(10, 10, 40, 20)), // no parent: the rejection comes before the parent is read
    };

    public static void Register(TestRegistry t) => t.Group("popup", t =>
    {
        t.Test("x11/AnchoredPopup is rejected before any X11 call (portable: a LinuxPlatform with no X connection)", () =>
        {
            // An instance whose constructor never ran: no Display, no window table. Any X11 or window code would fail with another
            // exception; the rejection must come first, as upstream rejects before creating anything.
            IPlatform p = (IPlatform)RuntimeHelpers.GetUninitializedObject(typeof(LinuxPlatform));
            Assert.Throws<PopupNotSupportedException>(() => p.OpenWindow(PopupOptions()));
        });
        t.DisplayTest("x11/AnchoredPopup on a live X server throws PopupNotSupportedException and opens no window", () =>
        {
            if (OperatingSystem.IsLinux()) Live();
        });
    });

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    static void Live()
    {
        using var p = new LinuxPlatform();
        int before = p.OpenX11Windows.Count;
        var last = p.LastOpenedPlatformWindow;
        Assert.Throws<PopupNotSupportedException>(() => p.OpenWindow(PopupOptions()));
        Assert.Equal(before, p.OpenX11Windows.Count, "no X11 window was created");
        Assert.True(ReferenceEquals(last, p.LastOpenedPlatformWindow), "LastOpenedPlatformWindow unchanged");
    }
}
