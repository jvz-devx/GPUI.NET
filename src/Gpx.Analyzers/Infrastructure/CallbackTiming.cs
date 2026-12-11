using System.Collections.Immutable;
using System.IO;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers;

/// <summary>When the framework runs a callback, or a method body it calls (CallbackTiming.txt, RULE-CATALOG "CallbackTiming table").</summary>
internal enum CallbackTiming
{
    /// <summary>Not classified, or it can run in several contexts. Rules stay silent here.</summary>
    Unknown,
    /// <summary>Runs synchronously inside the caller, while the entity of the call (the receiver, or the entity being built) is leased.
    /// <c>Entity&lt;T&gt;.Update</c>, <c>WindowHandle&lt;V&gt;.Update</c>, <c>App.New</c>.</summary>
    InlineLeased,
    /// <summary>Runs synchronously inside the caller, with no entity lease. <c>AnyWindowHandle.Update</c>, <c>App.UpdateGlobal</c>,
    /// <c>Entity&lt;T&gt;.Read</c>, <c>Window.WithElementState</c>.</summary>
    InlineUnleased,
    /// <summary>Runs during the layout work of a frame: <c>IRender&lt;T&gt;.Render</c>, <c>IRenderOnce.Render</c>, <c>Element.RequestLayout</c>,
    /// measure callbacks. Usually the Layout phase, but a subtree built in Prepaint (a ContainerQuery child, a list row, a cached view that
    /// re-renders) does this work during Prepaint.</summary>
    FrameLayout,
    /// <summary>An element builder that builds part of the frame in Layout or in Prepaint, depending on the element: the <c>ContainerQuery</c>,
    /// <c>List</c> and <c>UniformList</c> builders. ContainerQuery and List build in their own Prepaint; UniformList measures a row during
    /// layout and renders its rows in Prepaint. Rules treat it as the frame's layout work that may also be prepaint.</summary>
    FrameLayoutOrPrepaint,
    /// <summary>Runs during prepaint: the first <c>Ui.Canvas</c> callback, <c>Element.Prepaint</c>.</summary>
    FramePrepaint,
    /// <summary>Runs during paint: the second <c>Ui.Canvas</c> callback, <c>Element.Paint</c>.</summary>
    FramePaint,
    /// <summary>Runs later on the main thread, outside any frame and any lease: element listeners, observers, subscriptions,
    /// <c>Defer</c>, Kit and Components change callbacks.</summary>
    Deferred,
    /// <summary>Like <see cref="Deferred"/>, but the framework first leases the entity of the receiving <c>Context&lt;T&gt;</c>:
    /// <c>Context&lt;T&gt;.Listener</c>, <c>Observe</c>, <c>Subscribe</c>, <c>DeferIn</c>, <c>OnNextFrame</c>, <c>App.ObserveNew</c>.</summary>
    DeferredLeased,
    /// <summary>The body of <c>App.Spawn</c> or <c>Context&lt;T&gt;.Spawn</c>: starts on a later dispatcher turn on the main thread, never
    /// inside the caller's lease, and resumes on the main thread after each await.</summary>
    SpawnBody,
    /// <summary>Runs on a thread-pool or dedicated thread: <c>BackgroundExecutor.Run</c>, <c>Task.Run</c>, <c>ThreadPool</c>,
    /// <c>new Thread</c>, <c>Parallel</c>, timer callbacks.</summary>
    OffThread,
}

/// <summary>The callback-timing table: an entry per callback parameter (or overridable method body) of Gpx, Gpx.Components, Gpx.Kit,
/// Gpx.Platform.Headless, Gpx.Testing and the BCL threading APIs, read from the embedded CallbackTiming.txt.
/// <para>Each line is <c>type | member | parameter | timing</c>. The type is a metadata name (<c>Gpx.Entity`1</c>; nested types with
/// <c>+</c>; members of C# 14 extension blocks under their static class). The member is a method name, <c>.ctor</c>, or a property or
/// event name (its setter or adder parameter); <c>*</c> matches any member. The parameter is a name, <c>*</c> for any delegate
/// parameter, or <c>&lt;body&gt;</c> for the body of a method that overrides or implements the member. An exact member and parameter
/// wins over <c>*</c>. Every public delegate parameter of the Gpx assemblies must match a line, <c>Unknown</c> included; the
/// coverage test in Gpx.Analyzers.Tests fails otherwise.</para></summary>
internal sealed class CallbackTimingTable
{
    public const string Body = "<body>";

    readonly Dictionary<(string Type, string Member, string Parameter), CallbackTiming> _entries;

    CallbackTimingTable(Dictionary<(string, string, string), CallbackTiming> entries) => _entries = entries;

    static readonly Lazy<CallbackTimingTable> s_default = new(() =>
    {
        using var stream = typeof(CallbackTimingTable).Assembly.GetManifestResourceStream("Gpx.Analyzers.CallbackTiming.txt")
            ?? throw new InvalidOperationException("CallbackTiming.txt is not embedded in Gpx.Analyzers");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    });

    /// <summary>The table embedded in this assembly.</summary>
    public static CallbackTimingTable Default => s_default.Value;

    /// <summary>Every entry, for tests.</summary>
    public IEnumerable<(string Type, string Member, string Parameter, CallbackTiming Timing)> Entries =>
        _entries.Select(e => (e.Key.Type, e.Key.Member, e.Key.Parameter, e.Value));

