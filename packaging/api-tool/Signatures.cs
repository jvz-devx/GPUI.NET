using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace GpxApiTool;

/// <summary>Generic parameter names in scope while decoding a signature.</summary>
sealed record GenericContext(ImmutableArray<string> TypeParameters, ImmutableArray<string> MethodParameters)
{
    public static readonly GenericContext Empty = new(ImmutableArray<string>.Empty, ImmutableArray<string>.Empty);
}

// The signature decoder builds types inside out, but Roslyn encodes nullable flags outside in.
// Defer formatting until the caller supplies the flags for the whole field, parameter or return.
// https://github.com/dotnet/roslyn/blob/main/docs/features/nullable-metadata.md
sealed class NullableFlags(byte context, byte[]? flags = null)
{
    int _index;
    public byte Next() => flags == null ? context : flags[_index++];
    public string Suffix() => Next() switch { 2 => "?", 0 => "~", _ => "" };
}

sealed record TypeUse(Func<NullableFlags?, string> Render, bool ValueType = false)
{
    public static TypeUse Named(string name, bool valueType) =>
        new(flags => valueType ? name : name + flags?.Suffix(), valueType);

    public static TypeUse Parameter(string name) =>
        new(flags => flags?.Next() == 2 ? name + "?" : name);
}

/// <summary>Decodes metadata signatures to C#-like display strings with fully qualified type names.</summary>
sealed class TypeNameProvider : ISignatureTypeProvider<TypeUse, GenericContext>
{
    public const string InMarker = " modreq(System.Runtime.InteropServices.InAttribute)";
    public const string InitMarker = " modreq(System.Runtime.CompilerServices.IsExternalInit)";
    public const string UnmanagedMarker = " modreq(System.Runtime.InteropServices.UnmanagedType)";

    public TypeUse GetPrimitiveType(PrimitiveTypeCode typeCode) => TypeUse.Named(typeCode switch
    {
        PrimitiveTypeCode.Boolean => "bool",
        PrimitiveTypeCode.Byte => "byte",
        PrimitiveTypeCode.SByte => "sbyte",
        PrimitiveTypeCode.Char => "char",
        PrimitiveTypeCode.Int16 => "short",
        PrimitiveTypeCode.UInt16 => "ushort",
        PrimitiveTypeCode.Int32 => "int",
        PrimitiveTypeCode.UInt32 => "uint",
        PrimitiveTypeCode.Int64 => "long",
        PrimitiveTypeCode.UInt64 => "ulong",
        PrimitiveTypeCode.Single => "float",
        PrimitiveTypeCode.Double => "double",
        PrimitiveTypeCode.IntPtr => "nint",
        PrimitiveTypeCode.UIntPtr => "nuint",
        PrimitiveTypeCode.Object => "object",
        PrimitiveTypeCode.String => "string",
        PrimitiveTypeCode.TypedReference => "System.TypedReference",
        PrimitiveTypeCode.Void => "void",
        _ => typeCode.ToString(),
    }, typeCode is not (PrimitiveTypeCode.String or PrimitiveTypeCode.Object));

