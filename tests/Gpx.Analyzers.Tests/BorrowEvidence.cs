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
        var run = Runtime.EntryPoint(Diagnostics(markup), "Run");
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
        var run = Runtime.EntryPoint(Diagnostics(markup), "Run");
        try { run.Invoke(null, null); }
        catch (TargetInvocationException thrown) { throw new AssertionException($"expected Probe.Run() to return normally, got {thrown.InnerException}"); }
    }

    /// <summary><see cref="Verify.Diagnostics"/> for one file compiled with Gpx.Platform.Headless as well (TestAppContext).</summary>
    public static Compilation Diagnostics(string markup) =>
        Verify.CheckDiagnostics([markup], Compiler.GpxAssembly("Gpx.Platform.Headless"));
}
