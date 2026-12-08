using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Testing;
using GpxApiTool;

namespace Gpx.Core.Tests;

static class CallbackCoverageTests
{
    static readonly TypeNameProvider TypeNames = new();
    static readonly Assembly Assembly = typeof(CallbackCoverageTests).Assembly;

    public static void Register(TestRegistry tests) =>
        tests.Test("async callback coverage/each public Action parameter has an error overload or exception", Check);

    static void OptionalCallbacksAcceptNullAndDefault(Window window, App app, GridSelection<int> selection, IClipboardAdapter clipboard)
    {
        Ui.Div().Pressable(window, app, "press", null, out _);
        Ui.Div().Pressable(window, app, "press", null);
        Ui.Div().Pressable(window, app, "press", onPress: null, disabled: true);
        Ui.Div().Pressable(window, app, "press", default, out _);
        Ui.Div().Toggle(window, app, "toggle", true, null);
        GridKeys.Wire(Ui.Div(), selection, () => default!, 2, () => 1, (key, col) => "", clipboard, null);
        GridKeys.Wire(Ui.Div(), selection, () => default!, 2, () => 1, (key, col) => "", clipboard, changed: null);
        GridKeys.Wire<int>(Ui.Div(), selection, () => default!, 2, () => 1, (key, col) => "", clipboard, changed: default);
    }

    static void Check()
    {
        using var allowlist = new StreamReader(Assembly.GetManifestResourceStream("ActionAllowlist")!);
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal);
        while (allowlist.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
            var entry = line.Split(" | ", 2);
            Assert.True(entry.Length == 2 && !string.IsNullOrWhiteSpace(entry[1]), $"Missing exception rationale: {line}");
            reasons.Add(entry[0], entry[1]);
        }

        var missing = new List<string>();
        foreach (var library in new[] { "Gpx", "Gpx.Components", "Gpx.Kit" })
        {
            using var stream = Assembly.GetManifestResourceStream($"CallbackMetadata.{library}")
                ?? throw new InvalidOperationException($"Missing complete assembly metadata for {library}.");
            using var pe = new PEReader(stream);
            var reader = pe.GetMetadataReader();
            foreach (var handle in reader.TypeDefinitions.Where(handle => IsPublic(reader, handle)))
            {
                var name = TypeNameProvider.RawName(reader, handle);
                var methods = reader.GetTypeDefinition(handle).GetMethods().Select(reader.GetMethodDefinition)
                    .Where(method => (method.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public)
                    .Select(method => new Member(reader, method)).ToArray();
                foreach (var method in methods)
                {
                    for (int index = 0; index < method.Parameters.Length; index++)
                    {
                        if (!IsAction(method.Parameters[index])) continue;
                        var guards = methods.Where(candidate => Guards(method, candidate, index)).ToArray();
                        if (guards.Any(candidate => method.Arity == 0 || candidate.Arity == method.Arity)) continue;
                        var key = $"{name}.{method.Name}`{method.Arity}({string.Join(", ", method.Parameters)})#{index + 1}";
                        if (!reasons.TryGetValue(key, out var reason) ||
                            reason.StartsWith("Partial guard: ", StringComparison.Ordinal) != (guards.Length > 0))
                            missing.Add(key);
                        else
                            reasons.Remove(key);
                    }
                }
            }
        }

        Assert.True(missing.Count == 0 && reasons.Count == 0,
            string.Join(Environment.NewLine, missing.Order().Select(key => $"Missing guard or rationale: {key}")
                .Concat(reasons.Keys.Order().Select(key => $"Stale allowlist entry: {key}"))));
    }

    static bool IsPublic(MetadataReader reader, TypeDefinitionHandle handle)
    {
        var type = reader.GetTypeDefinition(handle);
        return (type.Attributes & TypeAttributes.VisibilityMask) switch
        {
            TypeAttributes.Public => true,
            TypeAttributes.NestedPublic => IsPublic(reader, type.GetDeclaringType()),
            _ => false,
        };
    }

    static bool IsAction(string type)
    {
        if (type.StartsWith("ref ", StringComparison.Ordinal)) type = type[4..];
        return type == "System.Action" || type.StartsWith("System.Action<", StringComparison.Ordinal) && type.EndsWith('>');
    }

    static bool Guards(Member original, Member candidate, int index)
    {
        if (!candidate.Error || original.Name != candidate.Name || original.Instance != candidate.Instance ||
            original.Parameters.Length != candidate.Parameters.Length || original.Arity > candidate.Arity ||
            original.Arity + 1 < candidate.Arity) return false;
        var type = original.Parameters[index];
        if (type.StartsWith("ref ", StringComparison.Ordinal)) return false;
        var func = type == "System.Action" ? "System.Func<" : $"System.Func<{type[14..^1]}, ";
        var result = candidate.Parameters[index];
        if (result != func + "System.Threading.Tasks.ValueTask>" && result != func + "System.Threading.Tasks.Task>" &&
            !(candidate.Arity == original.Arity + 1 && candidate.LastParameterIsTask && result == $"{func}!!{original.Arity}>"))
            return false;
        for (int other = 0; other < original.Parameters.Length; other++)
            if (other != index && original.Parameters[other] != candidate.Parameters[other]) return false;
        return true;
    }

    sealed class Member(MetadataReader reader, MethodDefinition method)
    {
        public readonly string Name = reader.GetString(method.Name);
        public readonly System.Collections.Immutable.ImmutableArray<string> Parameters = method.DecodeSignature(TypeNames, GenericContext.Empty).ParameterTypes;
        public readonly int Arity = method.GetGenericParameters().Count;
        public readonly bool Instance = (method.Attributes & MethodAttributes.Static) == 0;
        public readonly bool Error = method.GetCustomAttributes().Any(handle => IsObsoleteError(reader, handle));
        public readonly bool LastParameterIsTask = method.GetGenericParameters().LastOrDefault() is { IsNil: false } last &&
            reader.GetGenericParameter(last).GetConstraints().Any(handle =>
                TypeNameProvider.RawName(reader, reader.GetGenericParameterConstraint(handle).Type) == "System.Threading.Tasks.Task");
    }

    static bool IsObsoleteError(MetadataReader reader, CustomAttributeHandle handle)
    {
        var attribute = reader.GetCustomAttribute(handle);
        if (attribute.Constructor.Kind != HandleKind.MemberReference ||
            TypeNameProvider.RawName(reader, reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent) != "System.ObsoleteAttribute")
            return false;
        var blob = reader.GetBlobReader(attribute.Value);
        if (blob.ReadUInt16() != 1) return false;
        var message = blob.ReadSerializedString();
        return blob.RemainingBytes >= 3 && blob.ReadBoolean() && message?.Contains("cx.Spawn", StringComparison.Ordinal) == true;
    }
}
