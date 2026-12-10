using System.Reflection;
using System.Text.RegularExpressions;
using Gpx.Testing;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers.Tests;

/// <summary>Every rule descriptor follows the conventions in docs/ANALYZERS.md ("Writing a rule"): a GPXnnnn ID used once, a help link to
/// its own section of docs/ANALYZERS.md, a message that ends with the fix, and an analyzer that reports it.</summary>
public static partial class ConventionTests
{
    static IEnumerable<DiagnosticDescriptor> Rules() =>
        typeof(GpxRules).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(DiagnosticDescriptor)).Select(f => (DiagnosticDescriptor)f.GetValue(null)!);

    [GeneratedRegex("^GPX[0-9]{4}$")]
    private static partial Regex IdPattern();

    public static void Register(TestRegistry t) => t.Group("conventions", t =>
    {
        t.Test("rule IDs are GPXnnnn and unique", () =>
        {
            var ids = Rules().Select(r => r.Id).ToList();
            Assert.True(ids.Count > 0, "GpxRules declares no descriptor");
            foreach (string id in ids) Assert.True(IdPattern().IsMatch(id), $"{id} is not GPXnnnn");
            Assert.Equal(ids.Count, ids.Distinct().Count(), "duplicate rule ID: " + string.Join(", ", ids));
        });

        t.Test("every help link points at the rule's anchor in docs/ANALYZERS.md, and the anchor exists", () =>
        {
            string doc = File.ReadAllText(TestFiles.Find("docs/ANALYZERS.md"));
            foreach (var rule in Rules())
            {
                string anchor = rule.Id.ToLowerInvariant();
                Assert.Equal(GpxRules.HelpBase + anchor, rule.HelpLinkUri);
                Assert.True(doc.Contains($"<a id=\"{anchor}\"></a>", StringComparison.Ordinal), $"docs/ANALYZERS.md has no <a id=\"{anchor}\"></a>");
            }
        });

        t.Test("every message ends with a 'Fix:' sentence and every rule has a title and category", () =>
        {
            foreach (var rule in Rules())
            {
                string message = rule.MessageFormat.ToString();
                Assert.True(message.Contains(" Fix: ", StringComparison.Ordinal) && message.EndsWith('.'), $"{rule.Id}: message must end with 'Fix: ...': {message}");
                Assert.True(rule.Title.ToString().Length > 0 && rule.Category.StartsWith("Gpx.", StringComparison.Ordinal), $"{rule.Id}: title or category");
            }
        });

        t.Test("every rule is reported by exactly one analyzer", () =>
        {
            foreach (var rule in Rules())
                Assert.Equal(1, Compiler.Analyzers.Count(a => a.SupportedDiagnostics.Any(d => d.Id == rule.Id)), rule.Id);
        });
    });
}
