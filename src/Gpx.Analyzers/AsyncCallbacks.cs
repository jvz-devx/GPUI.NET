using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>An async lambda, anonymous method or method group passed directly as an argument for a synchronous callback parameter of
/// a public Gpx, Gpx.Components or Gpx.Kit method (<see cref="AsyncCallbacks.Find"/>).</summary>
internal sealed class AsyncCallbackBinding(IDelegateCreationOperation creation, IParameterSymbol parameter, IMethodSymbol method, bool guarded)
{
    /// <summary>The conversion of the async function to the parameter's delegate type.</summary>
    public IDelegateCreationOperation Creation { get; } = creation;

    /// <summary>The callback parameter, as bound (constructed).</summary>
    public IParameterSymbol Parameter { get; } = parameter;

    /// <summary>The called method or constructor.</summary>
    public IMethodSymbol Method { get; } = method;

    /// <summary>The call binds to an <c>[Obsolete(error: true)]</c> guard overload, so the compiler already reports CS0619 here.</summary>
    public bool Guarded { get; } = guarded;

    /// <summary>The lambda or anonymous method, or null for a method group.</summary>
    public AnonymousFunctionExpressionSyntax? Function => Creation.Target.Syntax as AnonymousFunctionExpressionSyntax;

    /// <summary>Where GPX0001 points: the <c>async</c> keyword of a lambda, or the whole method group.</summary>
    public Location Location => Function is { } function ? function.AsyncKeyword.GetLocation() : Creation.Target.Syntax.GetLocation();
}

internal static class AsyncCallbacks
{
    /// <summary>The binding when <paramref name="creation"/> turns an async function into the delegate for a synchronous Gpx callback
    /// parameter, else null. A parameter is synchronous when its declared delegate returns void or a type that is not task-like
    /// (a type parameter such as the <c>R</c> of <c>Update&lt;R&gt;</c> counts: an async lambda would make it a Task the method
    /// never awaits). Calls bound to an <c>[Obsolete(error: true)]</c> guard are returned with <see cref="AsyncCallbackBinding.Guarded"/>
    /// set, whatever the parameter's delegate returns. Only arguments are considered, through implicit or explicit conversions and conditional (?:) branches.
    /// A delegate first stored in a local, field, property or event is not followed.</summary>
    public static AsyncCallbackBinding? Find(IDelegateCreationOperation creation, GpxSymbols gpx)
    {
        bool isAsync = creation.Target switch
        {
            IAnonymousFunctionOperation function => function.Symbol.IsAsync,
            IMethodReferenceOperation reference => reference.Method.IsAsync,
            _ => false,
        };
        if (!isAsync) return null;
        IOperation current = creation;
        while (current.Parent is IConversionOperation or IConditionalOperation) current = current.Parent;
        if (current.Parent is not IArgumentOperation { Parameter: { } parameter }) return null;
        if (parameter.ContainingSymbol is not IMethodSymbol method || !gpx.IsGpx(method) || !IsPublic(method)) return null;
        // A guard overload ([Obsolete(error: true)], taking a ValueTask delegate) already fails with CS0619; the binding is still
        // returned, marked Guarded, so the code fix can repair it. The analyzer skips guarded bindings.
        bool guarded = gpx.IsObsoleteError(method);
        if (!guarded && !IsSynchronous(parameter.OriginalDefinition.Type, gpx)) return null;
        return new AsyncCallbackBinding(creation, parameter, method, guarded);
    }

    /// <summary>True for a delegate type whose Invoke returns void or a type that is not task-like.</summary>
    public static bool IsSynchronous(ITypeSymbol type, GpxSymbols gpx) =>
        type is INamedTypeSymbol { DelegateInvokeMethod: { } invoke } && (invoke.ReturnsVoid || !gpx.IsTaskLike(invoke.ReturnType));

    static bool IsPublic(IMethodSymbol method)
    {
        if (method.DeclaredAccessibility != Accessibility.Public) return false;
        // The outermost type decides visibility; nested extension containers (C# 14 extension blocks) are not checked themselves.
        var type = method.ContainingType;
        while (type?.ContainingType is not null) type = type.ContainingType;
        return type is null || type.DeclaredAccessibility == Accessibility.Public;
    }
}
