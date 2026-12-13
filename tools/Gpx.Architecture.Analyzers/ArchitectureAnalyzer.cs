using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Architecture;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ArchitectureAnalyzer : DiagnosticAnalyzer
{
    static DiagnosticDescriptor Rule(string id, string title, string message, DiagnosticSeverity severity = DiagnosticSeverity.Error)
        => new(id, title, message, "Architecture", severity, isEnabledByDefault: true);

    static readonly DiagnosticDescriptor Layer = Rule("GPA001", "Keep dependencies pointed towards core",
        "'{0}' cannot reference '{1}'. Use a core contract or move composition to Gpx.Desktop");
    static readonly DiagnosticDescriptor State = Rule("GPA002", "Keep subsystem writes private",
        "'{0}' exposes mutable state. Give the owner a private setter or a domain operation");
    static readonly DiagnosticDescriptor Wait = Rule("GPA003", "Do not block UI dispatch",
        "'{0}' can block the UI thread. Schedule the work outside the frame and notify when ready");
    static readonly DiagnosticDescriptor Allocation = Rule("GPA004", "Avoid per-item frame buffers",
        "'{0}' allocates inside a frame loop. Reuse storage or move the allocation outside the loop", DiagnosticSeverity.Warning);
    static readonly DiagnosticDescriptor Dependencies = Rule("GPA005", "Limit subsystem dependencies",
        "'{0}' takes {1} service types. Check whether it owns more than one responsibility", DiagnosticSeverity.Warning);
    static readonly DiagnosticDescriptor Complexity = Rule("GPA006", "Keep subsystem control flow local",
        "'{0}' has {1} decision points. Extract a coherent operation", DiagnosticSeverity.Warning);
    static readonly DiagnosticDescriptor Reflection = Rule("GPA007", "Avoid private reflection",
        "'{0}' searches non-public members by name. Use a typed contract that survives trimming");

    static readonly DiagnosticDescriptor Sibling = Rule("GPA008", "Route app units through AppCore",
        "'{0}' reaches into '{1}'. App units talk only to AppCore; add the operation to AppCore and forward it there");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [Layer, State, Wait, Allocation, Dependencies, Complexity, Reflection, Sibling];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(CheckReferences);
        context.RegisterSymbolAction(CheckOwner, SymbolKind.NamedType);
        context.RegisterOperationBlockStartAction(StartMethod);
    }

    // Roslyn sees transitive references too. The graph test also checks unused project edges.
    public static bool Allows(string from, string to) => from != to && (to == "Gpx" || from switch
    {
        "Gpx.Kit" => to == "Gpx.Components",
        "Gpx.Testing" => to == "Gpx.Platform.Headless",
        "Gpx.Testing.Mac" => to is "Gpx.Testing" or "Gpx.Platform.Mac" or "Gpx.Platform.Headless",
        "Gpx.Desktop" => to is "Gpx.Platform.Linux" or "Gpx.Platform.Mac" or "Gpx.Platform.Windows" or "Gpx.Renderer.Wgpu",
        _ => false,
    });

    static void CheckReferences(CompilationAnalysisContext context)
    {
        if (context.Compilation.AssemblyName is not { } name) return;
        foreach (var reference in context.Compilation.ReferencedAssemblyNames)
            if ((reference.Name == "Gpx" || reference.Name.StartsWith("Gpx.", StringComparison.Ordinal)) && !Allows(name, reference.Name))
                context.ReportDiagnostic(Diagnostic.Create(Layer, Location.None, name, reference.Name));
    }

    // AppCore is the hub; each unit owns one area of the app and depends on the hub only. A unit that needs another unit's
    // behaviour goes through an AppCore member, so the units stay independent and AppCore stays the one place that wires them.
    public static bool IsAppUnit(ITypeSymbol? type) => type is INamedTypeSymbol { ContainingType: null } named &&
        named.ContainingNamespace?.ToDisplayString() == "Gpx" &&
        named.Name is "AppAssets" or "AppSystemEvents" or "AppLifecycle" or "AppSubscriptions" or "AppGlobals" or "AppWindows";

    static bool IsOwner(INamedTypeSymbol type) => type.ContainingType is null &&
        type.ContainingNamespace.ToDisplayString() == "Gpx" &&
        type.Name is "AppCore" or "AppAssets" or "AppSystemEvents" or "AppLifecycle" or "AppWindows" or "SvgSourceCache" or "Window" or "WindowFrameScheduler" or "WindowViewCache" or "WindowViewReplay" or "WindowImages"
            or "WindowFocus" or "WindowFocusListeners" or "WindowInputDispatcher" or "WindowPointer"
            or "WindowSubscriptions" or "WindowAccessibility" or "AppSubscriptions" or "AppGlobals";

    static bool MutableCollection(ITypeSymbol type) => type is IArrayTypeSymbol ||
        type.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" &&
        type.Name is "List" or "IList" or "ICollection" or "Dictionary" or "IDictionary" or "Queue" or "Stack" or "HashSet" or "ISet" or "LinkedList";

    static void CheckOwner(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (!IsOwner(type)) return;
        foreach (var member in type.GetMembers())
        {
            if (IsAppUnit(type) && !member.IsImplicitlyDeclared && MemberType(member) is { } memberType && IsSibling(type, memberType))
                context.ReportDiagnostic(Diagnostic.Create(Sibling, member.Locations[0], type.Name, memberType.Name));
            if (member.IsImplicitlyDeclared || member.DeclaredAccessibility == Accessibility.Private) continue;
            if (member is IFieldSymbol field && MutableCollection(field.Type) ||
                member is IPropertySymbol property && MutableCollection(property.Type) ||
                member is IFieldSymbol { IsReadOnly: false, IsConst: false } or
                IPropertySymbol { ReturnsByRef: true } ||
                member is IPropertySymbol { SetMethod: { DeclaredAccessibility: not Accessibility.Private } setter }
                    && !(type.Name == "Window" && IsFacadeSetter(setter, context.CancellationToken)))
                context.ReportDiagnostic(Diagnostic.Create(State, member.Locations[0], member.ToDisplayString()));
        }
    }

    static ITypeSymbol? MemberType(ISymbol member) => member switch
    {
        IFieldSymbol f => f.Type,
        IPropertySymbol p => p.Type,
        IMethodSymbol { MethodKind: MethodKind.Ordinary } m => m.ReturnType,
        _ => null,
    };

    static bool IsSibling(INamedTypeSymbol unit, ITypeSymbol other) =>
        IsAppUnit(other) && !SymbolEqualityComparer.Default.Equals(unit, other.OriginalDefinition);

    static void CheckSibling(OperationAnalysisContext context)
    {
        if (context.ContainingSymbol.ContainingType is not { } unit || !IsAppUnit(unit)) return;
        ITypeSymbol? target = context.Operation switch
        {
            IMemberReferenceOperation r => r.Member.ContainingType,
            IInvocationOperation c => c.TargetMethod.ContainingType,
            IObjectCreationOperation n => n.Type,
            IVariableDeclaratorOperation d => d.Symbol.Type,
            _ => null,
        };
        if (target is not null && IsSibling(unit, target))
            context.ReportDiagnostic(Diagnostic.Create(Sibling, context.Operation.Syntax.GetLocation(), unit.Name, target.Name));
    }

    // The Window facade forwards writes or checks the UI thread. Auto-setters have no such boundary.
    static bool IsFacadeSetter(IMethodSymbol setter, CancellationToken token) =>
        setter.DeclaringSyntaxReferences.Any(r => r.GetSyntax(token) is
            AccessorDeclarationSyntax { Body: not null } or AccessorDeclarationSyntax { ExpressionBody: not null });

    static void StartMethod(OperationBlockStartAnalysisContext context)
    {
        if (context.OwningSymbol is not IMethodSymbol method) return;
        context.RegisterOperationAction(CheckReflection, OperationKind.Invocation);
        var type = method.ContainingType;
        if (IsAppUnit(type))
            context.RegisterOperationAction(CheckSibling, OperationKind.Invocation, OperationKind.FieldReference, OperationKind.PropertyReference,
                OperationKind.MethodReference, OperationKind.EventReference, OperationKind.ObjectCreation, OperationKind.VariableDeclarator);
        bool owner = IsOwner(type);
        bool frame = method.Name is "Render" or "RequestLayout" or "Prepaint" or "Paint" or "DrawFrame" or "DrawFrameCore" or "Repaint" or "DrawRoot";
        if (!owner && !frame) return;
        context.RegisterOperationAction(CheckWait, OperationKind.Invocation, OperationKind.PropertyReference);
        if (frame)
            context.RegisterOperationAction(CheckAllocation, OperationKind.ArrayCreation, OperationKind.ObjectCreation, OperationKind.Invocation);
        if (owner)
            context.RegisterOperationBlockEndAction(end => CheckComplexity(end, method));
    }

    static void CheckComplexity(OperationBlockAnalysisContext context, IMethodSymbol method)
    {
        if (method.MethodKind == MethodKind.Constructor)
        {
            int services = method.Parameters.Where(p => p.Type.IsReferenceType && p.Type.SpecialType == SpecialType.None)
                .Select(p => p.Type).Distinct(SymbolEqualityComparer.Default).Count();
            if (services > 6) context.ReportDiagnostic(Diagnostic.Create(Dependencies, method.Locations[0], method.ContainingType.Name, services));
        }
        int branches = context.OperationBlocks.SelectMany(b => b.DescendantsAndSelf()).Count(op =>
            op is IConditionalOperation or ILoopOperation or ISwitchCaseOperation or ISwitchExpressionArmOperation or ICatchClauseOperation);
        if (branches > 30) context.ReportDiagnostic(Diagnostic.Create(Complexity, method.Locations[0], method.Name, branches));
    }

    static void CheckReflection(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        if (call.TargetMethod.ContainingType.Name != "Type" || call.TargetMethod.ContainingType.ToDisplayString() != "System.Type" ||
            !call.Arguments.Any(a => a.Parameter?.Type.ToDisplayString() == "System.Reflection.BindingFlags"
                && a.Value.ConstantValue is { HasValue: true, Value: int flags } && (flags & (int)System.Reflection.BindingFlags.NonPublic) != 0)) return;
        // The metadata updater's shape check exists only in debug builds.
        if (context.ContainingSymbol.ContainingType.ToDisplayString() == "Gpx.HotReloadHints"
            && context.ContainingSymbol.Name is "Shape" or "SetupHash"
            && ((Microsoft.CodeAnalysis.CSharp.CSharpParseOptions)call.Syntax.SyntaxTree.Options).PreprocessorSymbolNames.Contains("DEBUG")) return;
        context.ReportDiagnostic(Diagnostic.Create(Reflection, call.Syntax.GetLocation(), call.TargetMethod.Name));
    }

    static void CheckWait(OperationAnalysisContext context)
    {
        if (InDeferredBody(context.Operation)) return;
        var member = context.Operation is IInvocationOperation call ? (ISymbol)call.TargetMethod :
            ((IPropertyReferenceOperation)context.Operation).Property;
        if (member.Name is not ("Wait" or "WaitAll" or "WaitAny" or "WaitOne" or "Result" or "Sleep" or "GetResult" or "Join")) return;
        var type = member.ContainingType.OriginalDefinition.ToDisplayString();
        bool blocks = type switch
        {
            "System.Threading.Thread" => member.Name is "Sleep" or "Join",
            "System.Threading.WaitHandle" or "System.Threading.SemaphoreSlim" or "System.Threading.ManualResetEventSlim" => true,
            "System.Threading.Tasks.Task" or "System.Threading.Tasks.Task<TResult>" or "System.Threading.Tasks.ValueTask<TResult>" => true,
            _ => member.Name == "GetResult" && type.StartsWith("System.Runtime.CompilerServices.", StringComparison.Ordinal)
                && type.Contains("TaskAwaiter"),
        };
        if (blocks) context.ReportDiagnostic(Diagnostic.Create(Wait, context.Operation.Syntax.GetLocation(), member.Name));
    }

    static bool InDeferredBody(IOperation op) => op.Syntax.Ancestors().Any(n =>
        n is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);

    static void CheckAllocation(OperationAnalysisContext context)
    {
        var op = context.Operation;
        if (op.IsImplicit || InDeferredBody(op)) return;
        if (op is IInvocationOperation invocation && (invocation.TargetMethod.Name is not ("ToList" or "ToArray" or "ToDictionary")
            || invocation.TargetMethod.ContainingType.ToDisplayString() != "System.Linq.Enumerable")) return;
        if (op is IObjectCreationOperation && (op.Type?.IsReferenceType != true || !MutableCollection(op.Type))) return;
        for (var parent = op.Parent; parent != null; parent = parent.Parent)
            if (parent.Parent is ILoopOperation loop && parent == loop.Body)
            {
                context.ReportDiagnostic(Diagnostic.Create(Allocation, op.Syntax.GetLocation(),
                    op.Type?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) ?? op.Syntax.ToString()));
                return;
            }
    }
}
