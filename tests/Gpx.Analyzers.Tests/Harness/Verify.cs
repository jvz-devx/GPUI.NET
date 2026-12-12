using System.Collections.Immutable;
using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

namespace Gpx.Analyzers.Tests;

/// <summary>One generated probe that expects either one report of a specific rule or no diagnostics at all.</summary>
internal sealed record RuleCase(string Source, string Rule, bool Expected)
{
    public override string ToString() => Rule + (Expected ? " expected" : " clean") + "\n" + Source;

    public void Check(ImmutableArray<Diagnostic> diagnostics)
    {
        var other = diagnostics.Where(d => d.Id != Rule).ToList();
        Assert.True(other.Count == 0, "unexpected diagnostics:\n  " + string.Join("\n  ", other.Select(Compiler.Describe)) + "\n" + Source);
        Assert.Equal(Expected ? 1 : 0, diagnostics.Count(d => d.Id == Rule), Source);
    }
}

/// <summary>The assertions rule tests use. All of them compile against the real Gpx assemblies with every GPX analyzer on.
/// <list type="bullet">
/// <item><see cref="Diagnostics"/>: the marked spans (<see cref="Markup"/>) are exactly the errors and GPX diagnostics.</item>
/// <item><see cref="CodeFix"/>: applying the offered fixes, one at a time, gives exactly the expected text, which then compiles
/// with no error and no GPX diagnostic.</item>
/// <item><see cref="NoCodeFix"/>: no fix is offered for any marked diagnostic.</item>
/// </list></summary>
public static class Verify
{
    internal static void RuleCases(Func<Gen, RuleCase> generate, int cases) =>
        Prop.ForAll(generate, c => c.Check(Compiler.Diagnostics(Compiler.Compile(c.Source))), cases);

    /// <summary>Each argument is one file with markup. Fails listing expected and actual diagnostics.</summary>
    public static void Diagnostics(params string[] markup) => CheckDiagnostics(markup);

    internal static Compilation CheckDiagnostics(string[] markup, MetadataReference? reference = null, bool executable = false)
    {
        var parsed = markup.Select(Markup.Parse).ToArray();
        var compilation = Compiler.Compile(parsed.Select(p => p.Source).ToArray());
        if (reference is not null) compilation = compilation.AddReferences(reference);
        if (executable) compilation = compilation.WithOptions(compilation.Options.WithOutputKind(OutputKind.ConsoleApplication));
        var expected = parsed.SelectMany((p, i) => p.Expected.Select(e => $"{e.Id} Probe{i}.cs {e.Span} '{p.Source.Substring(e.Span.Start, e.Span.Length)}'")).ToList();
        var actualDiagnostics = Compiler.Diagnostics(compilation);
        var actual = actualDiagnostics.Select(d => $"{d.Id} {d.Location.SourceTree?.FilePath} {d.Location.SourceSpan} '{d.Location.SourceTree?.GetText().ToString(d.Location.SourceSpan)}'").ToList();
        if (!expected.SequenceEqual(actual))
            Assert.Fail("diagnostics differ\n  expected:\n    " + string.Join("\n    ", expected) +
                        "\n  actual:\n    " + string.Join("\n    ", actualDiagnostics.Select(Compiler.Describe)));
        return compilation;
    }

    /// <summary>Applies fixes to every marked diagnostic that has one (recomputing diagnostics after each), compares the result with
    /// <paramref name="expected"/> (line endings normalised), then recompiles it and requires no error and no GPX diagnostic.</summary>
    public static void CodeFix(string markup, string expected) => CheckFix(markup, _ => expected);

    /// <summary>For small fixes, specify the exact edits instead of repeating all the unchanged source.
    /// Each pair replaces all occurrences in order, after removing diagnostic markup.</summary>
    public static void CodeFixEdits(string markup, params (string Before, string After)[] edits) =>
        CheckFix(markup, source => ExpectedFix(source, edits));

    internal static string ExpectedFix(string source, (string Before, string After)[] edits)
    {
        string expected = Lf(source);
        foreach (var (before, after) in edits)
        {
            Assert.True(expected.Contains(before, StringComparison.Ordinal), $"missing text to replace: {before}");
            expected = expected.Replace(before, after, StringComparison.Ordinal);
        }
        return expected;
    }

