using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis.Text;

namespace Gpx.Analyzers.Tests;

/// <summary>A diagnostic a test expects: its ID and the exact span it must cover.</summary>
public readonly record struct Expected(string Id, TextSpan Span);

/// <summary>Diagnostic markup: <c>{|GPX0001:async|}</c> marks the exact span of one expected diagnostic, by ID. Compiler errors
/// are marked the same way (<c>{|CS0619:OnClick|}</c>). Unmarked code must produce no error and no GPX diagnostic.</summary>
public static class Markup
{
    /// <summary>The source without markup, and the marked diagnostics in source order.</summary>
    public static (string Source, ImmutableArray<Expected> Expected) Parse(string markup)
    {
        var source = new StringBuilder(markup.Length);
        var expected = ImmutableArray.CreateBuilder<Expected>();
        var open = new Stack<(string Id, int Start)>();
        for (int i = 0; i < markup.Length; i++)
        {
            if (markup[i] == '{' && i + 1 < markup.Length && markup[i + 1] == '|')
            {
                int colon = markup.IndexOf(':', i + 2);
                if (colon < 0) throw new FormatException($"markup at {i}: '{{|' without 'ID:'");
                open.Push((markup.Substring(i + 2, colon - i - 2), source.Length));
                i = colon;
            }
            else if (markup[i] == '|' && i + 1 < markup.Length && markup[i + 1] == '}' && open.Count > 0)
            {
                var (id, start) = open.Pop();
                expected.Add(new Expected(id, TextSpan.FromBounds(start, source.Length)));
                i++;
            }
            else source.Append(markup[i]);
        }
        if (open.Count > 0) throw new FormatException($"markup: unclosed {{|{open.Peek().Id}:");
        return (source.ToString(), expected.OrderBy(e => e.Span.Start).ThenBy(e => e.Id, StringComparer.Ordinal).ToImmutableArray());
    }
}
