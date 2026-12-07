using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class LinuxWindowDiagnosticsTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("Linux examples have no friend access", () =>
        {
            var friends = typeof(LinuxPlatform).Assembly.GetCustomAttributes<InternalsVisibleToAttribute>()
                .Select(attribute => new AssemblyName(attribute.AssemblyName).Name).ToArray();
            Assert.False(friends.Contains("Workbench") || friends.Contains("KitGalleryLinux"), string.Join(", ", friends));
        });
        tests.Test("Linux window diagnostics route input and report framebuffer metrics on a mock Wayland connection", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable)
                throw new TestSkippedException("requires Linux libwayland-client");
            WaylandRoundtrip();
        });
    }

    [SupportedOSPlatform("linux")]
    static void WaylandRoundtrip() => WaylandWindowTests.WithServer((server, connection, dispatcher) =>
    {
        using var window = new WaylandWindow(connection, new(), dispatcher);
        window.OnRequestFrame = _ => window.Draw(new Scene { ClearColor = Rgba.White });
        Assert.Equal(0L, LinuxWindowDiagnostics.GetFrameMetrics(window).DrawCount);
        Assert.True(connection.Roundtrip() >= 0);
        WaylandWindowTests.Configure(server, window, 8, 6);
        Assert.True(connection.Roundtrip() >= 0);
        dispatcher.Drain();
        Assert.Equal((1L, new IntSize(8, 6)), LinuxWindowDiagnostics.GetFrameMetrics(window));

        PlatformInput? received = null;
        window.OnInput = input => { received = input; return DispatchEventResult.Handled; };
        var move = new MouseMoveEvent(new Point(2, 3), null, Modifiers.None);
        Assert.Equal(DispatchEventResult.Handled, LinuxWindowDiagnostics.DispatchSyntheticInput(window, move));
        Assert.Equal<PlatformInput?>(move, received);
        Assert.Equal(move.Position, window.MousePosition);

        var focused = new RecordingInputHandler();
        window.SetInputHandler(focused);
        LinuxWindowDiagnostics.InsertSyntheticText(window, "typed");
        Assert.Equal("typed", focused.Text);
    });

    sealed class RecordingInputHandler : IPlatformInputHandler
    {
        public string? Text { get; private set; }
        public bool AcceptsTextInput => true;
        public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => null;
        public Utf16Range? MarkedTextRange() => null;
        public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange) { adjustedRange = range; return null; }
        public void ReplaceTextInRange(Utf16Range? replacementRange, string text) => Text = text;
        public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange) => throw new NotSupportedException();
        public void UnmarkText() => throw new NotSupportedException();
        public Bounds? BoundsForRange(Utf16Range range) => null;
        public int? CharacterIndexForPoint(Point point) => null;
    }
}
