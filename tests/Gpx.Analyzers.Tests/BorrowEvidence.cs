using System.Reflection;
using Gpx.Testing;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers.Tests;

/// <summary>Severity evidence for the 1xxx Error rules: a probe is checked for its marked diagnostics, then compiled against the real
/// Gpx and Gpx.Platform.Headless assemblies, loaded, and its <c>Probe.Run()</c> executed on a headless app. The run must throw the
/// exception the rule front-runs, so every flagged shape is shown to fail at run time, not just assumed to.</summary>
public static class BorrowEvidence
{
    /// <summary>Verifies the markup, then runs <c>Probe.Run()</c> and requires an exception named <paramref name="exception"/>
    /// (the thrown one or any inner exception).</summary>
    public static void Throws(string markup, string exception, string? message = null)
    {
        var compilation = Diagnostics(markup);
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, "probe does not compile:\n  " + string.Join("\n  ", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        var assembly = Assembly.Load(image.ToArray());
        var run = assembly.GetType("Probe")?.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)
            ?? throw new AssertionException("probe has no public static Probe.Run()");
        try { run.Invoke(null, null); }
        catch (TargetInvocationException thrown)
        {
            for (Exception? e = thrown.InnerException; e is not null; e = e.InnerException)
                if (e.GetType().Name == exception && (message is null || e.Message.Contains(message, StringComparison.Ordinal))) return;
            throw new AssertionException($"expected {exception} {message}, got {thrown.InnerException}");
        }
        throw new AssertionException($"expected {exception}; Probe.Run() returned normally");
    }

    /// <summary>Verifies the markup, then runs <c>Probe.Run()</c> and requires it to return normally: the fixed shape of a rule works.</summary>
    public static void Runs(string markup)
    {
        var compilation = Diagnostics(markup);
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, "probe does not compile:\n  " + string.Join("\n  ", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        var run = Assembly.Load(image.ToArray()).GetType("Probe")?.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)
            ?? throw new AssertionException("probe has no public static Probe.Run()");
        try { run.Invoke(null, null); }
        catch (TargetInvocationException thrown) { throw new AssertionException($"expected Probe.Run() to return normally, got {thrown.InnerException}"); }
    }

    /// <summary><see cref="Verify.Diagnostics"/> for one file compiled with Gpx.Platform.Headless as well (TestAppContext).</summary>
    public static Compilation Diagnostics(string markup)
    {
        var (source, expected) = Markup.Parse(markup);
        var compilation = Compiler.Compile(source).AddReferences(Compiler.GpxAssembly("Gpx.Platform.Headless"));
        var actual = Compiler.Diagnostics(compilation);
        var want = expected.Select(e => $"{e.Id} {e.Span}").ToList();
        var got = actual.Select(d => $"{d.Id} {d.Location.SourceSpan}").ToList();
        if (!want.SequenceEqual(got))
            Assert.Fail("diagnostics differ\n  expected:\n    " + string.Join("\n    ", expected.Select(e => $"{e.Id} '{source.Substring(e.Span.Start, e.Span.Length)}' at {e.Span}")) +
                        "\n  actual:\n    " + string.Join("\n    ", actual.Select(Compiler.Describe)));
        return compilation;
    }
}
