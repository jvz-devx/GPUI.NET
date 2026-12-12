using System.Reflection;
using System.Runtime.Loader;
using Gpx.Testing;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers.Tests;

/// <summary>Runs compiled probes, so a code fix can be checked against what the code did before it. The probe assembly is emitted
/// in memory and loaded into its own load context; Gpx and the framework resolve to the copies this test process already uses, so
/// the probe can be driven with a real headless app.</summary>
public static class Runtime
{
    /// <summary>Emits <paramref name="compilation"/> and calls the public static method <c>Probe.<paramref name="method"/></c>.
    /// Analyzer diagnostics play no part (as in a build with analyzers off); a compile error fails the test.</summary>
    public static object? Invoke(Compilation compilation, string method, params object?[] arguments)
    {
        var target = EntryPoint(compilation, method);
        try { return target.Invoke(null, arguments); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    internal static MethodInfo EntryPoint(Compilation compilation, string method)
    {
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        if (!emitted.Success)
            Assert.Fail("probe does not compile:\n  " + string.Join("\n  ", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(Compiler.Describe)));
        image.Position = 0;
        var assembly = new AssemblyLoadContext($"probe-{Guid.NewGuid():N}").LoadFromStream(image);
        return assembly.GetType("Probe")?.GetMethod(method, BindingFlags.Public | BindingFlags.Static)
            ?? throw new AssertionException($"Probe.{method} not found");
    }
}
