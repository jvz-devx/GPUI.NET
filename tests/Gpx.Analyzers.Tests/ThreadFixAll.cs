using System.Collections.Immutable;
using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

namespace Gpx.Analyzers.Tests;

/// <summary>Runs a code fix's FixAllProvider once over a whole document (Verify.CodeFix applies single fixes one at a time), for the
/// thread and async rules' fixes.</summary>
public static class ThreadFixAll
{
    /// <summary>Applies <typeparamref name="TProvider"/>'s FixAll to every marked diagnostic it fixes in one step, compares the result with
    /// <paramref name="expected"/>, then recompiles it and requires no error and no GPX diagnostic.</summary>
    public static void Document<TProvider>(string markup, string expected) where TProvider : CodeFixProvider
    {
        Verify.Diagnostics(markup);
        var document = Verify.Document(Markup.Parse(markup).Source);
        var provider = Compiler.CodeFixes.OfType<TProvider>().Single();
        var compilation = document.Project.GetCompilationAsync().GetAwaiter().GetResult()!;
        var diagnostics = Compiler.Diagnostics(compilation).Where(d => provider.FixableDiagnosticIds.Contains(d.Id)).ToImmutableArray();
        Assert.True(diagnostics.Length > 1, "FixAll needs at least two fixable diagnostics");
        string key = Verify.Actions(document, diagnostics[0]).First().EquivalenceKey!;
        var context = new FixAllContext(document, provider, FixAllScope.Document, key, provider.FixableDiagnosticIds, new Provider(diagnostics), CancellationToken.None);
        var action = provider.GetFixAllProvider()!.GetFixAsync(context).GetAwaiter().GetResult() ?? throw new AssertionException("FixAll offered no action");
        var change = action.GetOperationsAsync(CancellationToken.None).GetAwaiter().GetResult().OfType<ApplyChangesOperation>().Single();
        var fixedDocument = change.ChangedSolution.GetDocument(document.Id)!;
        string actual = fixedDocument.GetTextAsync().GetAwaiter().GetResult().ToString().Replace("\r\n", "\n");
        if (actual != expected.Replace("\r\n", "\n")) Assert.Fail("fixed source differs\n--- expected\n" + expected + "\n--- actual\n" + actual);
        var after = Compiler.Diagnostics(fixedDocument.Project.GetCompilationAsync().GetAwaiter().GetResult()!);
        if (after.Length > 0) Assert.Fail("fixed source still has diagnostics:\n  " + string.Join("\n  ", after.Select(Compiler.Describe)));
    }

    sealed class Provider(ImmutableArray<Diagnostic> diagnostics) : FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(diagnostics); // the probe is the only document with diagnostics

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult(Enumerable.Empty<Diagnostic>());

        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);
    }
}
