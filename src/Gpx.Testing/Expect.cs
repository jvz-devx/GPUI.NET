// Assertions with retry on the virtual clock (headless) or per frame (real window).
using System.Text;

namespace Gpx.Testing;

/// <summary>
/// Assertions on a locator, created by <see cref="UiSession.Expect(Locator)"/>. Each one re-resolves the locator on fresh frames
/// until the condition holds or the budget (<see cref="UiTestOptions.TimeoutFrames"/> / <see cref="UiTestOptions.Timeout"/>
/// virtual) runs out, then throws <see cref="ExpectationFailedException"/> with expected vs actual, the locator, and a tree
/// excerpt. Conditions on one element are strict: more than one match fails at once with the candidates.
/// <code>ui.Expect(ui.GetByLabel("Dataset name")).ToHaveValue("Q3 orders");
/// ui.Expect(ui.GetByRole(AccessibilityRole.Dialog)).Not.ToBeVisible();</code>
/// </summary>
public sealed class LocatorAssertions
{
    readonly Locator _loc;
    readonly bool _negate;
    readonly int? _frames;

    internal LocatorAssertions(Locator loc, bool negate, int? frames = null) { _loc = loc; _negate = negate; _frames = frames; }

    /// <summary>The negated assertions (passes when the condition does not hold).</summary>
    public LocatorAssertions Not => new(_loc, !_negate, _frames);
    /// <summary>Same assertions with another retry budget in frames.</summary>
    public LocatorAssertions WithTimeoutFrames(int frames) => new(_loc, _negate, frames);

    /// <summary>Exactly one match and part of it visible.</summary>
    public void ToBeVisible() => One("ToBeVisible()", "visible", e => (e.IsVisible, e.IsVisible ? "visible" : "hidden"));
    /// <summary>No match, or the one match is not visible.</summary>
    public void ToBeHidden() => Check("ToBeHidden()", "hidden or detached", (f, m) =>
    {
        if (m.Count == 0) return (true, "detached (no match)");
        if (m.Count > 1) return (false, $"{m.Count} matches");
        var v = f.Element(m[0]).IsVisible;
        return (!v, v ? "visible" : "hidden");
    });
    /// <summary>Exactly one match, not disabled (itself or an ancestor).</summary>
    public void ToBeEnabled() => One("ToBeEnabled()", "enabled", e => (e.IsEnabled, e.IsEnabled ? "enabled" : "disabled"));
    /// <summary>Exactly one match, disabled.</summary>
    public void ToBeDisabled() => One("ToBeDisabled()", "disabled", e => (!e.IsEnabled, e.IsEnabled ? "enabled" : "disabled"));
    /// <summary>Exactly one match that owns keyboard focus or is the accessibility-focused node (active descendant).</summary>
    public void ToBeFocused() => One("ToBeFocused()", "focused", e => (e.IsFocused, e.IsFocused ? "focused" : $"not focused (keyboard focus: {e.Frame.FocusedElementId ?? "nothing"})"));
    /// <summary>Exactly one match.</summary>
    public void ToBeAttached() => Check("ToBeAttached()", "exactly one match", (f, m) => (m.Count == 1, $"{m.Count} matches"));
    /// <summary>Exactly one match with Selected = true.</summary>
    public void ToBeSelected() => One("ToBeSelected()", "selected", e => (e.Node.Selected == true, "selected=" + (e.Node.Selected?.ToString() ?? "unset")));
    /// <summary>Exactly one match toggled on (checkbox, switch).</summary>
    public void ToBeChecked() => One("ToBeChecked()", "checked", e => (e.Node.Toggled == AccessibilityToggled.True, "toggled=" + (e.Node.Toggled?.ToString() ?? "unset")));
    /// <summary>Exactly one match whose text (accessible name, else value) matches.</summary>
    public void ToHaveText(TextMatch text) => One($"ToHaveText({text})", "text " + text, e =>
    {
        var t = e.Name ?? e.Value;
        bool hidden = e.Name is null && e.Frame.IsSecure(e.Node);
        return (text.IsMatch(t), "text " + (hidden ? Redacted(e) : TextMatch.Quote(t)));
    }, secret: () => $"ToHaveText({text.Redacted()})", secretExpected: () => "text " + text.Redacted());
    /// <summary>Exactly one match whose value (text field content) matches.</summary>
    /// <remarks>When the element is a secure field (see <see cref="UiSession.IsSecure"/>), neither the actual nor the expected value is
    /// printed: messages, failure.txt and metadata read <c>[redacted: N chars]</c> instead.</remarks>
    public void ToHaveValue(TextMatch value) => One($"ToHaveValue({value})", "value " + value, e =>
        (value.IsMatch(e.Value), "value " + (e.Frame.IsSecure(e.Node) ? Redacted(e) : TextMatch.Quote(e.Value))),
        secret: () => $"ToHaveValue({value.Redacted()})", secretExpected: () => "value " + value.Redacted());

