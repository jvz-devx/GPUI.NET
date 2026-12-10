using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>Adversarial renaming for rule tests: a markup template names its locals, parameters and types as <c>$name$</c> holes, and
/// <see cref="ForAll"/> fills every hole with a distinct identifier drawn per case (contextual keywords, verbatim identifiers, names
/// that shadow Gpx members) and runs <see cref="Verify.Diagnostics"/> on the result. A rule keyed on symbols reports the same spans under
/// every renaming; one keyed on names does not.</summary>
public static class Rename
{
    static readonly string[] Pool =
        ["cx", "app", "w", "c", "ctx", "context", "window", "self", "state", "s", "e", "@event", "@this", "var1", "Notify", "Entity", "Window2", "value", "async", "await", "nameof", "_x"];

    /// <summary>Checks <paramref name="template"/> under <paramref name="cases"/> random renamings of its holes.</summary>
    public static void ForAll(string template, int cases = 8)
    {
        var holes = Holes(template);
        Prop.ForAll(g =>
        {
            var names = Pool.OrderBy(_ => g.NextULong()).Take(holes.Count).ToArray();
            return string.Join(",", names);
        }, joined =>
        {
            var names = joined.Split(',');
            string markup = template;
            for (int i = 0; i < holes.Count; i++) markup = markup.Replace("$" + holes[i] + "$", names[i]);
            Verify.Diagnostics(markup);
        }, cases);
    }

    static List<string> Holes(string template)
    {
        var holes = new List<string>();
        for (int i = template.IndexOf('$'); i >= 0; i = template.IndexOf('$', i + 1))
        {
            int end = template.IndexOf('$', i + 1);
            if (end < 0) break;
            string name = template.Substring(i + 1, end - i - 1);
            if (name.Length > 0 && name.All(char.IsAsciiLetterOrDigit))
            {
                if (!holes.Contains(name)) holes.Add(name);
                i = end;
            }
        }
        return holes;
    }
}
