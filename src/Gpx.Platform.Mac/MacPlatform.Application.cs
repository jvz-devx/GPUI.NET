namespace Gpx.Platform.Mac;

public sealed partial class MacPlatform
{
    /// <summary>GPUI's <c>Application::new()</c> on macOS: a <see cref="Gpx.Application"/> backed by a new MacPlatform
    /// (AppKit + Metal, CoreGraphics fallback). Same as <c>Gpx.Application.New(new MacPlatform(options))</c>.</summary>
    public static Gpx.Application Application(MacPlatformOptions? options = null) => Gpx.Application.New(new MacPlatform(options));
}
