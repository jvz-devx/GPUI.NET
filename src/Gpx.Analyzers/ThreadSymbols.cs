using static Gpx.Analyzers.GpxSymbols;

namespace Gpx.Analyzers;

/// <summary>The symbols the thread-affinity (GPX3xxx) and async-lifetime (GPX4xxx) rules key on, resolved once per compilation on top
/// of <see cref="GpxSymbols"/>: the Gpx types whose members run on the main thread only, the members of those types that are safe
/// anywhere, <c>Spawn</c> and <c>BackgroundExecutor</c>, and the BCL APIs that start work off the main thread or block on a task.
/// </summary>
internal sealed class ThreadSymbols
{
    public GpxSymbols Gpx { get; }
    readonly INamedTypeSymbol? _configureAwaitOptions;

    /// <summary>Main-thread types: every member not in <see cref="_safe"/> runs the thread check (AppCore.CheckThread) or reads state
    /// the main thread writes without a lock.</summary>
    readonly ImmutableArray<INamedTypeSymbol> _mainThreadTypes;
    /// <summary>Members of main-thread types that are safe on any thread (docs/ANALYZERS.md#gpx3001 lists why).</summary>
    readonly ImmutableHashSet<ISymbol> _safe;
    /// <summary>Members of main-thread types with no thread check: off the main thread they return, racing with the main thread's
    /// writes, instead of throwing (pinned by the GPX3001 runtime test "unguarded getters are reported as races").</summary>
    readonly ImmutableHashSet<ISymbol> _unguarded;
    readonly ImmutableHashSet<ISymbol> _spawn, _timer;
    /// <summary>TaskContinuationOptions.ExecuteSynchronously.</summary>
    const int ExecuteSynchronously = 0x80000;
    readonly INamedTypeSymbol? _taskFactory, _taskFactoryOfT, _threadPool, _thread, _parallel, _timerType, _timersTimer, _taskScheduler;

    /// <summary>How the rules name a member in messages: <c>Entity&lt;T&gt;.Update</c>, <c>App.Spawn</c>.</summary>
    public static readonly SymbolDisplayFormat MemberFormat = new(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameOnly,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters, memberOptions: SymbolDisplayMemberOptions.IncludeContainingType);

    static readonly CompilationCache<ThreadSymbols> s_cache = new(c =>
        GpxSymbols.TryCreate(c) is { } gpx ? new ThreadSymbols(gpx) : null);

    public static ThreadSymbols? TryCreate(Compilation compilation) => s_cache.Get(compilation);

    ThreadSymbols(GpxSymbols gpx)
    {
        Gpx = gpx;
        INamedTypeSymbol? Type(string name) => gpx.Compilation.GetTypeByMetadataName(name);
        _configureAwaitOptions = Type("System.Threading.Tasks.ConfigureAwaitOptions");
        _taskFactory = Type("System.Threading.Tasks.TaskFactory");
        _taskFactoryOfT = Type("System.Threading.Tasks.TaskFactory`1");
        _threadPool = Type("System.Threading.ThreadPool");
        _thread = Type("System.Threading.Thread");
        _parallel = Type("System.Threading.Tasks.Parallel");
        _timerType = Type("System.Threading.Timer");
        _timersTimer = Type("System.Timers.Timer");
        _taskScheduler = Type("System.Threading.Tasks.TaskScheduler");
        _mainThreadTypes = new[] { gpx.App, gpx.Window, gpx.AnyEntity, gpx.WeakEntity, gpx.AnyWindowHandle, gpx.ListState,
            gpx.ScrollHandle, gpx.UniformListScrollHandle, Type("Gpx.TextSystem") }.OfType<INamedTypeSymbol>().ToImmutableArray();

        var safe = ImmutableHashSet.CreateBuilder<ISymbol>(SymbolEqualityComparer.Default);
        void Safe(INamedTypeSymbol? type, params string[] names)
        {
            if (type is null) return;
            foreach (string name in names) foreach (var member in type.GetMembers(name)) safe.Add(member);
        }
        // Thread-safe by construction: immutable after creation, a lock, or a plain read of a flag set once.
        Safe(gpx.App, "IsMainThread", "Now", "BackgroundExecutor");
        Safe(gpx.Context, "EntityId", "Entity", "WeakEntity");
        Safe(gpx.AnyEntity, "Id", "IsReleased", "EntityType");
        Safe(gpx.Entity, "EntityType", "Downgrade");
        // Upgrade reads a WeakReference and the released flag. Every use of the handle it returns takes an App and is reported.
        Safe(gpx.WeakEntity, "Id", "Upgrade");
        Safe(gpx.AnyWindowHandle, "Id", "IsOpen", "Window");
        Safe(gpx.Window, "Id", "IsClosed");
        _safe = safe.ToImmutable();
        var unguarded = ImmutableHashSet.CreateBuilder<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var (type, name) in new[] { (gpx.App, "ActiveWindow"), (gpx.Window, "Bounds") })
            if (type is not null) foreach (var member in type.GetMembers(name)) unguarded.Add(member);
        _unguarded = unguarded.ToImmutable();

