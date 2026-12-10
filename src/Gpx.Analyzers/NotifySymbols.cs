using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>The Gpx types the notification and lifetime rules (GPX2xxx, GPX5xxx) key on, resolved once per compilation. Lane-local
/// until the shared GpxSymbols grows these members; null when the compilation does not reference Gpx.</summary>
internal sealed class NotifySymbols
{
    NotifySymbols(GpxSymbols gpx, Compilation compilation)
    {
        Gpx = gpx;
        Compilation = compilation;
        Entity = compilation.GetTypeByMetadataName("Gpx.Entity`1");
        AnyEntity = compilation.GetTypeByMetadataName("Gpx.AnyEntity");
        Window = compilation.GetTypeByMetadataName("Gpx.Window");
        AnyWindowHandle = compilation.GetTypeByMetadataName("Gpx.AnyWindowHandle");
        WindowHandle = compilation.GetTypeByMetadataName("Gpx.WindowHandle`1");
        Render = compilation.GetTypeByMetadataName("Gpx.IRender`1");
        SurfaceSource = compilation.GetTypeByMetadataName("Gpx.SurfaceSource");
        Subscription = compilation.GetTypeByMetadataName("Gpx.Subscription");
        ContextExtensions = compilation.GetTypeByMetadataName("Gpx.ContextExtensions");
        ThemeExtensions = compilation.GetTypeByMetadataName("Gpx.Styling.ThemeExtensions");
        ActiveTheme = compilation.GetTypeByMetadataName("Gpx.Styling.ActiveTheme");
    }

    public GpxSymbols Gpx { get; }
    public Compilation Compilation { get; }
    public INamedTypeSymbol App => Gpx.App;
    public INamedTypeSymbol? Context => Gpx.Context;
    public INamedTypeSymbol? Entity { get; }
    public INamedTypeSymbol? AnyEntity { get; }
    public INamedTypeSymbol? Window { get; }
    public INamedTypeSymbol? AnyWindowHandle { get; }
    public INamedTypeSymbol? WindowHandle { get; }
    public INamedTypeSymbol? Render { get; }
    public INamedTypeSymbol? SurfaceSource { get; }
    public INamedTypeSymbol? Subscription { get; }
    public INamedTypeSymbol? ContextExtensions { get; }
    public INamedTypeSymbol? ThemeExtensions { get; }
    public INamedTypeSymbol? ActiveTheme { get; }

    public static NotifySymbols? TryCreate(Compilation compilation) =>
        GpxSymbols.TryCreate(compilation) is { } gpx ? new NotifySymbols(gpx, compilation) : null;

    /// <summary>True when <paramref name="method"/> is the member <paramref name="name"/> declared on <paramref name="type"/> (generic
    /// definitions compared, so <c>Context&lt;Foo&gt;.Notify</c> matches <c>Context&lt;T&gt;.Notify</c>).</summary>
    public static bool Is(IMethodSymbol method, INamedTypeSymbol? type, string name) =>
        type is not null && method.Name == name && SymbolEqualityComparer.Default.Equals(method.ContainingType?.OriginalDefinition, type);

    public static bool IsType(ITypeSymbol? type, INamedTypeSymbol? definition) =>
        definition is not null && SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, definition);

    /// <summary>True for a constructed <c>Context&lt;T&gt;</c>.</summary>
    public bool IsContext(ITypeSymbol? type) => Gpx.IsContext(type);

    /// <summary>True for <c>Window</c>.</summary>
    public bool IsWindow(ITypeSymbol? type) => IsType(type, Window);

    /// <summary>True for <c>AnyWindowHandle</c> and <c>WindowHandle&lt;V&gt;</c>.</summary>
    public bool IsWindowHandle(ITypeSymbol? type)
    {
        for (var t = type as INamedTypeSymbol; t is not null; t = t.BaseType)
            if (IsType(t, AnyWindowHandle)) return true;
        return false;
    }

    /// <summary>When <paramref name="invocation"/> notifies an entity (<c>cx.Notify()</c>, <c>entity.Notify(app)</c> or
    /// <c>app.Notify(id)</c>), the expression it notifies through: a context (<paramref name="context"/>, for <c>cx.Notify()</c>,
    /// <c>cx.Entity.Notify(app)</c> and <c>app.Notify(cx.EntityId)</c>) or an entity handle (<paramref name="entity"/>, for
    /// <c>e.Notify(app)</c> and <c>app.Notify(e.Id)</c>). False for any other call.</summary>
    public bool IsNotify(IInvocationOperation invocation, out IOperation? context, out IOperation? entity)
    {
        context = entity = null;
        var method = invocation.TargetMethod;
        if (method.Name != "Notify") return false;
        if (Is(method, Context, "Notify") && method.Parameters.Length == 0) context = invocation.Instance;
        else if (Is(method, Entity, "Notify")) entity = invocation.Instance;
        else if (Is(method, App, "Notify") && invocation.Arguments.Length == 1)
        {
            switch (NotifyFlow.Unwrap(invocation.Arguments[0].Value))
            {
                case IPropertyReferenceOperation { Property.Name: "EntityId" } id when IsContext(id.Property.ContainingType): context = id.Instance; break;
                case IPropertyReferenceOperation { Property.Name: "Id" } id when IsType(id.Property.ContainingType, AnyEntity): entity = id.Instance; break;
                default: return true;
            }
        }
        else return false;
        if (NotifyFlow.Unwrap(entity) is IPropertyReferenceOperation { Property.Name: "Entity" } owner && IsContext(owner.Property.ContainingType))
        {
            context = owner.Instance;
            entity = null;
        }
        return true;
    }

    /// <summary>The <c>IRender&lt;T&gt;.Render</c> implementation when <paramref name="method"/> is one, else null.</summary>
    public IMethodSymbol? RenderInterfaceMethod(IMethodSymbol method)
    {
        if (Render is null || method.Name != "Render" && method.ExplicitInterfaceImplementations.Length == 0) return null;
        if (method.ContainingType is not { } type) return null;
        foreach (var candidate in type.AllInterfaces)
        {
            if (!SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, Render)) continue;
            foreach (var member in candidate.GetMembers("Render"))
                if (member is IMethodSymbol render && SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(render), method))
                    return render;
        }
        return null;
    }
}

