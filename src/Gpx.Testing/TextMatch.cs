// Owner: lane T (Gpx.Testing). Text matching for locators and assertions: exact (default), case-insensitive substring, or regex.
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
    public static TextMatch Exact(string text) => new(text ?? throw new ArgumentNullException(nameof(text)), null, Kind.Exact);
    /// <summary>Substring, ordinal, case-insensitive.</summary>
    public static TextMatch Contains(string text) => new(text ?? throw new ArgumentNullException(nameof(text)), null, Kind.Contains);
    /// <summary>Regular expression (Regex.IsMatch).</summary>
    public static TextMatch Pattern(Regex regex) => new(null, regex ?? throw new ArgumentNullException(nameof(regex)), Kind.Pattern);
    /// <summary>Exact match.</summary>
    public static implicit operator TextMatch(string text) => Exact(text);
    /// <summary>Pattern match.</summary>
    public static implicit operator TextMatch(Regex regex) => Pattern(regex);

    /// <summary>True when value matches (null never matches).</summary>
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
