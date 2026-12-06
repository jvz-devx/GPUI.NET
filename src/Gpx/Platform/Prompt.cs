// Prompt dialog types shared by Window.Prompt and platform backends (PARITY 3.3.4; GPUI: PromptLevel, PromptButton in
// gpui/src/platform.rs). Added by B.
namespace Gpx;

/// <summary>How serious a prompt is (GPUI: PromptLevel). Native dialogs pick their icon and style from it.</summary>
public enum PromptLevel
{
    /// <summary>Tells the user about something.</summary>
    Info,
    /// <summary>Warns about a possible problem.</summary>
    Warning,
    /// <summary>A critical problem happened.</summary>
    Critical,
}

/// <summary>What a prompt button does (GPUI: the PromptButton variants).</summary>
public enum PromptButtonKind
{
    /// <summary>Confirms (the default button; Enter picks it in the in-window prompt).</summary>
    Ok,
    /// <summary>Cancels (Escape picks it).</summary>
    Cancel,
    /// <summary>Any other answer.</summary>
    Other,
}

/// <summary>A prompt button: a label and what kind of answer it is (GPUI: PromptButton). A string converts to an Other button.</summary>
public readonly record struct PromptButton(PromptButtonKind Kind, string Label)
{
    /// <summary>A button with no special role (GPUI: PromptButton::new).</summary>
    public static PromptButton Other(string label) => new(PromptButtonKind.Other, label);
    /// <summary>The confirming button (GPUI: PromptButton::ok).</summary>
    public static PromptButton Ok(string label) => new(PromptButtonKind.Ok, label);
    /// <summary>The cancelling button (GPUI: PromptButton::cancel).</summary>
    public static PromptButton Cancel(string label) => new(PromptButtonKind.Cancel, label);
    /// <summary>True for a Cancel button.</summary>
    public bool IsCancel => Kind == PromptButtonKind.Cancel;
    /// <summary>An Other button with this label.</summary>
    public static implicit operator PromptButton(string label) => Other(label);
}
