using System.Collections.Immutable;
using System.Text;
using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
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

    /// <summary>Bind the marked operations of the last method, after any probe helpers.</summary>
    internal static (IMethodBodyOperation Root, List<(string Id, IOperation Operation)> Marks) Method(string markup)
    {
        var (source, spans) = Parse(markup);
        var compilation = Compiler.Compile(source);
        var errors = Compiler.Diagnostics(compilation).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, "probe does not compile:\n  " + string.Join("\n  ", errors.Select(Compiler.Describe)));
        var model = compilation.GetSemanticModel(compilation.SyntaxTrees.First());
        var method = model.SyntaxTree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Last();
        var root = (IMethodBodyOperation)model.GetOperation(method)!;
        var marks = spans.Select(e => (e.Id, root.DescendantsAndSelf().Where(o => o.Syntax.Span == e.Span)
            .OrderBy(o => o is IAnonymousFunctionOperation ? 0 : 1).First())).ToList();
        return (root, marks);
    }
}
