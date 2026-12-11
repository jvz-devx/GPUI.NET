using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX6008: an application (console or windows executable) that creates a Kit overlay (Dialog, ContextMenu, DropdownMenu,
/// Select, Popover, Tooltip, CommandPalette) and never calls <c>Kit.Root</c> or <c>new KitRoot(...)</c>. <c>Overlays.Request</c> throws
/// in a window without a Kit.Root. Reported once, at the first overlay in source order. Libraries are skipped: the root may live in the
/// app that uses them.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OverlayWithoutKitRootAnalyzer : DiagnosticAnalyzer
{
    static readonly string[] s_overlays = ["Dialog", "ContextMenu", "DropdownMenu", "Select", "Popover", "Tooltip", "CommandPalette"];

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.OverlayWithoutKitRoot);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var compilation = start.Compilation;
            if (compilation.Options.OutputKind is not (OutputKind.ConsoleApplication or OutputKind.WindowsApplication)) return;
            if (GpxSymbols.TryCreate(compilation) is not { Kit: { } kit }) return;
            if (KitMayBeRootedElsewhere(compilation, kit.ContainingAssembly)) return;
            var overlayTypes = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
            foreach (string name in s_overlays)
                if (compilation.GetTypeByMetadataName("Gpx.ComponentKit." + name) is { } type) overlayTypes.Add(type);
            var overlaySet = overlayTypes.ToImmutable();
            bool IsOverlay(ITypeSymbol type) => overlaySet.Contains(type.OriginalDefinition, SymbolEqualityComparer.Default);
            var kitRoot = compilation.GetTypeByMetadataName("Gpx.ComponentKit.Base.KitRoot");
            int sawRoot = 0;
            var overlays = new ConcurrentBag<(Location Location, string What)>();
            start.RegisterOperationAction(operation =>
            {
                switch (operation.Operation)
                {
                    case IInvocationOperation { TargetMethod: { IsStatic: true } method } call when SymbolEqualityComparer.Default.Equals(method.ContainingType, kit):
                        if (method.Name == "Root") System.Threading.Interlocked.Exchange(ref sawRoot, 1);
                        else if (IsOverlay(method.ReturnType) && System.Array.IndexOf(s_overlays, method.Name) >= 0)
                            overlays.Add((CallName.Location(call), "Kit." + method.Name));
                        break;
                    case IObjectCreationOperation { Type: INamedTypeSymbol type } creation:
                        if (kitRoot is not null && SymbolEqualityComparer.Default.Equals(type, kitRoot)) System.Threading.Interlocked.Exchange(ref sawRoot, 1);
                        else if (IsOverlay(type)) overlays.Add((creation.Syntax.GetLocation(), "new " + type.Name));
                        break;
                }
            }, OperationKind.Invocation, OperationKind.ObjectCreation);
            start.RegisterCompilationEndAction(end =>
            {
                if (System.Threading.Volatile.Read(ref sawRoot) != 0 || overlays.IsEmpty) return;
                // The first overlay in source order, so the report does not depend on which thread saw what first.
                var first = overlays
                    .OrderBy(o => o.Location.SourceTree?.FilePath ?? "", System.StringComparer.Ordinal)
                    .ThenBy(o => o.Location.SourceSpan.Start)
                    .First();
                end.ReportDiagnostic(Diagnostic.Create(GpxRules.OverlayWithoutKitRoot, first.Location, first.What));
            });
        });
    }

    /// <summary>True when another referenced assembly also builds on Gpx.Kit (a shared UI library next to the app project, as
    /// KitGallery is for KitGalleryLinux). Its compiled code may call Kit.Root, and the analyzer cannot see into it, so the rule
    /// stays off rather than guess.</summary>
    static bool KitMayBeRootedElsewhere(Compilation compilation, IAssemblySymbol kit)
    {
        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (SymbolEqualityComparer.Default.Equals(assembly, kit)) continue;
            foreach (var module in assembly.Modules)
                foreach (var reference in module.ReferencedAssemblies)
                    if (reference.Name == kit.Identity.Name) return true;
        }
        return false;
    }
}