    static void CheckFix(string markup, Func<string, string> expected)
    {
        var (source, marked) = Markup.Parse(markup);
        Assert.True(marked.Length > 0, "CodeFix needs at least one marked diagnostic");
        Diagnostics(markup);
        var document = FixAll(Document(source), out int applied);
        Assert.True(applied > 0, "no code fix was offered");
        FixedDocument(document, expected(source));
    }

    internal static void FixedDocument(Document document, string expected)
    {
        string actual = document.GetTextAsync().GetAwaiter().GetResult().ToString();
        if (Lf(actual) != Lf(expected))
            Assert.Fail("fixed source differs\n--- expected\n" + Lf(expected) + "\n--- actual\n" + Lf(actual));
        AssertClean(document);
    }

    internal static ImmutableArray<Diagnostic> DocumentDiagnostics(Document document) =>
        Compiler.Diagnostics(document.Project.GetCompilationAsync().GetAwaiter().GetResult()!);

    internal static void AssertClean(Document document)
    {
        var after = DocumentDiagnostics(document);
        if (after.Length > 0) Assert.Fail("fixed source still has diagnostics:\n  " + string.Join("\n  ", after.Select(Compiler.Describe)));
    }

    /// <summary>The marked diagnostics are reported (as <see cref="Diagnostics"/> checks) and none of them is offered a fix.</summary>
    public static void NoCodeFix(string markup)
    {
        Diagnostics(markup);
        var document = Document(Markup.Parse(markup).Source);
        foreach (var diagnostic in DocumentDiagnostics(document))
            if (Actions(document, diagnostic).FirstOrDefault() is { } action)
                Assert.Fail($"unexpected fix '{action.Title}' for {Compiler.Describe(diagnostic)}");
    }

    /// <summary>A project in an AdhocWorkspace holding the source as Probe0.cs and <see cref="Compiler.GlobalUsings"/>, with <see cref="Compiler.References"/> and the repo's options.</summary>
    public static Document Document(string source)
    {
        var workspace = new AdhocWorkspace();
        var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Default, "Probe", "Probe", LanguageNames.CSharp,
            compilationOptions: Compiler.Options, parseOptions: Compiler.ParseOptions, metadataReferences: Compiler.References));
        workspace.AddDocument(project.Id, "GlobalUsings.g.cs", SourceText.From(Compiler.GlobalUsings));
        return workspace.AddDocument(project.Id, "Probe0.cs", SourceText.From(source));
    }

    /// <summary>Applies the first offered fix of the first fixable diagnostic until no diagnostic has a fix (at most 50 rounds).</summary>
    public static Document FixAll(Document document, out int applied)
    {
        applied = 0;
        for (int round = 0; round < 50; round++)
        {
            var action = DocumentDiagnostics(document).Select(d => Actions(document, d).FirstOrDefault()).FirstOrDefault(a => a is not null);
            if (action is null) return document;
            document = Apply(document, action);
            applied++;
        }
        throw new AssertionException("code fixes did not converge after 50 rounds");
    }

    internal static Document Apply(Document document, CodeAction action)
    {
        var change = action.GetOperationsAsync(CancellationToken.None).GetAwaiter().GetResult().OfType<ApplyChangesOperation>().Single();
        return change.ChangedSolution.GetDocument(document.Id)!;
    }

    /// <summary>The fixes every code fix provider offers for <paramref name="diagnostic"/>.</summary>
    public static ImmutableArray<CodeAction> Actions(Document document, Diagnostic diagnostic)
    {
        var actions = ImmutableArray.CreateBuilder<CodeAction>();
        foreach (var provider in Compiler.CodeFixes.Where(p => p.FixableDiagnosticIds.Contains(diagnostic.Id)))
            provider.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), CancellationToken.None))
                .GetAwaiter().GetResult();
        return actions.ToImmutable();
    }

    static string Lf(string text) => text.Replace("\r\n", "\n");
}
