// Failure types. All derive from GpxTestingException so any test framework shows the message.
namespace Gpx.Testing;

/// <summary>Base of every Gpx.Testing failure. <see cref="ArtifactsDirectory"/> is set when replay artifacts were written for it.</summary>
public class GpxTestingException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The failure description test frameworks show.</param>
    /// <param name="inner">The exception that caused this one, or null.</param>
    public GpxTestingException(string message, Exception? inner = null) : base(message, inner) { }
    /// <summary>Where the failure's artifacts were written (null: none).</summary>
    public string? ArtifactsDirectory { get; internal set; }
}

/// <summary>A locator matched 0 or more than 1 element where exactly one was required (strict mode), or an element lacks
/// what an action needs (for example a focus handle). The message lists the candidates.</summary>
/// <param name="message">The failure description that test frameworks show.</param>
public sealed class LocatorException(string message) : GpxTestingException(message);

/// <summary>An action's actionability checks (attached, visible, stable, enabled, editable, receives pointer events) did not
/// all hold within the timeout. The message names the condition that never held and the last observed state.</summary>
/// <param name="message">The failure description that test frameworks show.</param>
public sealed class ActionabilityTimeoutException(string message) : GpxTestingException(message);

/// <summary>An expectation (Expect(...).ToHave...) did not hold within the timeout.</summary>
/// <param name="message">The failure description that test frameworks show.</param>
public sealed class ExpectationFailedException(string message) : GpxTestingException(message);

/// <summary>A wait (<see cref="UiSession.WaitFor"/>) timed out.</summary>
/// <param name="message">The failure description that test frameworks show.</param>
public sealed class WaitTimeoutException(string message) : GpxTestingException(message);

/// <summary>An API was called in a mode that cannot honor it: a headless-only API (virtual clock, CPU capture) in real-window
/// mode, a real-window-only API (OS window facts) in headless mode, or a real-window action that would leave the app's own
/// window (general pasteboard, activation).</summary>
/// <param name="message">The failure description that test frameworks show.</param>
public sealed class ModeBoundaryException(string message) : GpxTestingException(message);

/// <summary>Thrown by <see cref="UiSession.Run(Action)"/> when the body failed: the message is the original failure plus where the
/// artifacts went; <see cref="Exception.InnerException"/> is the original exception.</summary>
/// <param name="message">The original failure message plus the mode and where the artifacts went.</param>
/// <param name="inner">The exception the body threw.</param>
public sealed class UiTestFailedException(string message, Exception inner) : GpxTestingException(message, inner);