    static string Redacted(UiElement e) => e.Value is { } v ? $"[redacted: {v.Length} chars]"
        : e.Node.ValueLength is { } n ? $"[redacted: {n} chars]" : "[redacted: secure field]";
    /// <summary>Exactly one match with this accessible name.</summary>
    public void ToHaveAccessibleName(TextMatch name) => One($"ToHaveAccessibleName({name})", "name " + name, e => (name.IsMatch(e.Name), "name " + TextMatch.Quote(e.Name)));
    /// <summary>Exactly one match with this accessible description.</summary>
    public void ToHaveAccessibleDescription(TextMatch description) => One($"ToHaveAccessibleDescription({description})", "description " + description,
        e => (description.IsMatch(e.Node.Description), "description " + TextMatch.Quote(e.Node.Description)));
    /// <summary>Exactly one match with this role.</summary>
    public void ToHaveRole(AccessibilityRole role) => One($"ToHaveRole({role})", "role " + role, e => (e.Role == role, "role " + e.Role));
    /// <summary>Exactly one match with this test id.</summary>
    public void ToHaveTestId(string testId) => One($"ToHaveTestId({TextMatch.Quote(testId)})", "test id " + TextMatch.Quote(testId),
        e => (e.TestId == testId, "test id " + TextMatch.Quote(e.TestId)), testId: testId);
    /// <summary>The locator matches exactly count elements.</summary>
    public void ToHaveCount(int count) => Check($"ToHaveCount({count})", $"{count} matches", (f, m) => (m.Count == count, $"{m.Count} matches"), strict: false);

    void One(string name, string expected, Func<UiElement, (bool Ok, string Actual)> test, Func<string>? secret = null,
        Func<string>? secretExpected = null, string? testId = null) => Check(name, expected, (f, m) =>
    {
        if (m.Count == 0) return (false, "no element matches (detached)");
        var r = test(f.Element(m[0]));
        return r;
    }, secret: secret, secretExpected: secretExpected, testId: testId);

    /// <summary>secret/secretExpected: redacted forms of name/expected, used when any element the locator matched during the wait
    /// was a secure field (the expected value of a password assertion is itself the secret).</summary>
    void Check(string name, string expected, Func<UiFrame, List<int>, (bool Ok, string Actual)> eval, bool strict = true,
        Func<string>? secret = null, Func<string>? secretExpected = null, string? testId = null)
    {
        var s = _loc.Session;
        bool sawSecure = false;
        void Note(UiFrame f, List<int> m) { if (secret is not null) foreach (var i in m) if (f.IsSecure(f.Nodes[i])) sawSecure = true; }
        s.Poll<bool>(f =>
        {
            var m = _loc.Resolve(f);
            Note(f, m);
            if (sawSecure) { name = secret!(); expected = secretExpected!(); }
            if (strict && m.Count > 1) throw new ExpectationFailedException(Diagnostics.Strict(_loc, f, m, $"Expect(...).{(_negate ? "Not." : "")}{name}"));
            var (ok, actual) = eval(f, m);
            bool pass = ok != _negate;
            return (pass, pass, actual);
        }, _frames, (frames, ms, actual, f) =>
        {
            var sb = new StringBuilder();
            var m = _loc.Resolve(f);
            Note(f, m);
            if (sawSecure) { name = secret!(); expected = secretExpected!(); }
            sb.Append("Expect(").Append(_loc.Description).Append(").").Append(_negate ? "Not." : "").Append(name)
              .Append(" failed after ").Append(s.Budget(frames, ms)).Append(".\n");
            sb.Append("  expected: ").Append(_negate ? "not " : "").Append(expected).Append('\n');
            sb.Append("  actual:   ").Append(actual).Append('\n');
            if (m.Count == 1) sb.Append("  element:  ").Append(f.Element(m[0]).Describe()).Append('\n');
            else if (m.Count > 1) { sb.Append("  matches:\n"); Diagnostics.Candidates(sb, f, m); }
            sb.Append("Tree excerpt (last frame):\n").Append(Diagnostics.Excerpt(f, m.Count == 1 ? m[0] : -1, 25));
            if (!_negate && m.Count == 1 && testId is not null) Diagnostics.TestIdHint(sb, f.Nodes[m[0]], testId, "/" + testId);
            Diagnostics.ExpectAccessibility(sb, _loc, f, noMatches: m.Count == 0);
            return new ExpectationFailedException(sb.ToString());
        });
    }
}

