namespace Gpx.Analyzers;

/// <summary>The unconditional-statement and same-entity helpers (RULE-CATALOG ground rule 5 and "same-entity helper"). The entity
/// resolver (<see cref="EntitySymbol"/>) is shared with the 1xxx borrow rules, which key their leases on it.</summary>
internal static class Statements
{
    /// <summary>The outermost operation of the executable body containing the operation.</summary>
    public static IOperation Root(IOperation operation)
    {
        while (operation.Parent is { } parent) operation = parent;
        return operation;
    }

    /// <summary>The direct operations of a function body: every descendant except the bodies of nested lambdas, anonymous methods and
    /// local functions, which run at another time (or on another thread).</summary>
    public static IEnumerable<IOperation> Direct(IOperation body)
    {
        var stack = new Stack<IOperation>();
        stack.Push(body);
        while (stack.Count > 0)
        {
            var operation = stack.Pop();
            yield return operation;
            foreach (var child in operation.ChildOperations)
                if (child is not (IAnonymousFunctionOperation or ILocalFunctionOperation)) stack.Push(child);
        }
    }

    /// <summary>A local's initializer and declaration if no direct assignment or ref/out argument
    /// replaces it. Only the upgrade rule also accepts a pattern binding as the declaration.</summary>
    public static (IOperation Initializer, IOperation Declarator)? SingleInitializer(IEnumerable<IOperation> operations,
        ILocalSymbol local, bool singleUse = false, bool patterns = false)
    {
        (IOperation? Value, IOperation? Declaration) source = default;
        int reads = 0;
        foreach (var operation in operations)
            switch (operation)
            {
                case IVariableDeclaratorOperation declarator when SymbolEqualityComparer.Default.Equals(declarator.Symbol, local):
                    source = (declarator.Initializer?.Value ?? (declarator.Parent as IVariableDeclarationOperation)?.Initializer?.Value, declarator);
                    break;
                case IDeclarationPatternOperation pattern when patterns && SymbolEqualityComparer.Default.Equals(pattern.DeclaredSymbol, local):
                    source = (pattern.Parent is IRecursivePatternOperation { Parent: IIsPatternOperation outer } ? outer.Value
                        : (pattern.Parent as IIsPatternOperation)?.Value, pattern);
                    break;
                case IRecursivePatternOperation recursive when patterns && SymbolEqualityComparer.Default.Equals(recursive.DeclaredSymbol, local):
                    source = ((recursive.Parent as IIsPatternOperation)?.Value, recursive);
                    break;
                case ILocalReferenceOperation reference when singleUse && SymbolEqualityComparer.Default.Equals(reference.Local, local):
                    if (++reads > 1) return null;
                    break;
                case IAssignmentOperation { Target: ILocalReferenceOperation target } when SymbolEqualityComparer.Default.Equals(target.Local, local):
                case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out, Value: ILocalReferenceOperation passed } when SymbolEqualityComparer.Default.Equals(passed.Local, local):
                    return null;
            }
        return source is ({ } value, { } declaration) && (!singleUse || reads == 1) ? (Unwrap(value), declaration) : null;
    }

    /// <summary>The called method and arguments of an invocation or object creation.</summary>
    public static (IMethodSymbol? Method, ImmutableArray<IArgumentOperation> Arguments) Call(IOperation? operation) => operation switch
    {
        IInvocationOperation call => (call.TargetMethod, call.Arguments),
        IObjectCreationOperation creation => (creation.Constructor, creation.Arguments),
        _ => (null, ImmutableArray<IArgumentOperation>.Empty),
    };

    /// <summary>The executable member body, including expression-bodied methods.</summary>
    public static IOperation? MemberBody(IOperation operation) => Root(operation) switch
    {
        IMethodBodyOperation method => method.BlockBody ?? method.ExpressionBody,
        var root => root,
    };

    /// <summary>The receiver of the nearest enclosing conditional access.</summary>
    public static IOperation? ConditionalReceiver(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            if (parent is IConditionalAccessOperation access) return access.Operation;
        return null;
    }

    /// <summary>The operation under implicit and explicit conversions and parentheses.</summary>
    public static IOperation Unwrap(IOperation operation)
    {
        while (operation is IConversionOperation or IParenthesizedOperation)
            operation = operation is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)operation).Operand;
        return operation;
    }

    public static ISymbol? ReferencedSymbol(IOperation operation) => operation switch
    {
        ILocalReferenceOperation local => local.Local,
        IParameterReferenceOperation parameter => parameter.Parameter,
        IFieldReferenceOperation field => field.Field,
        IPropertyReferenceOperation property => property.Property,
        _ => null,
    };

    /// <summary>True when <paramref name="operation"/> runs every time its function body runs (catalog ground rule 5): it is not nested
    /// in an <c>if</c> or <c>?:</c> branch, a <c>switch</c> section or arm, the right side of <c>&amp;&amp;</c>, <c>||</c>, <c>??</c> or
    /// <c>??=</c>, the part after <c>?.</c>, a <c>catch</c>, a loop, a lambda or a local function. Conditions themselves (an <c>if</c>
    /// condition, the left side of <c>&amp;&amp;</c>) are unconditional. The function body is the innermost one (method, lambda or local
    /// function); a statement after an early <c>return</c> is still called unconditional.</summary>
    public static bool IsUnconditional(IOperation operation)
    {
        for (IOperation? child = operation, parent = operation.Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            switch (parent)
            {
                case IAnonymousFunctionOperation or ILocalFunctionOperation or IMethodBodyOperation or IConstructorBodyOperation:
                    return true;
                case IConditionalOperation conditional when !ReferenceEquals(conditional.Condition, child):
                case ISwitchCaseOperation or ISwitchExpressionArmOperation:
                case ILoopOperation:
                case ICatchClauseOperation:
                case ICoalesceOperation coalesce when !ReferenceEquals(coalesce.Value, child):
                case ICoalesceAssignmentOperation coalesceAssignment when ReferenceEquals(coalesceAssignment.Value, child):
                case IConditionalAccessOperation access when !ReferenceEquals(access.Operation, child):
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } binary
                    when ReferenceEquals(binary.RightOperand, child):
                    return false;
            }
        }
        return true;
    }

    /// <summary>True when <paramref name="a"/> and <paramref name="b"/> denote the same entity (<see cref="EntitySymbol"/>). A Context
    /// parameter of a lambda passed to <c>x.Update</c> (an <see cref="CallbackTiming.InlineLeased"/> callback on an entity receiver)
    /// denotes <c>x</c>. Anything else is not proven the same.</summary>
    public static bool IsSameEntity(IOperation a, IOperation b, GpxSymbols gpx, CallbackTimingTable table)
    {
        var left = Resolve(a, gpx, table, 0);
        var right = Resolve(b, gpx, table, 0);
        return left is not null && SymbolEqualityComparer.Default.Equals(left, right);
    }

    static ISymbol? Resolve(IOperation operation, GpxSymbols gpx, CallbackTimingTable table, int depth)
    {
        if (depth > 4) return null;
        var symbol = EntitySymbol(operation, gpx);
        return symbol is IParameterSymbol parameter ? LeasedEntityOf(parameter, operation, gpx, table, depth) ?? parameter : symbol;
    }

    /// <summary>The symbol that stands for the entity <paramref name="operation"/> evaluates to, or null:
    /// <list type="bullet">
    /// <item>a parameter, a local, or a field or property of <c>this</c> (or static);</item>
    /// <item>for a local declared with an initializer and never written again (no assignment, ref/out, increment), what the
    /// initializer stands for;</item>
    /// <item>for <c>c.Entity</c>, <c>c.WeakEntity</c>, <c>e.Downgrade()</c>, <c>w.Upgrade()</c> and <c>h.RootView</c>, what
    /// <c>c</c>, <c>e</c>, <c>w</c> or the window handle <c>h</c> stands for (a Context stands for its own entity);</item>
    /// <item>through conversions, parentheses, <c>!</c> and the receiver of <c>?.</c>.</item>
    /// </list>
    /// Calls, collection elements and members of other objects give null.</summary>
    public static ISymbol? EntitySymbol(IOperation? operation, GpxSymbols gpx) => EntitySymbol(operation, gpx, 0);

    static ISymbol? EntitySymbol(IOperation? operation, GpxSymbols gpx, int depth)
    {
        switch (NotifyFlow.Unwrap(operation))
        {
            case IPropertyReferenceOperation { Property.Name: "Entity" or "WeakEntity", Instance: { } instance } when gpx.IsContext(instance.Type):
                return EntitySymbol(instance, gpx, depth);
            case IPropertyReferenceOperation { Property.Name: "RootView" } property when GpxSymbols.Is(property.Property.ContainingType, gpx.WindowHandle):
                return EntitySymbol(property.Instance, gpx, depth);
            case IInvocationOperation { TargetMethod.Name: "Downgrade" or "Upgrade", Arguments.Length: 0 } call
                when GpxSymbols.Is(call.TargetMethod.ContainingType, gpx.Entity) || GpxSymbols.Is(call.TargetMethod.ContainingType, gpx.WeakEntity):
                return EntitySymbol(call.Instance, gpx, depth);
            case IConditionalAccessInstanceOperation instance:
                return EntitySymbol(ConditionalReceiver(instance), gpx, depth);
            case IParameterReferenceOperation parameter:
                return parameter.Parameter;
            case ILocalReferenceOperation local:
                return depth < 4 && AliasOf(local) is { } source && EntitySymbol(source, gpx, depth + 1) is { } aliased ? aliased : local.Local;
            case IFieldReferenceOperation field when field.Instance is null or IInstanceReferenceOperation:
                return field.Field;
            case IPropertyReferenceOperation property when property.Arguments.IsEmpty && property.Instance is null or IInstanceReferenceOperation:
                return property.Property;
            default:
                return null;
        }
    }

    /// <summary>The value a local is declared with when it is never written again, else null: the initializer of
    /// <c>var x = v</c>, the operand of <c>v is var x</c> or <c>v is T x</c>, or the matching element of
    /// <c>var (x, y) = (v, w)</c>.</summary>
    internal static IOperation? AliasOf(ILocalReferenceOperation reference)
    {
        var local = reference.Local;
        if (local.IsRef) return null;
        var root = Statements.Root(reference);
        IOperation? initializer = null;
        foreach (var operation in root.Descendants())
        {
            if (operation is IVariableDeclaratorOperation declarator && SymbolEqualityComparer.Default.Equals(declarator.Symbol, local))
                initializer = declarator.Initializer?.Value;
            else if (operation is IDeclarationPatternOperation { Parent: IIsPatternOperation pattern } declaration &&
                     SymbolEqualityComparer.Default.Equals(declaration.DeclaredSymbol, local))
                initializer = pattern.Value;
            else if (operation is ILocalReferenceOperation other && SymbolEqualityComparer.Default.Equals(other.Local, local) && IsWrite(other))
            {
                if (initializer is not null || DeconstructedFrom(other) is not { } element) return null;
                initializer = element;
            }
        }
        return initializer;
    }

    /// <summary>For <c>x</c> declared in <c>var (x, y) = (v, w)</c> or <c>(var x, var y) = (v, w)</c>, the element <c>v</c>; else
    /// null.</summary>
    static IOperation? DeconstructedFrom(ILocalReferenceOperation declared)
    {
        if (!declared.IsDeclaration) return null;
        IOperation element = declared.Parent is IDeclarationExpressionOperation inner ? inner : declared;
        if (element.Parent is not ITupleOperation tuple) return null;
        int index = tuple.Elements.IndexOf(element);
        IOperation target = tuple.Parent is IDeclarationExpressionOperation outer ? outer : tuple;
        if (index < 0 || target.Parent is not IDeconstructionAssignmentOperation assignment || !ReferenceEquals(assignment.Target, target)) return null;
        var value = assignment.Value;
        while (value is IConversionOperation conversion) value = conversion.Operand;
        return value is ITupleOperation values && values.Elements.Length == tuple.Elements.Length ? values.Elements[index] : null;
    }

    /// <summary>True for a readonly field of type <c>Entity&lt;T&gt;</c> or <c>WeakEntity&lt;T&gt;</c> in T itself that every
    /// constructor and initializer sets only from its own context (<c>cx.Entity</c>, <c>cx.WeakEntity</c>), so it holds this view's
    /// own handle. The field and all of T's constructors must be declared in <paramref name="model"/>'s tree; otherwise false.</summary>
    public static bool IsOwnHandle(IFieldSymbol field, SemanticModel? model, GpxSymbols gpx, CancellationToken cancellation)
    {
        var type = field.ContainingType;
        if (model is null || !field.IsReadOnly || field.IsStatic || field.Type is not INamedTypeSymbol { TypeArguments.Length: 1 } handle ||
            !(GpxSymbols.Is(handle, gpx.Entity) || GpxSymbols.Is(handle, gpx.WeakEntity)) || !SymbolEqualityComparer.Default.Equals(handle.TypeArguments[0], type))
            return false;
        var tree = model.SyntaxTree;
        if (field.DeclaringSyntaxReferences.Any(r => r.SyntaxTree != tree) ||
            type.InstanceConstructors.Any(c => c.DeclaringSyntaxReferences.Any(r => r.SyntaxTree != tree)))
            return false;
        int sets = 0;
        foreach (var reference in field.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(cancellation) is Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax { Initializer: { } initializer })
            {
                if (model.GetOperation(initializer, cancellation) is not IFieldInitializerOperation value || !FromOwnContext(value.Value, type, gpx)) return false;
                sets++;
            }
        }
        foreach (var constructor in type.InstanceConstructors)
            foreach (var reference in constructor.DeclaringSyntaxReferences)
            {
                // A primary constructor's syntax is the type declaration; its uses are the initializers checked above.
                if (reference.GetSyntax(cancellation) is not Microsoft.CodeAnalysis.CSharp.Syntax.ConstructorDeclarationSyntax syntax) continue;
                if (model.GetOperation(syntax, cancellation) is not { } body) return false;
                foreach (var operation in body.Descendants())
                {
                    if (operation is not IFieldReferenceOperation use || !SymbolEqualityComparer.Default.Equals(use.Field, field) || !IsWrite(use)) continue;
                    if (use.Parent is not ISimpleAssignmentOperation assignment || !ReferenceEquals(assignment.Target, use) ||
                        use.Instance is not IInstanceReferenceOperation || !FromOwnContext(assignment.Value, type, gpx))
                        return false;
                    sets++;
                }
            }
        return sets > 0;
    }

    /// <summary>True when <paramref name="value"/> is the handle of the <c>Context&lt;T&gt;</c> parameter of a constructor of
    /// <paramref name="type"/> (T = <paramref name="type"/>).</summary>
    static bool FromOwnContext(IOperation value, INamedTypeSymbol type, GpxSymbols gpx) =>
        EntitySymbol(value, gpx) is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } constructor } parameter &&
        SymbolEqualityComparer.Default.Equals(constructor.ContainingType, type) &&
        SymbolEqualityComparer.Default.Equals(gpx.ContextEntityType(parameter.Type), type);

    /// <summary>True when <paramref name="symbol"/> is assigned, incremented or passed by ref or out anywhere inside
    /// <paramref name="region"/>.</summary>
    public static bool IsWrittenIn(ISymbol symbol, IOperation region)
    {
        foreach (var operation in region.DescendantsAndSelf())
        {
            var referenced = ReferencedSymbol(operation);
            if (referenced is not null && SymbolEqualityComparer.Default.Equals(referenced, symbol) && IsWrite(operation)) return true;
        }
        return false;
    }

    static bool IsWrite(IOperation reference)
    {
        if (reference is ILocalReferenceOperation { IsDeclaration: true }) return true;
        IOperation current = reference;
        while (current.Parent is ITupleOperation or IConversionOperation) current = current.Parent;
        return current.Parent switch
        {
            IAssignmentOperation assignment => ReferenceEquals(assignment.Target, current),
            IArgumentOperation argument => argument.Parameter?.RefKind is RefKind.Ref or RefKind.Out,
            IIncrementOrDecrementOperation => true,
            _ => false,
        };
    }

    /// <summary>For a Context parameter of a lambda passed as an InlineLeased callback of a call on an entity, that entity.</summary>
    static ISymbol? LeasedEntityOf(IParameterSymbol parameter, IOperation reference, GpxSymbols gpx, CallbackTimingTable table, int depth)
    {
        if (!gpx.IsContext(parameter.Type) || parameter.ContainingSymbol is not IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } lambda) return null;
        for (var current = reference.Parent; current is not null; current = current.Parent)
        {
            if (current is not IAnonymousFunctionOperation function || !SymbolEqualityComparer.Default.Equals(function.Symbol, lambda)) continue;
            var context = ExecutionContexts.OfFunction(function, table);
            if (context.Timing != CallbackTiming.InlineLeased) return null;
            var argument = function.Parent;
            while (argument is not null and not IArgumentOperation) argument = argument.Parent;
            return argument?.Parent is IInvocationOperation { Instance: { } receiver } ? Resolve(receiver, gpx, table, depth + 1) : null;
        }
        return null;
    }
}
