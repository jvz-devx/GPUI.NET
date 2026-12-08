namespace Gpx.Platform.Linux;

/// <summary>The desktop portal, its file chooser, or the session bus is unavailable.</summary>
/// <param name="message">The message that describes the failure.</param>
/// <param name="inner">The underlying failure, if any.</param>
public sealed class PortalNotFoundException(string message, Exception? inner = null) : Exception(message, inner);