    /// <summary>Parses table text. Throws on a malformed or duplicate line, naming it.</summary>
    public static CallbackTimingTable Parse(string text)
    {
        var entries = new Dictionary<(string, string, string), CallbackTiming>();
        int number = 0;
        foreach (string raw in text.Split('\n'))
        {
            number++;
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split('|').Select(p => p.Trim()).ToArray();
            if (parts.Length != 4 || parts.Take(3).Any(p => p.Length == 0) || !Enum.TryParse(parts[3], out CallbackTiming timing))
                throw new FormatException($"CallbackTiming.txt line {number}: expected 'type | member | parameter | timing', got '{line}'");
            var key = (parts[0], parts[1], parts[2]);
            if (entries.ContainsKey(key)) throw new FormatException($"CallbackTiming.txt line {number}: duplicate entry '{line}'");
            entries[key] = timing;
        }
        return new CallbackTimingTable(entries);
    }

    /// <summary>The timing of a callback passed for <paramref name="parameter"/>, or null when no line matches.</summary>
    public CallbackTiming? ForParameter(IParameterSymbol parameter)
    {
        if (parameter.ContainingSymbol is not IMethodSymbol method) return null;
        method = method.ReducedFrom ?? method;
        string member = MemberName(method);
        string name = method.MethodKind is MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove ? "value" : parameter.Name;
        string type = TypeKey(method.ContainingType);
        return Described(method.ContainingType, type) ? Find(type, member, name) : null;
    }

    /// <summary>The timing of <paramref name="method"/>'s body when it overrides or implements a member listed with
    /// <c>&lt;body&gt;</c> (Render, Element.Paint, ...), else null.</summary>
    public CallbackTiming? ForBody(IMethodSymbol method)
    {
        foreach (var target in OverriddenOrImplemented(method))
        {
            string type = TypeKey(target.ContainingType);
            if (Described(target.ContainingType, type) && _entries.TryGetValue((type, target.Name, Body), out var timing)) return timing;
        }
        return null;
    }

    static readonly HashSet<string> s_gpxAssemblies = new(StringComparer.Ordinal) { "Gpx", "Gpx.Components", "Gpx.Kit", "Gpx.Platform.Headless", "Gpx.Testing" };

    /// <summary>True when <paramref name="type"/> comes from an assembly the table describes: a Gpx assembly for a <c>Gpx.</c> name, the
    /// framework for a <c>System.</c> name. A user type that only shares a table name (its own <c>Gpx.App</c>) never matches.</summary>
    static bool Described(INamedTypeSymbol type, string key)
    {
        string? assembly = type.ContainingAssembly?.Name;
        if (assembly is null) return false;
        if (key.StartsWith("Gpx.", StringComparison.Ordinal)) return s_gpxAssemblies.Contains(assembly);
        if (key.StartsWith("System.", StringComparison.Ordinal))
            return assembly is "System" or "mscorlib" or "netstandard" || assembly.StartsWith("System.", StringComparison.Ordinal);
        return false;
    }

    CallbackTiming? Find(string type, string member, string parameter) =>
        _entries.TryGetValue((type, member, parameter), out var t) ? t
        : _entries.TryGetValue((type, member, "*"), out t) ? t
        : _entries.TryGetValue((type, "*", parameter), out t) ? t
        : _entries.TryGetValue((type, "*", "*"), out t) ? t
        : null;

    static IEnumerable<IMethodSymbol> OverriddenOrImplemented(IMethodSymbol method)
    {
        for (var m = method.OverriddenMethod; m is not null; m = m.OverriddenMethod) yield return m.OriginalDefinition;
        foreach (var m in method.ExplicitInterfaceImplementations) yield return m.OriginalDefinition;
        var type = method.ContainingType;
        if (type is null) yield break;
        foreach (var iface in type.AllInterfaces)
            foreach (var member in iface.GetMembers(method.Name).OfType<IMethodSymbol>())
                if (SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(member), method))
                    yield return member.OriginalDefinition;
    }

    /// <summary>The table's member name for a method: the property or event name for an accessor, <c>.ctor</c> for a constructor.</summary>
    public static string MemberName(IMethodSymbol method) => method.MethodKind switch
    {
        MethodKind.PropertySet or MethodKind.PropertyGet or MethodKind.EventAdd or MethodKind.EventRemove => method.AssociatedSymbol?.Name ?? method.Name,
        MethodKind.Constructor => ".ctor",
        _ => method.OriginalDefinition.Name,
    };

    /// <summary>The table's type name: namespace plus metadata name, nested types joined by '+'. A C# 14 extension block (a nested
    /// type whose name is not an identifier) maps to its enclosing static class.</summary>
    public static string TypeKey(INamedTypeSymbol type)
    {
        type = type.OriginalDefinition;
        while (type.ContainingType is { } outer && !IsIdentifier(type.Name)) type = outer;
        string name = type.MetadataName;
        for (var outer = type.ContainingType; outer is not null; outer = outer.ContainingType) name = outer.MetadataName + "+" + name;
        return type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." + name : name;
    }

    static bool IsIdentifier(string name) =>
        name.Length > 0 && (char.IsLetter(name[0]) || name[0] == '_') && name.All(c => char.IsLetterOrDigit(c) || c == '_');

    /// <summary>The keys a callback parameter of <paramref name="method"/> is looked up by, for the coverage test.</summary>
    public static (string Type, string Member, string Parameter) Key(IMethodSymbol method, IParameterSymbol parameter) =>
        (TypeKey(method.ContainingType), MemberName(method),
         method.MethodKind is MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove ? "value" : parameter.Name);

    /// <summary>True when an entry (exact or wildcard) covers the key.</summary>
    public bool Covers((string Type, string Member, string Parameter) key) => Find(key.Type, key.Member, key.Parameter) is not null;
}