/// <summary>Operation-tree helpers shared by the GPX2xxx and GPX5xxx rules (lane-local; see <see cref="NotifySymbols"/>).</summary>
internal static class NotifyFlow
{
    /// <summary>Strips conversions and parentheses.</summary>
    public static IOperation? Unwrap(IOperation? operation)
    {
        while (operation is IConversionOperation or IParenthesizedOperation)
            operation = operation is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)operation).Operand;
        return operation;
    }

    /// <summary>The symbol an expression names when it is a plain local, parameter, field or property read (the last two on
    /// <c>this</c> or static), else null. Two expressions with the same key denote the same value while the symbol is not
    /// reassigned.</summary>
    public static ISymbol? Key(IOperation? operation) => Unwrap(operation) switch
    {
        ILocalReferenceOperation local => local.Local,
        IParameterReferenceOperation parameter => parameter.Parameter,
        IFieldReferenceOperation { Instance: null or IInstanceReferenceOperation } field => field.Field,
        IPropertyReferenceOperation { Instance: null or IInstanceReferenceOperation, Arguments.Length: 0 } property => property.Property,
        _ => null,
    };

    /// <summary>The invocation's receiver: <c>Instance</c>, or the first argument of an extension method called in reduced form.</summary>
    public static IOperation? Receiver(IInvocationOperation invocation) =>
        invocation.Instance ?? (invocation.TargetMethod.IsExtensionMethod && invocation.Arguments.Length > 0 ? invocation.Arguments[0].Value : null);

    /// <summary>The lambda passed for the parameter at <paramref name="ordinal"/>, or null (method groups and stored delegates are
    /// not followed).</summary>
    public static IAnonymousFunctionOperation? LambdaArgument(IInvocationOperation invocation, int ordinal)
    {
        foreach (var argument in invocation.Arguments)
            if (argument.Parameter?.Ordinal == ordinal)
                return Unwrap(argument.Value) is IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda } ? lambda : null;
        return null;
    }

    /// <summary>The argument passed for the parameter at <paramref name="ordinal"/>.</summary>
    public static IOperation? Argument(IInvocationOperation invocation, int ordinal)
    {
        foreach (var argument in invocation.Arguments)
            if (argument.Parameter?.Ordinal == ordinal) return argument.Value;
        return null;
    }

    /// <summary>True when <paramref name="operation"/> runs every time <paramref name="body"/> runs to its end: it is not nested in a
    /// branch (if, ?:, switch, ??, ??=, ?., the right side of &amp;&amp; or ||), a loop, a catch clause or a nested function, and no
    /// return, throw, break, continue or goto of the same function comes before it.</summary>
    public static bool IsUnconditional(IOperation operation, IOperation body)
    {
        IOperation child = operation;
        for (var parent = operation.Parent; ; child = parent, parent = parent.Parent)
        {
            if (parent is null) return false;
            if (ReferenceEquals(parent, body)) break;
            switch (parent)
            {
                case IConditionalOperation conditional when !ReferenceEquals(child, conditional.Condition):
                case ISwitchOperation switchStatement when !ReferenceEquals(child, switchStatement.Value):
                case ISwitchExpressionOperation switchExpression when !ReferenceEquals(child, switchExpression.Value):
                case ICoalesceOperation coalesce when !ReferenceEquals(child, coalesce.Value):
                case ICoalesceAssignmentOperation coalesceAssignment when ReferenceEquals(child, coalesceAssignment.Value):
                case IConditionalAccessOperation access when ReferenceEquals(child, access.WhenNotNull):
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } binary when ReferenceEquals(child, binary.RightOperand):
                case ILoopOperation:
                case ICatchClauseOperation:
                case IAnonymousFunctionOperation:
                case ILocalFunctionOperation:
                    return false;
            }
        }
        int start = operation.Syntax.SpanStart;
        foreach (var jump in body.Descendants())
        {
            if (jump.Syntax.SpanStart >= start || jump.IsImplicit) continue;
            if (jump is IReturnOperation or IThrowOperation or IBranchOperation && InSameFunction(jump, body)) return false;
        }
        return true;
    }

    /// <summary>True when no lambda or local function lies between <paramref name="operation"/> and <paramref name="body"/>.</summary>
    public static bool InSameFunction(IOperation operation, IOperation body)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, body)) return true;
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation) return false;
        }
        return false;
    }

    /// <summary>The innermost lambda or local function containing <paramref name="operation"/>, or null when it sits directly in the
    /// member body.</summary>
    public static IOperation? EnclosingFunction(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation) return parent;
        return null;
    }
}
