namespace Gpx.Analyzers;

/// <summary>GPX0101: constant keystroke text passed to <c>Keystroke.Parse</c> or a <c>KeyBinding</c> constructor that the runtime parser
/// rejects. The text is checked with <see cref="KeymapSyntax"/>, the source file Gpx parses keystrokes with. When the only problem is a
/// misspelled modifier close to exactly one modifier name, the diagnostic carries the corrected text for the code fix.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class KeystrokeAnalyzer() : GpxAnalyzer([GpxRules.InvalidKeystroke],
    KeymapText.Register(keystrokes: true))
{
    /// <summary>Diagnostic property: the corrected string, when a modifier typo has one fix.</summary>
    public const string FixedTextProperty = "FixedText";
}
