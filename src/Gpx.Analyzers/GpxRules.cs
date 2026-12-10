using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers;

/// <summary>Every GPX diagnostic descriptor. IDs: 0xxx async-callback binding and infrastructure, 1xxx ownership and borrowing,
/// 2xxx state mutation and notification, 3xxx thread affinity, 4xxx async lifetimes, 5xxx resource disposal, 6xxx render phases,
/// 7xxx cache invalidation, 8xxx Native AOT. Error: the runtime throws or the program is wrong whenever the code runs. Warning:
/// likely wrong. Info: style. Each message ends in "Fix: ..." and each rule has a section in docs/ANALYZERS.md (anchor
/// <c>#gpxNNNN</c>), which the help link opens. Add a rule here, list it in AnalyzerReleases.Unshipped.md, and document it.</summary>
internal static class GpxRules
{
    public const string HelpBase = "https://github.com/jvz-devx/GPUI.NET/blob/main/docs/ANALYZERS.md#";

    public static readonly DiagnosticDescriptor AsyncCallback = Rule("GPX0001", "Gpx.Async", DiagnosticSeverity.Error,
        "Async lambda or method group passed to a synchronous Gpx callback",
        "Async {0} passed to synchronous callback '{1}' of '{2}'. Gpx does not await it, so everything after the first await runs after the callback returned, outside its update or lease. Fix: keep the callback synchronous and start the async work inside it with cx.Spawn(async ...).",
        "Gpx calls this callback synchronously and ignores the task an async lambda would produce. Start async work with cx.Spawn inside a synchronous callback, then apply its result in a separate synchronous update.");

    static DiagnosticDescriptor Rule(string id, string category, DiagnosticSeverity severity, string title, string message, string description) =>
        new(id, title, message, category, severity, isEnabledByDefault: true, description, HelpBase + id.ToLowerInvariant());
}
