// Session options.
namespace Gpx.Testing;

/// <summary>When <see cref="UiSession"/> writes replay artifacts.</summary>
public enum ArtifactPolicy
{
    /// <summary>Never write artifacts automatically (an explicit <see cref="UiSession.WriteArtifacts"/> call still writes).</summary>
    Never,
    /// <summary>Write when <see cref="UiSession.Run(Action)"/> catches a failure, or when <see cref="UiSession.WriteArtifacts"/> is called (default).</summary>
    OnFailure,
    /// <summary>Also write when the session is disposed after a passing run.</summary>
    Always,
}

/// <summary>Options for a <see cref="UiSession"/>. Every timeout is bounded in frames and, in headless mode, in virtual time;
/// nothing waits on the wall clock.</summary>
public sealed record UiTestOptions
{
    /// <summary>Name of the test (artifact sub-directory and metadata). Default "ui-test".</summary>
    public string TestName { get; init; } = "ui-test";
    /// <summary>Root directory for artifacts; the session writes to ArtifactsDirectory/&lt;sanitized TestName&gt;/. Null: no artifacts
    /// are written (the policy is ignored). Pick a test-scoped directory (for example under your test output).</summary>
    public string? ArtifactsDirectory { get; init; }
    /// <summary>When to write artifacts (default OnFailure).</summary>
    public ArtifactPolicy Artifacts { get; init; } = ArtifactPolicy.OnFailure;
    /// <summary>Most retry frames an action or expectation waits (default 60).</summary>
    public int TimeoutFrames { get; init; } = 60;
    /// <summary>Most virtual time an action or expectation waits in headless mode (default 1 s). Real-window mode uses frames only.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>Virtual time between retry frames in headless mode (default 16 ms, one 60 Hz frame).</summary>
    public TimeSpan FrameStep { get; init; } = TimeSpan.FromMilliseconds(16);
    /// <summary>Record the window's input (the gpx-input-recording format) for the artifacts. Default on.</summary>
    public bool RecordInput { get; init; } = true;
    /// <summary>Record typed text verbatim in the recording (default on; tests type known strings). Text typed into secure fields
    /// is always redacted, whatever this says. Off: all text is stored as lengths only (the recorder's own redaction).</summary>
    public bool RecordText { get; init; } = true;
    /// <summary>Extra rule that marks a node as a secure (password-like) field. Always secure, whatever this says: nodes with the core
    /// flag <see cref="AccessibilityNode.IsSecure"/> (<c>.AriaSecure()</c>, <c>TextInput.Secure</c>), every node passed to
    /// <see cref="UiSession.MarkSecure"/>, and as a fallback for fields without the flag, TextInput/ComboBox nodes whose label,
    /// placeholder, description or test id mentions password, passcode, passphrase, secret, token, PIN, API key or OTP.</summary>
    public Func<AccessibilityNode, bool>? IsSecure { get; init; }
}
