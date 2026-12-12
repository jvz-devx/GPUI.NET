// Key bindings (GPUI: KeyBinding, gpui/src/keymap/binding.rs).
using System.Runtime.CompilerServices;

namespace Gpx;

/// <summary>How the typed keystrokes compare to a binding's sequence.</summary>
public enum KeySequenceMatch
{
    /// <summary>The typed sequence is neither a prefix nor a complete match.</summary>
    None,
    /// <summary>The typed sequence is a strict prefix of the binding.</summary>
    Partial,
    /// <summary>All strokes match and no further input is needed.</summary>
    Complete
}

/// <summary>
/// Binds a keystroke sequence to an action, optionally only inside a key context.
/// <code>new KeyBinding("cmd-shift-z", new Redo(), "Editor")</code>, multi-stroke: <c>new KeyBinding("g g", new Top())</c>.
/// </summary>
public sealed class KeyBinding
{
    readonly Keystroke[] _keystrokes;
    /// <summary>The keystrokes, one per step ("cmd-k cmd-s" has two).</summary>
    public IReadOnlyList<Keystroke> Keystrokes { get; }
    /// <summary>The action dispatched when the keystrokes match.</summary>
    public IAction Action { get; }
    /// <summary>The predicate source text, or null for a global binding.</summary>
    public string? Context { get; }
    /// <summary>Parsed context predicate, or null for a global binding.</summary>
    public KeyBindingContextPredicate? Predicate { get; }

    /// <summary>Parses keystrokes ("cmd-k left", space-separated) and the optional context predicate.
    /// "secondary-" resolves for this host (cmd on macOS, ctrl elsewhere), as upstream's KeyBinding::load with the platform OS.</summary>
    /// <exception cref="FormatException">The keystrokes or context predicate have an invalid format.</exception>
    /// <param name="keystrokes">Space-separated keystrokes, each zero or more modifiers and a key joined by '-': "ctrl-s",
    /// "cmd-shift-z", "g g". Modifiers: ctrl/control, alt/option, shift, cmd/super/win/platform, fn and secondary.</param>
    /// <param name="action">The action to dispatch on a complete match.</param>
    /// <param name="context">A key-context predicate such as "Editor" or "Editor &amp;&amp; !ReadOnly"; null, empty or whitespace makes the
    /// binding global.</param>
    /// <exception cref="ArgumentNullException"><paramref name="keystrokes"/> or <paramref name="action"/> is null.</exception>
    /// <example>
    /// "secondary" is cmd on macOS and ctrl elsewhere; "NotesEditor" limits the bindings to that key context.
    /// <code>
    /// cx.BindKeys(
    ///     new KeyBinding("secondary-s", new SaveNote(), "NotesEditor"),
    ///     new KeyBinding("ctrl-alt-s", new SaveNote(), "NotesEditor"));
    /// </code>
    /// </example>
    public KeyBinding(string keystrokes, IAction action, string? context = null)
        : this(keystrokes, action, context, secondaryIsPlatform: OperatingSystem.IsMacOS()) { }

    /// <summary>Same, with an explicit meaning for "secondary-": the platform key (macOS keymaps) or control (Windows, Linux),
    /// e.g. to build another OS's keymap in a portable test (upstream: Keystroke::parse_with_os).</summary>
    /// <exception cref="FormatException">The keystrokes or context predicate have an invalid format.</exception>
    /// <param name="keystrokes">Space-separated keystrokes; see <see cref="KeyBinding(string, IAction, string)"/>.</param>
    /// <param name="action">The action to dispatch on a complete match.</param>
    /// <param name="context">A key-context predicate, or null, empty or whitespace for a global binding.</param>
    /// <param name="secondaryIsPlatform">True to read "secondary-" as cmd (macOS keymaps), false to read it as ctrl.</param>
    /// <exception cref="ArgumentNullException"><paramref name="keystrokes"/> or <paramref name="action"/> is null.</exception>
    public KeyBinding(string keystrokes, IAction action, string? context, bool secondaryIsPlatform)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(keystrokes);
        var parts = KeymapSyntax.SplitSequence(keystrokes);
        if (parts.Length == 0) throw Keystroke.InvalidSyntax(keystrokes, KeymapSyntax.EmptySequence);
        var list = new Keystroke[parts.Length];
        for (int i = 0; i < parts.Length; i++) list[i] = Keystroke.Parse(parts[i], secondaryIsPlatform);
        _keystrokes = list;
        Keystrokes = Array.AsReadOnly(list);
        Action = action;
        Context = KeymapSyntax.BindingContext(context);
        Predicate = Context is null ? null : KeyBindingContextPredicate.Parse(Context);
    }

    /// <summary>Classifies the typed sequence without considering the binding's key context.</summary>
    /// <param name="typed">The keystrokes typed so far, oldest first. A stroke matches when key and modifiers are equal, or when the
    /// character it produced equals the key of a binding stroke without shift and the other modifiers are equal ("?" matches
    /// shift-/).</param>
    /// <returns><see cref="KeySequenceMatch.Complete"/> when all strokes match, <see cref="KeySequenceMatch.Partial"/> when
    /// <paramref name="typed"/> matches a strict prefix (an empty list included), otherwise <see cref="KeySequenceMatch.None"/>.</returns>
    public KeySequenceMatch Classify(IReadOnlyList<Keystroke> typed)
    {
        var strokes = _keystrokes;
        int count = typed.Count;
        if (count > strokes.Length) return KeySequenceMatch.None;
        for (int i = 0; i < count; i++)
            if (!KeystrokeMatching.Matches(typed[i], strokes[i])) return KeySequenceMatch.None;
        return strokes.Length > count ? KeySequenceMatch.Partial : KeySequenceMatch.Complete;
    }

    /// <summary>The key of the first keystroke, which <see cref="Keymap"/> indexes bindings by.</summary>
    internal string FirstKey => _keystrokes[0].Key;

    /// <summary>Debug text.</summary>
    /// <returns>The keystrokes, the action name and the context, e.g. "ctrl-s -> Save in (Editor)".</returns>
    public override string ToString() => $"{string.Join(" ", Keystrokes)} -> {Action.Name}{(Context is null ? "" : $" in ({Context})")}";
}

/// <summary>Keystroke comparison used by binding resolution.</summary>
internal static class KeystrokeMatching
{
    /// <summary>
    /// A typed keystroke matches a binding keystroke when key and modifiers are equal, or when the character the typed key
    /// produced equals the binding key with shift ignored (so "?" matches a shift-/ press whose KeyChar is "?").
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Matches(Keystroke typed, Keystroke target)
    {
        if (typed.Modifiers.Equals(target.Modifiers) && string.Equals(typed.Key, target.Key, StringComparison.Ordinal)) return true;
        if (typed.KeyChar is { Length: > 0 } ch && ch == target.Key && !target.Modifiers.Shift)
            return (typed.Modifiers with { Shift = false }).Equals(target.Modifiers);
        return false;
    }
}
