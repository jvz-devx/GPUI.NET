// Text matching for locators and assertions: exact (default), case-insensitive substring, or regex.
using System.Text.RegularExpressions;

namespace Gpx.Testing;

/// <summary>How a locator or assertion compares text. A plain string converts to an exact, case-sensitive match; a
/// <see cref="Regex"/> converts to a pattern match. Use <see cref="Contains"/> for a case-insensitive substring.
/// <code>
/// ui.GetByRole(AccessibilityRole.Button, "Save");                       // exact
/// ui.GetByRole(AccessibilityRole.Button, new Regex("^Sav"));            // regex
/// ui.GetByRole(AccessibilityRole.Button, TextMatch.Contains("save"));   // substring, ignore case
/// </code></summary>
public readonly struct TextMatch
{
    enum Kind { Exact, Contains, Pattern }
    readonly string? _text;
    readonly Regex? _regex;
    readonly Kind _kind;

    TextMatch(string? text, Regex? regex, Kind kind) { _text = text; _regex = regex; _kind = kind; }

    /// <summary>Whole string, ordinal, case-sensitive.</summary>
    /// <param name="text">The whole string to match.</param>
    /// <returns>A matcher that accepts only a string equal to <paramref name="text"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static TextMatch Exact(string text) => new(text ?? throw new ArgumentNullException(nameof(text)), null, Kind.Exact);
    /// <summary>Substring, ordinal, case-insensitive.</summary>
    /// <param name="text">The substring to look for; an empty string matches every non-null value.</param>
    /// <returns>A matcher that accepts any string containing <paramref name="text"/>, ignoring case.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static TextMatch Contains(string text) => new(text ?? throw new ArgumentNullException(nameof(text)), null, Kind.Contains);
    /// <summary>Regular expression (Regex.IsMatch).</summary>
    /// <param name="regex">The pattern; its own options (such as IgnoreCase) apply. Unanchored patterns match anywhere.</param>
    /// <returns>A matcher that accepts strings for which <see cref="Regex.IsMatch(string)"/> is true.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="regex"/> is null.</exception>
    public static TextMatch Pattern(Regex regex) => new(null, regex ?? throw new ArgumentNullException(nameof(regex)), Kind.Pattern);
    /// <summary>Exact match.</summary>
    /// <param name="text">The whole string to match.</param>
    /// <returns>The same as <see cref="Exact(string)"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static implicit operator TextMatch(string text) => Exact(text);
    /// <summary>Pattern match.</summary>
    /// <param name="regex">The pattern.</param>
    /// <returns>The same as <see cref="Pattern(Regex)"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="regex"/> is null.</exception>
    public static implicit operator TextMatch(Regex regex) => Pattern(regex);

    /// <summary>True when value matches (null never matches).</summary>
    /// <param name="value">The text to test; null never matches.</param>
    /// <returns>True when <paramref name="value"/> matches.</returns>
    public bool IsMatch(string? value)
    {
        if (value is null) return false;
        return _kind switch
        {
            Kind.Exact => string.Equals(value, _text, StringComparison.Ordinal),
            Kind.Contains => value.Contains(_text!, StringComparison.OrdinalIgnoreCase),
            _ => _regex!.IsMatch(value),
        };
    }

    /// <summary>Readable form used in diagnostics: "Save", ~"save" (substring) or /^Sav/.</summary>
    /// <returns>The readable form.</returns>
    public override string ToString() => _kind switch
    {
        Kind.Exact => Quote(_text),
        Kind.Contains => "~" + Quote(_text),
        _ => "/" + _regex + "/",
    };

    /// <summary>The form printed for a secure field's expected value: the length, never the text.</summary>
    internal string Redacted() => _kind switch
    {
        Kind.Exact => $"[redacted: {_text?.Length ?? 0} chars]",
        Kind.Contains => $"~[redacted: {_text?.Length ?? 0} chars]",
        _ => "/[redacted pattern]/",
    };

    internal static string Quote(string? s) => s is null ? "null" : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";
}