        var spawn = ImmutableHashSet.CreateBuilder<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var type in new[] { gpx.App, gpx.Context })
            if (type is not null)
                foreach (var member in type.GetMembers("Spawn"))
                    if (!gpx.IsObsoleteError(member)) spawn.Add(member);
        _spawn = spawn.ToImmutable();
        _timer = gpx.BackgroundExecutor is { } executor
            ? executor.GetMembers("Timer").ToImmutableHashSet<ISymbol>(SymbolEqualityComparer.Default) : ImmutableHashSet<ISymbol>.Empty;
    }

    /// <summary>What a main-thread member does off the main thread, for the GPX3001 message.</summary>
    public string OffThreadOutcome(ISymbol member) => _unguarded.Contains(member.OriginalDefinition)
        ? "it races with the main thread: the read has no lock and no thread check, so it can see a half-written value"
        : "it throws InvalidOperationException or races with the main thread";

    /// <summary>True for <paramref name="type"/> or one of its base types being <paramref name="target"/>.</summary>
    static bool DerivesFrom(ITypeSymbol? type, INamedTypeSymbol target)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (SymbolEqualityComparer.Default.Equals(t.OriginalDefinition, target)) return true;
        return false;
    }

    public bool IsEntity(ITypeSymbol? type) => Is(type, Gpx.Entity);
    public bool IsWeakEntity(ITypeSymbol? type) => Is(type, Gpx.WeakEntity);
    public bool IsWindowHandle(ITypeSymbol? type) => Gpx.AnyWindowHandle is { } handle && DerivesFrom(type, handle);

    /// <summary>True for a non-guard <c>App.Spawn</c> or <c>Context&lt;T&gt;.Spawn</c>.</summary>
    public bool IsSpawn(IMethodSymbol method) => _spawn.Contains(method.OriginalDefinition);

    /// <summary>True for <c>BackgroundExecutor.Timer</c>.</summary>
    public bool IsTimer(IMethodSymbol method) => _timer.Contains(method.OriginalDefinition);

    /// <summary>True when <paramref name="type"/> is a main-thread Gpx type or derives from one (Context&lt;T&gt; from App, Entity&lt;T&gt; from
    /// AnyEntity, WindowHandle&lt;V&gt; from AnyWindowHandle).</summary>
    public bool IsMainThreadType(ITypeSymbol? type)
    {
        foreach (var target in _mainThreadTypes)
            if (DerivesFrom(type, target)) return true;
        return false;
    }

    /// <summary>The Gpx member <paramref name="operation"/> uses when that member may only run on the main thread, else null:
    /// <list type="bullet">
    /// <item>a method, property, field or event of a main-thread type (App, Context&lt;T&gt;, Window, entities, window handles, list and
    /// scroll handles, TextSystem) that is not on the thread-safe list;</item>
    /// <item>any other Gpx method or constructor called with an App, Context&lt;T&gt; or Window argument (extension methods, Kit helpers,
    /// <c>FocusHandle.Focus(window)</c>);</item>
    /// <item><c>Subscription.Dispose</c>/<c>Detach</c>/<c>IsActive</c>, unless the subscription is a local declared inside
    /// <paramref name="ownedBody"/> (a standalone <c>new Subscription(...)</c> is disposed on its creating thread).</item>
    /// </list>
    /// <c>Equals</c>, <c>GetHashCode</c> and <c>ToString</c> overrides are always safe.</summary>
    public ISymbol? MainThreadMember(IOperation operation, IOperation? ownedBody)
    {
        ISymbol? member;
        IOperation? instance;
        ImmutableArray<IArgumentOperation> arguments = default;
        switch (operation)
        {
            case IInvocationOperation invocation: member = invocation.TargetMethod; instance = invocation.Instance; arguments = invocation.Arguments; break;
            case IObjectCreationOperation creation: member = creation.Constructor; instance = null; arguments = creation.Arguments; break;
            case IPropertyReferenceOperation property: member = property.Property; instance = property.Instance; arguments = property.Arguments; break;
            case IFieldReferenceOperation field: member = field.Field; instance = field.Instance; break;
            case IEventReferenceOperation @event: member = @event.Event; instance = @event.Instance; break;
            default: return null;
        }
        if (member is null || !Gpx.IsGpx(member) || IsObjectOverride(member)) return null;
        if (IsMainThreadType(member.ContainingType) || IsMainThreadType(instance?.Type))
            return _safe.Contains(member.OriginalDefinition) || IsSafeOverride(member) ? null : member;
        if (Is(member.ContainingType, Gpx.Subscription))
            return member is IMethodSymbol { MethodKind: MethodKind.Constructor } || IsOwnedLocal(instance, ownedBody) ? null : member;
        if (!arguments.IsDefault)
            foreach (var argument in arguments)
                if (argument.Value is { } value && Statements.Unwrap(value).Type is { } type && (Gpx.IsApp(type) || Gpx.IsWindow(type)))
                    return member;
        return null;
    }

    /// <summary>True when the receiver of <paramref name="operation"/> is itself a main-thread member access, so a chain such as
    /// <c>app.ActiveWindow.Focus(h)</c> is reported once, at its first main-thread member.</summary>
    public bool ReceiverReported(IOperation operation, IOperation? ownedBody)
    {
        var instance = operation switch
        {
            IInvocationOperation invocation => invocation.Instance,
            IPropertyReferenceOperation property => property.Instance,
            IFieldReferenceOperation field => field.Instance,
            IEventReferenceOperation @event => @event.Instance,
            _ => null,
        };
        if (instance is not null && Statements.Unwrap(instance) is IConditionalAccessInstanceOperation)
            // a?.B(): the receiver is the conditional access's operand.
            for (var current = operation.Parent; current is not null; current = current.Parent)
                if (current is IConditionalAccessOperation access) { instance = access.Operation; break; }
        return instance is not null && MainThreadMember(Statements.Unwrap(instance), ownedBody) is not null;
    }

    bool IsSafeOverride(ISymbol member)
    {
        // Entity<T>.EntityType overrides AnyEntity.EntityType; the safe list holds the declarations, so walk the overridden chain.
        for (var overridden = Overridden(member); overridden is not null; overridden = Overridden(overridden))
            if (_safe.Contains(overridden.OriginalDefinition)) return true;
        return false;
    }

    static ISymbol? Overridden(ISymbol member) => member switch
    {
        IMethodSymbol m => m.OverriddenMethod,
        IPropertySymbol p => p.OverriddenProperty,
        _ => null,
    };

    static bool IsObjectOverride(ISymbol member)
    {
        var root = member;
        while (Overridden(root) is { } next) root = next;
        return !ReferenceEquals(root, member) && root.ContainingType?.SpecialType == SpecialType.System_Object;
    }

    static bool IsOwnedLocal(IOperation? instance, IOperation? body) =>
        body is not null && instance is not null && Statements.Unwrap(instance) is ILocalReferenceOperation local &&
        local.Local.DeclaringSyntaxReferences.Any(r => body.Syntax.Span.Contains(r.Span));

    /// <summary>When <paramref name="creation"/> passes a lambda, anonymous method or method group to an API that runs it off the main
    /// thread, the name of that API (for messages: "Task.Run"); else null. Recognised: <c>BackgroundExecutor.Run</c>, <c>Task.Run</c>,
    /// <c>TaskFactory.StartNew</c> (unless given a TaskScheduler other than <c>TaskScheduler.Default</c>), <c>Task.ContinueWith</c>
    /// given <c>TaskScheduler.Default</c> without <c>ExecuteSynchronously</c>,
    /// <c>ThreadPool.QueueUserWorkItem</c>/<c>UnsafeQueueUserWorkItem</c>, <c>new Thread(...)</c>, every <c>Parallel</c> method
    /// (including <c>Parallel.Invoke</c>'s params array) and <c>new System.Threading.Timer(...)</c>. The delegate may also be kept
    /// first in a local that is never written again and then passed (<c>Action work = ...; Task.Run(work);</c>), or added to the
    /// <c>Elapsed</c> event of a <c>System.Timers.Timer</c> that nothing in sight gives a <c>SynchronizingObject</c>.</summary>
    public string? OffThreadStarter(IDelegateCreationOperation creation)
    {
        IOperation current = creation;
        while (current.Parent is IConversionOperation or IParenthesizedOperation or IArrayInitializerOperation or IArrayCreationOperation)
            current = current.Parent;
        return current.Parent switch
        {
            IArgumentOperation argument => Starter(argument),
            IEventAssignmentOperation { Adds: true } assignment when ReferenceEquals(assignment.HandlerValue, current) => ElapsedStarter(assignment),
            IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol: { } local } } => StarterThroughLocal(local, creation),
            _ => null,
        };
    }

    /// <summary>The starter that receives <paramref name="local"/> as an argument, when the local holds <paramref name="creation"/>
    /// and is never written again; else null.</summary>
    string? StarterThroughLocal(ILocalSymbol local, IDelegateCreationOperation creation)
    {
        var root = Statements.Root(creation);
        foreach (var reference in root.Descendants().OfType<ILocalReferenceOperation>())
        {
            if (!SymbolEqualityComparer.Default.Equals(reference.Local, local)) continue;
            IOperation at = reference;
            while (at.Parent is IConversionOperation or IParenthesizedOperation) at = at.Parent;
            if (at.Parent is IArgumentOperation argument && Starter(argument) is { } starter &&
                Statements.AliasOf(reference) is { } source && ReferenceEquals(Statements.Unwrap(source), creation))
                return starter;
        }
        return null;
    }

    /// <summary>For <c>timer.Elapsed += handler</c> on a <c>System.Timers.Timer</c>, which raises Elapsed on the thread pool unless
    /// it has a <c>SynchronizingObject</c>: the starter name, when the timer is a local, a new timer, or a field or property of this
    /// type, and no <c>SynchronizingObject</c> is set in the method (for a local or new timer) or mentioned in the type (for a field
    /// or property). Else null.</summary>
    string? ElapsedStarter(IEventAssignmentOperation assignment)
    {
        if (assignment.EventReference is not IEventReferenceOperation { Event: { Name: "Elapsed" } elapsed, Instance: { } instance } ||
            !Is(elapsed.ContainingType, _timersTimer))
            return null;
        const string name = "a System.Timers.Timer Elapsed handler";
        switch (Statements.Unwrap(instance))
        {
            case ILocalReferenceOperation or IObjectCreationOperation:
                var root = Statements.Root(assignment);
                return root.Descendants().Any(o => o is IPropertyReferenceOperation { Property.Name: "SynchronizingObject" } property &&
                    Is(property.Property.ContainingType, _timersTimer)) ? null : name;
            case IMemberReferenceOperation { Instance: null or IInstanceReferenceOperation, Member.ContainingType: { } type }:
                return type.DeclaringSyntaxReferences.Any(r => r.GetSyntax().DescendantTokens().Any(t => t.ValueText == "SynchronizingObject")) ? null : name;
            default:
                return null;
        }
    }

    string? Starter(IArgumentOperation argument)
    {
        var (method, all) = argument.Parent switch
        {
            IInvocationOperation invocation => (invocation.TargetMethod, invocation.Arguments),
            IObjectCreationOperation construction when construction.Constructor is not null => (construction.Constructor, construction.Arguments),
            _ => (null, default),
        };
        if (method is null) return null;
        var type = method.ContainingType?.OriginalDefinition;
        if (Is(type, Gpx.BackgroundExecutor) && method.Name == "Run") return "BackgroundExecutor.Run";
        if (Is(type, Gpx.Task) && method.Name == "Run") return "Task.Run";
        if ((Is(type, _taskFactory) || Is(type, _taskFactoryOfT)) && method.Name == "StartNew")
            return all.Any(a => a.Parameter is { } p && Is(p.Type, _taskScheduler) && !IsDefaultScheduler(a.Value)) ? null : "TaskFactory.StartNew";
        // A continuation runs on the scheduler it is given, else on TaskScheduler.Current: off the main thread for certain only when
        // that is TaskScheduler.Default. ExecuteSynchronously (or options not known) may run it inline on the thread that calls
        // ContinueWith or completes the task, which can be the main thread.
        if ((Is(type, Gpx.Task) || Is(type, Gpx.TaskOfT)) && method.Name == "ContinueWith")
            return all.Any(a => a.Parameter is { } p && Is(p.Type, _taskScheduler) && IsDefaultScheduler(a.Value)) &&
                all.All(a => a.Parameter?.Type.Name != "TaskContinuationOptions" ||
                    a.Value.ConstantValue is { HasValue: true, Value: int options } && (options & ExecuteSynchronously) == 0)
                ? "Task.ContinueWith" : null;
        if (Is(type, _threadPool) && method.Name is "QueueUserWorkItem" or "UnsafeQueueUserWorkItem") return "ThreadPool." + method.Name;
        if (Is(type, _thread) && method.MethodKind == MethodKind.Constructor) return "new Thread";
        if (Is(type, _parallel)) return "Parallel." + method.Name;
        if (Is(type, _timerType) && method.MethodKind == MethodKind.Constructor) return "a System.Threading.Timer callback";
        return null;
    }

    bool IsDefaultScheduler(IOperation value) =>
        Statements.Unwrap(value) is IPropertyReferenceOperation { Property.Name: "Default" } property && Is(property.Property.ContainingType, _taskScheduler);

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

    /// <summary>The lambda passed as the body of a non-guard <c>App.Spawn</c> or <c>Context&lt;T&gt;.Spawn</c> call, else null.</summary>
    public IAnonymousFunctionOperation? SpawnBody(IInvocationOperation invocation) =>
        IsSpawn(invocation.TargetMethod) && invocation.Arguments.Length == 1 && Statements.Unwrap(invocation.Arguments[0].Value) is IDelegateCreationOperation
        { Target: IAnonymousFunctionOperation body } ? body : null;

    /// <summary>True when <paramref name="function"/> (a lambda, anonymous method or method group target) runs off the main thread
    /// because it is passed directly to one of the <see cref="OffThreadStarter"/> APIs.</summary>
    public bool IsOffThreadFunction(IAnonymousFunctionOperation function)
    {
        IOperation current = function;
        while (current.Parent is IConversionOperation or IParenthesizedOperation) current = current.Parent;
        return current.Parent is IDelegateCreationOperation creation && OffThreadStarter(creation) is not null;
    }

    /// <summary>True when code in <paramref name="function"/> is known to start on the main thread: a lambda passed directly to a Gpx
    /// callback parameter (listeners, observers, Update, Spawn, Render helpers), except <c>BackgroundExecutor</c> methods.</summary>
    public bool IsMainThreadCallback(IAnonymousFunctionOperation function)
    {
        IOperation current = function;
        while (current.Parent is IDelegateCreationOperation or IConversionOperation or IParenthesizedOperation or IConditionalOperation)
            current = current.Parent;
        if (current.Parent is not IArgumentOperation { Parameter.ContainingSymbol: IMethodSymbol method }) return false;
        return Gpx.IsGpx(method) && !Is(method.ContainingType, Gpx.BackgroundExecutor);
    }

    /// <summary>True for a method that Gpx calls on the main thread: one that implements or overrides a member of <c>IRender&lt;T&gt;</c>,
    /// <c>IRenderOnce</c> or <c>Element&lt;TLayout, TPrepaint&gt;</c> (Render, RequestLayout, Prepaint, Paint).</summary>
    public bool IsMainThreadMethod(IMethodSymbol method)
    {
        for (var overridden = method.OverriddenMethod; overridden is not null; overridden = overridden.OverriddenMethod)
            if (Is(overridden.ContainingType, Gpx.Element)) return true;
        if (method.ContainingType is not { } type) return false;
        foreach (var @interface in type.AllInterfaces)
        {
            if (!Is(@interface, Gpx.IRender) && !Is(@interface, Gpx.IRenderOnce)) continue;
            foreach (var member in @interface.GetMembers())
                if (SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(member), method)) return true;
        }
        return false;
    }

    /// <summary>The innermost lambda, anonymous method, local function or method body around <paramref name="operation"/>.</summary>
    public static IOperation? EnclosingFunction(IOperation operation)
    {
        for (var current = operation.Parent; current is not null; current = current.Parent)
            if (current is IAnonymousFunctionOperation or ILocalFunctionOperation or IMethodBodyOperation) return current;
        return null;
    }

    /// <summary>The value <paramref name="local"/> is declared with in <paramref name="function"/> and its declarator, when the local is
    /// never assigned again there.</summary>
    public static (IOperation Initializer, IOperation Declarator)? SingleInitializer(IOperation function, ILocalSymbol local)
    {
        IOperation? initializer = null, declared = null;
        foreach (var operation in Direct(function))
            switch (operation)
            {
                case IVariableDeclaratorOperation declarator when SymbolEqualityComparer.Default.Equals(declarator.Symbol, local):
                    initializer = declarator.Initializer?.Value ?? (declarator.Parent as IVariableDeclarationOperation)?.Initializer?.Value;
                    declared = declarator;
                    break;
                case IAssignmentOperation { Target: ILocalReferenceOperation target } when SymbolEqualityComparer.Default.Equals(target.Local, local):
                case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out, Value: ILocalReferenceOperation passed } when SymbolEqualityComparer.Default.Equals(passed.Local, local):
                    return null;
            }
        return initializer is null || declared is null ? null : (Statements.Unwrap(initializer), declared);
    }

    /// <summary>The <c>ConfigureAwait(false)</c> call <paramref name="await"/> awaits (also <c>ConfigureAwait(options)</c> with a constant
    /// <see cref="System.Threading.Tasks.ConfigureAwaitOptions"/> that lacks ContinueOnCapturedContext), else null. A local awaited
    /// once and declared with that call (<c>var t = x.ConfigureAwait(false); await t;</c>) counts too.</summary>
    public IInvocationOperation? ConfigureAwaitFalse(IAwaitOperation await)
    {
        var awaited = Statements.Unwrap(await.Operation);
        if (awaited is ILocalReferenceOperation { Local: var local } && EnclosingFunction(await) is { } function &&
            Direct(function).Count(o => o is ILocalReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Local, local)) == 1 &&
            SingleInitializer(function, local) is var (initializer, _))
            awaited = initializer;
        if (awaited is not IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Arguments.Length: 1 } call ||
            !Gpx.IsTask(call.TargetMethod.ContainingType))
            return null;
        var value = call.Arguments[0].Value;
        if (value.ConstantValue is not { HasValue: true, Value: { } constant }) return null;
        if (constant is bool continueOnContext) return continueOnContext ? null : call;
        // ConfigureAwaitOptions.ContinueOnCapturedContext = 1.
        return Is(Statements.Unwrap(value).Type ?? value.Type, _configureAwaitOptions) && constant is int options && (options & 1) == 0 ? call : null;
    }

    /// <summary>The <c>ConfigureAwait(false)</c> call that an <c>await foreach</c> loop iterates
    /// (<c>await foreach (var x in items.ConfigureAwait(false))</c>, also after <c>WithCancellation</c>), else null: every
    /// MoveNextAsync of the loop then resumes off the main thread.</summary>
    public static IInvocationOperation? ConfigureAwaitFalse(IForEachLoopOperation loop)
    {
        if (!loop.IsAsynchronous || Statements.Unwrap(loop.Collection) is not IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Arguments.Length: > 0 } call)
            return null;
        var type = call.TargetMethod.ContainingType;
        if (type is not { Name: "TaskAsyncEnumerableExtensions" or "ConfiguredCancelableAsyncEnumerable", ContainingNamespace: var ns } ||
            ns.ToDisplayString() is not ("System.Threading.Tasks" or "System.Runtime.CompilerServices"))
            return null;
        var value = call.Arguments[call.Arguments.Length - 1].Value;
        return value.ConstantValue is { HasValue: true, Value: false } ? call : null;
    }
}