    // Raw names keep arity markers and join nested types with '/': Ns.Outer`1/Inner`2. GetGenericInstantiation and Pretty render them.
    public TypeUse GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) =>
        TypeUse.Named(RawName(reader, handle), rawTypeKind == (byte)SignatureTypeKind.ValueType);

    public TypeUse GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) =>
        TypeUse.Named(RawName(reader, handle), rawTypeKind == (byte)SignatureTypeKind.ValueType);

    public TypeUse GetTypeFromSpecification(MetadataReader reader, GenericContext genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

    public TypeUse GetSZArrayType(TypeUse elementType) => ArrayType(elementType, "[]");

    public TypeUse GetArrayType(TypeUse elementType, ArrayShape shape) => ArrayType(elementType, "[" + new string(',', Math.Max(0, shape.Rank - 1)) + "]");

    static TypeUse ArrayType(TypeUse element, string brackets) => new(flags =>
    {
        var suffix = flags?.Suffix();
        return element.Render(flags) + brackets + suffix;
    });

    public TypeUse GetByReferenceType(TypeUse elementType) => new(flags => "ref " + elementType.Render(flags));

    public TypeUse GetPointerType(TypeUse elementType) => new(flags => elementType.Render(flags) + "*");

    public TypeUse GetPinnedType(TypeUse elementType) => elementType;

    public TypeUse GetGenericTypeParameter(GenericContext genericContext, int index) =>
        TypeUse.Parameter(index < genericContext.TypeParameters.Length ? genericContext.TypeParameters[index] : "!" + index);

    public TypeUse GetGenericMethodParameter(GenericContext genericContext, int index) =>
        TypeUse.Parameter(index < genericContext.MethodParameters.Length ? genericContext.MethodParameters[index] : "!!" + index);

    public TypeUse GetFunctionPointerType(MethodSignature<TypeUse> signature)
    {
        var conv = signature.Header.CallingConvention switch
        {
            SignatureCallingConvention.Default => "",
            SignatureCallingConvention.Unmanaged => " unmanaged",
            SignatureCallingConvention.CDecl => " unmanaged[Cdecl]",
            SignatureCallingConvention.StdCall => " unmanaged[Stdcall]",
            SignatureCallingConvention.ThisCall => " unmanaged[Thiscall]",
            SignatureCallingConvention.FastCall => " unmanaged[Fastcall]",
            var c => " " + c,
        };
        return new(flags =>
        {
            var result = signature.ReturnType.Render(flags);
            return "delegate*" + conv + "<" + string.Join(", ", signature.ParameterTypes.Select(p => p.Render(flags)).Append(result)) + ">";
        });
    }

    public TypeUse GetModifiedType(TypeUse modifier, TypeUse unmodifiedType, bool isRequired)
    {
        // modopt (IsVolatile, IsLong, calling-convention hints) is not part of the C# surface tracked here; modreq is kept and
        // rendered by the member formatter (in / ref readonly / init / unmanaged).
        if (!isRequired) return unmodifiedType;
        return new(flags => unmodifiedType.Render(flags) + " modreq(" + modifier.Render(null) + ")");
    }

    public TypeUse GetGenericInstantiation(TypeUse genericType, ImmutableArray<TypeUse> typeArguments) => new(flags =>
    {
        var name = genericType.Render(null);
        string? suffix = "";
        if (!genericType.ValueType) suffix = flags?.Suffix();
        else if (name != "System.Nullable`1") flags?.Next();
        return Instantiate(name, typeArguments.Select(t => t.Render(flags)).ToArray()) + suffix;
    });

    public static string Final(TypeUse type, NullableFlags? flags = null) => Final(type.Render(flags));

    /// <summary>Turns a decoded string that may still hold raw names (nesting '/', arity markers) into its display form.</summary>
    public static string Final(string decoded) => System.Text.RegularExpressions.Regex.Replace(decoded.Replace('/', '.'), "`[0-9]+", "");

    /// <summary>Removes arity markers and turns '/' nesting into '.'.</summary>
    public static string Pretty(string raw)
    {
        var parts = raw.Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            int tick = parts[i].LastIndexOf('`');
            if (tick >= 0) parts[i] = parts[i][..tick];
        }
        return string.Join(".", parts);
    }

    /// <summary>Renders a raw generic name with its arguments distributed over the nesting chain: Outer`1/Inner`1 -> Outer&lt;A&gt;.Inner&lt;B&gt;.</summary>
    public static string Instantiate(string raw, IReadOnlyList<string> typeArguments)
    {
        if (raw == "System.Nullable`1" && typeArguments.Count == 1) return typeArguments[0] + "?";
        var parts = raw.Split('/');
        var sb = new System.Text.StringBuilder();
        int next = 0;
        for (int s = 0; s < parts.Length; s++)
        {
            if (s > 0) sb.Append('.');
            var seg = parts[s];
            int tick = seg.LastIndexOf('`');
            if (tick >= 0 && int.TryParse(seg.AsSpan(tick + 1), out int arity))
            {
                sb.Append(seg, 0, tick).Append('<');
                for (int a = 0; a < arity; a++)
                {
                    if (a > 0) sb.Append(", ");
                    sb.Append(next < typeArguments.Count ? typeArguments[next++] : "?");
                }
                sb.Append('>');
            }
            else sb.Append(seg);
        }
        return sb.ToString();
    }

    public static string RawName(MetadataReader reader, TypeDefinitionHandle handle)
    {
        var def = reader.GetTypeDefinition(handle);
        var name = reader.GetString(def.Name);
        var declaring = def.GetDeclaringType();
        if (!declaring.IsNil) return RawName(reader, declaring) + "/" + name;
        var ns = reader.GetString(def.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    public static string RawName(MetadataReader reader, TypeReferenceHandle handle)
    {
        var r = reader.GetTypeReference(handle);
        var name = reader.GetString(r.Name);
        if (r.ResolutionScope.Kind == HandleKind.TypeReference) return RawName(reader, (TypeReferenceHandle)r.ResolutionScope) + "/" + name;
        var ns = reader.GetString(r.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    public static string RawName(MetadataReader reader, EntityHandle handle) => handle.Kind switch
    {
        HandleKind.TypeDefinition => RawName(reader, (TypeDefinitionHandle)handle),
        HandleKind.TypeReference => RawName(reader, (TypeReferenceHandle)handle),
        _ => "?",
    };
}
