using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

namespace GpxApiTool;

/// <summary>One visible type: its display name (block title), declaration line and member lines.</summary>
sealed record ApiType(string Name, string Declaration)
{
    public SortedSet<string> Members { get; } = new(StringComparer.Ordinal);
    // Keep the metadata flags for the diff. Parameter defaults and identifiers can also contain modifier words.
    public HashSet<string> AbstractMembers { get; } = new(StringComparer.Ordinal);
    public HashSet<string> RequiredMembers { get; } = new(StringComparer.Ordinal);

    public void Add(string line, MethodAttributes attributes = 0, bool required = false)
    {
        Members.Add(line);
        if ((attributes & MethodAttributes.Abstract) != 0) AbstractMembers.Add(line);
        if (required) RequiredMembers.Add(line);
    }
}

/// <summary>
/// Builds the public API model of one assembly from metadata. Visible = public types (and public / protected / protected internal
/// nested types of visible types) and their public, protected and protected internal members; protected members of sealed types
/// are left out (nobody can derive to reach them). Compiler-generated names (starting with '&lt;') are skipped. Every line is
/// deterministic: fully qualified type names, sorted interfaces and members, invariant number formatting.
/// </summary>
sealed class ApiDump
{
    readonly MetadataReader _r;
    readonly TypeNameProvider _p = new();
    readonly string? _dir;   // the dumped assembly's folder: referenced Gpx assemblies sit next to it in bin/
    readonly IReadOnlyList<string> _peers;   // the other assemblies of this run (a feed extracts each package to its own folder)
    readonly Dictionary<string, HashSet<string>?> _publicTypesByAssembly = new(StringComparer.Ordinal);
    public string AssemblyName { get; }
    public SortedDictionary<string, ApiType> Types { get; } = new(StringComparer.Ordinal);

    ApiDump(MetadataReader reader, string? dir, IReadOnlyList<string> peers)
    {
        _r = reader;
        _dir = dir;
        _peers = peers;
        AssemblyName = reader.GetString(reader.GetAssemblyDefinition().Name);
    }

    /// <summary>Reads one assembly. <paramref name="peers"/> (and the assembly's own folder) are searched for referenced assemblies, so
    /// an interface they declare non-public stays out of the declaration line.</summary>
    public static ApiDump Load(string path, IReadOnlyList<string>? peers = null)
    {
        using var fs = File.OpenRead(path);
        using var pe = new PEReader(fs, PEStreamOptions.PrefetchEntireImage);
        var dump = new ApiDump(pe.GetMetadataReader(), Path.GetDirectoryName(Path.GetFullPath(path)), peers ?? []);
        dump.Build();
        return dump;
    }

    void Build()
    {
        foreach (var h in _r.TypeDefinitions)
        {
            if (!IsVisible(h)) continue;
            var t = BuildType(h);
            Types[t.Name] = t;
        }
    }

    // ---------------------------------------------------------------- visibility

    bool IsVisible(TypeDefinitionHandle h)
    {
        var def = _r.GetTypeDefinition(h);
        if (_r.GetString(def.Name).StartsWith('<')) return false;
        var vis = def.Attributes & TypeAttributes.VisibilityMask;
        if (def.GetDeclaringType().IsNil) return vis == TypeAttributes.Public;
        var outer = def.GetDeclaringType();
        if (!IsVisible(outer)) return false;
        return vis switch
        {
            TypeAttributes.NestedPublic => true,
            TypeAttributes.NestedFamily or TypeAttributes.NestedFamORAssem => !IsSealed(outer),
            _ => false,
        };
    }

    bool IsSealed(TypeDefinitionHandle h) => (_r.GetTypeDefinition(h).Attributes & TypeAttributes.Sealed) != 0;

    static string? MemberAccess(MethodAttributes a, bool sealedType) => (a & MethodAttributes.MemberAccessMask) switch
    {
        MethodAttributes.Public => "public",
        MethodAttributes.Family => sealedType ? null : "protected",
        MethodAttributes.FamORAssem => sealedType ? null : "protected internal",
        _ => null,
    };

    static string? FieldAccess(FieldAttributes a, bool sealedType) => (a & FieldAttributes.FieldAccessMask) switch
    {
        FieldAttributes.Public => "public",
        FieldAttributes.Family => sealedType ? null : "protected",
        FieldAttributes.FamORAssem => sealedType ? null : "protected internal",
        _ => null,
    };

    // ---------------------------------------------------------------- names and generics

    ImmutableArray<string> TypeGenericNames(TypeDefinition def) =>
        def.GetGenericParameters().Select(g => _r.GetString(_r.GetGenericParameter(g).Name)).ToImmutableArray();

    string DisplayName(TypeDefinitionHandle h)
    {
        var def = _r.GetTypeDefinition(h);
        var all = TypeGenericNames(def);
        var outerH = def.GetDeclaringType();
        int outerCount = outerH.IsNil ? 0 : _r.GetTypeDefinition(outerH).GetGenericParameters().Count;
        var name = _r.GetString(def.Name);
        int tick = name.LastIndexOf('`');
        if (tick >= 0) name = name[..tick];
        var own = all.Skip(outerCount).ToList();
        string gen = own.Count == 0 ? "" : "<" + string.Join(", ", own.Select((n, i) => Variance(def.GetGenericParameters()[outerCount + i]) + n)) + ">";
        string prefix = outerH.IsNil
            ? (_r.GetString(def.Namespace) is { Length: > 0 } ns ? ns + "." : "")
            : DisplayName(outerH) + ".";
        return prefix + name + gen;
    }

    string Variance(GenericParameterHandle h)
    {
        var a = _r.GetGenericParameter(h).Attributes & GenericParameterAttributes.VarianceMask;
        return a switch { GenericParameterAttributes.Covariant => "out ", GenericParameterAttributes.Contravariant => "in ", _ => "" };
    }

    string Constraints(GenericParameterHandleCollection gps, GenericContext ctx, byte context, int skip = 0)
    {
        var parts = new List<string>();
        int i = 0;
        foreach (var gh in gps)
        {
            if (i++ < skip) continue;
            var gp = _r.GetGenericParameter(gh);
            var cs = new List<string>();
            var a = gp.Attributes & GenericParameterAttributes.SpecialConstraintMask;
            bool unmanaged = false;
            var typeConstraints = new List<string>();
            foreach (var ch in gp.GetConstraints())
            {
                var c = _r.GetGenericParameterConstraint(ch);
                var constraint = DecodeEntity(c.Type, ctx);
                if ((a & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0 && constraint.Render(null) == "System.ValueType") continue;
                var t = TypeNameProvider.Final(constraint, Annotations(c.GetCustomAttributes(), context));
                if (t.Contains(TypeNameProvider.UnmanagedMarker, StringComparison.Ordinal)) { unmanaged = true; continue; }
                typeConstraints.Add(t);
            }
            if (unmanaged) cs.Add("unmanaged");
            else if ((a & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0) cs.Add("struct");
            var annotation = Annotations(gp.GetCustomAttributes(), context).Next();
            if ((a & GenericParameterAttributes.ReferenceTypeConstraint) != 0) cs.Add(annotation == 2 ? "class?" : "class");
            else if (annotation == 1 && cs.Count == 0 && typeConstraints.Count == 0) cs.Add("notnull");
            typeConstraints.Sort(StringComparer.Ordinal);
            cs.AddRange(typeConstraints);
            if ((a & GenericParameterAttributes.DefaultConstructorConstraint) != 0 && (a & GenericParameterAttributes.NotNullableValueTypeConstraint) == 0) cs.Add("new()");
            if ((gp.Attributes & GenericParameterAttributes.AllowByRefLike) != 0) cs.Add("allows ref struct");
            if (HasAttribute(gp.GetCustomAttributes(), "System.Runtime.CompilerServices.IsUnmanagedAttribute") && !unmanaged) cs.Add("unmanaged");
            if (cs.Count > 0) parts.Add(" where " + _r.GetString(gp.Name) + " : " + string.Join(", ", cs));
        }
        return string.Concat(parts);
    }

    TypeUse DecodeEntity(EntityHandle h, GenericContext ctx) => h.Kind switch
    {
        HandleKind.TypeDefinition or HandleKind.TypeReference => TypeUse.Named(TypeNameProvider.RawName(_r, h), false),
        HandleKind.TypeSpecification => _r.GetTypeSpecification((TypeSpecificationHandle)h).DecodeSignature(_p, ctx),
        _ => throw new BadImageFormatException("Invalid type handle."),
    };

    // ---------------------------------------------------------------- attributes

    string AttributeType(CustomAttribute ca)
    {
        var ctor = ca.Constructor;
        if (ctor.Kind == HandleKind.MemberReference)
        {
            var parent = _r.GetMemberReference((MemberReferenceHandle)ctor).Parent;
            return parent.Kind is HandleKind.TypeReference or HandleKind.TypeDefinition ? TypeNameProvider.RawName(_r, (EntityHandle)parent) : "?";
        }
        if (ctor.Kind == HandleKind.MethodDefinition)
            return TypeNameProvider.RawName(_r, _r.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType());
        return "?";
    }

    bool HasAttribute(CustomAttributeHandleCollection attrs, string fullName)
    {
        foreach (var a in attrs) if (AttributeType(_r.GetCustomAttribute(a)) == fullName) return true;
        return false;
    }

    byte? NullableContext(CustomAttributeHandleCollection attrs)
    {
        foreach (var handle in attrs)
        {
            var attribute = _r.GetCustomAttribute(handle);
            if (AttributeType(attribute) != "System.Runtime.CompilerServices.NullableContextAttribute") continue;
            var blob = AttributeValue(attribute);
            return blob.ReadByte();
        }
        return null;
    }

    byte NullableContext(TypeDefinitionHandle type)
    {
        while (!type.IsNil)
        {
            var def = _r.GetTypeDefinition(type);
            if (NullableContext(def.GetCustomAttributes()) is byte context) return context;
            type = def.GetDeclaringType();
        }
        return 0;
    }

    byte NullableContext(MethodDefinition method) =>
        NullableContext(method.GetCustomAttributes()) ?? NullableContext(method.GetDeclaringType());

    BlobReader AttributeValue(CustomAttribute attribute)
    {
        var value = _r.GetBlobReader(attribute.Value);
        if (value.ReadUInt16() != 1) throw new BadImageFormatException("Invalid attribute prolog.");
        return value;
    }

    NullableFlags Annotations(CustomAttributeHandleCollection attrs, byte context)
    {
        foreach (var handle in attrs)
        {
            var attribute = _r.GetCustomAttribute(handle);
            if (AttributeType(attribute) != "System.Runtime.CompilerServices.NullableAttribute") continue;
            var blob = AttributeValue(attribute);
            // A single repeated flag or an array of flags, then a two-byte named argument count.
            if (blob.RemainingBytes == 3) return new(blob.ReadByte());
            int count = blob.ReadInt32();
            if (count < 1 || count != blob.RemainingBytes - 2) throw new BadImageFormatException("Invalid NullableAttribute.");
            return new(context, blob.ReadBytes(count));
        }
        return new(context);
    }

    // Attributes that change how callers may use an API are listed; compiler bookkeeping is not.
    string Marks(CustomAttributeHandleCollection attrs)
    {
        var marks = new List<string>();
        foreach (var a in attrs)
        {
            var attribute = _r.GetCustomAttribute(a);
            switch (AttributeType(attribute))
            {
                // Existing baselines use [Obsolete] for the error guards. Distinguish a warning becoming an error.
                case "System.ObsoleteAttribute": marks.Add(ObsoleteIsError(attribute) ? "[Obsolete]" : "[Obsolete(warning)]"); break;
                case "System.Diagnostics.CodeAnalysis.ExperimentalAttribute": marks.Add("[Experimental]"); break;
                case "System.Diagnostics.CodeAnalysis.RequiresUnreferencedCodeAttribute": marks.Add("[RequiresUnreferencedCode]"); break;
                case "System.Diagnostics.CodeAnalysis.RequiresDynamicCodeAttribute": marks.Add("[RequiresDynamicCode]"); break;
                case "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute": marks.Add("[SetsRequiredMembers]"); break;
                case "System.FlagsAttribute": marks.Add("[Flags]"); break;
            }
        }
        marks.Sort(StringComparer.Ordinal);
        return marks.Count == 0 ? "" : string.Join(" ", marks) + " ";
    }

    bool ObsoleteIsError(CustomAttribute attribute)
    {
        // Only ObsoleteAttribute(string, bool) takes an error flag. Named properties may follow any overload.
        var ctor = attribute.Constructor;
        var signature = _r.GetBlobReader(ctor.Kind == HandleKind.MemberReference
            ? _r.GetMemberReference((MemberReferenceHandle)ctor).Signature
            : _r.GetMethodDefinition((MethodDefinitionHandle)ctor).Signature);
        signature.ReadSignatureHeader();
        if (signature.ReadCompressedInteger() != 2) return false;
        var value = AttributeValue(attribute);
        value.ReadSerializedString();
        return value.ReadBoolean();
    }

    // ---------------------------------------------------------------- types

    ApiType BuildType(TypeDefinitionHandle h)
    {
        var def = _r.GetTypeDefinition(h);
        var ctx = new GenericContext(TypeGenericNames(def), ImmutableArray<string>.Empty);
        byte context = NullableContext(h);
        var a = def.Attributes;
        string baseName = def.BaseType.IsNil ? "" : TypeNameProvider.Final(DecodeEntity(def.BaseType, ctx));
        bool isInterface = (a & TypeAttributes.Interface) != 0;
        string kind = isInterface ? "interface"
            : baseName == "System.Enum" ? "enum"
            : baseName == "System.ValueType" ? "struct"
            : baseName == "System.MulticastDelegate" ? "delegate"
            : "class";
        bool isSealed = (a & TypeAttributes.Sealed) != 0;
        bool isAbstract = (a & TypeAttributes.Abstract) != 0;
        var vis = (a & TypeAttributes.VisibilityMask) switch
        {
            TypeAttributes.Public or TypeAttributes.NestedPublic => "public",
            TypeAttributes.NestedFamily => "protected",
            TypeAttributes.NestedFamORAssem => "protected internal",
            _ => "?",
        };
        var mods = new List<string> { vis };
        if (kind == "class")
        {
            if (isSealed && isAbstract) mods.Add("static");
            else if (isAbstract) mods.Add("abstract");
            else if (isSealed) mods.Add("sealed");
        }
        var attrs = def.GetCustomAttributes();
        if (kind == "struct" && HasAttribute(attrs, "System.Runtime.CompilerServices.IsReadOnlyAttribute")) mods.Add("readonly");
        if (kind == "struct" && HasAttribute(attrs, "System.Runtime.CompilerServices.IsByRefLikeAttribute")) mods.Add("ref");
        mods.Add(kind);

        var name = DisplayName(h);
        var outerCount = def.GetDeclaringType().IsNil ? 0 : _r.GetTypeDefinition(def.GetDeclaringType()).GetGenericParameters().Count;
        string decl;

        if (kind == "delegate")
        {
            var invoke = def.GetMethods().Select(_r.GetMethodDefinition).First(m => _r.GetString(m.Name) == "Invoke");
            decl = Marks(attrs) + string.Join(" ", mods) + " " + Signature(invoke, ctx, "", isDelegate: true) + Constraints(def.GetGenericParameters(), ctx, context, outerCount);
            return new ApiType(name, decl);
        }

        var bases = new List<string>();
        if (kind == "class" && baseName != "System.Object" && baseName != "") bases.Add(baseName);
        if (kind == "enum")
        {
            var underlying = def.GetFields().Select(_r.GetFieldDefinition).First(f => _r.GetString(f.Name) == "value__");
            bases.Add(TypeNameProvider.Final(underlying.DecodeSignature(_p, ctx)));
        }
        var ifaces = new List<string>();
        foreach (var ih in def.GetInterfaceImplementations())
        {
            var iface = _r.GetInterfaceImplementation(ih).Interface;
            if (!IsVisibleInterface(iface)) continue;
            ifaces.Add(TypeNameProvider.Final(DecodeEntity(iface, ctx)));
        }
        ifaces.Sort(StringComparer.Ordinal);
        bases.AddRange(ifaces);
        decl = Marks(attrs) + string.Join(" ", mods) + (bases.Count > 0 ? " : " + string.Join(", ", bases) : "") + Constraints(def.GetGenericParameters(), ctx, context, outerCount);

        var type = new ApiType(name, decl);
        bool sealedType = isSealed;
        // Fields.
        foreach (var fh in def.GetFields())
        {
            var f = _r.GetFieldDefinition(fh);
            var fname = _r.GetString(f.Name);
            if (fname.StartsWith('<') || (f.Attributes & FieldAttributes.SpecialName) != 0) continue;
            var acc = FieldAccess(f.Attributes, sealedType);
            if (acc == null) continue;
            var ftype = TypeNameProvider.Final(f.DecodeSignature(_p, ctx), Annotations(f.GetCustomAttributes(), context));
            if (kind == "enum")
            {
                type.Add("value " + Marks(f.GetCustomAttributes()) + fname + " = " + ConstantText(f.GetDefaultValue(), null));
                continue;
            }
            var fm = new List<string> { acc };
            if ((f.Attributes & FieldAttributes.Literal) != 0)
            {
                type.Add("field " + Marks(f.GetCustomAttributes()) + string.Join(" ", fm) + " const " + ftype + " " + fname + " = " + ConstantText(f.GetDefaultValue(), ftype));
                continue;
            }
            if ((f.Attributes & FieldAttributes.Static) != 0) fm.Add("static");
            if ((f.Attributes & FieldAttributes.InitOnly) != 0) fm.Add("readonly");
            bool required = HasAttribute(f.GetCustomAttributes(), "System.Runtime.CompilerServices.RequiredMemberAttribute");
            if (required) fm.Add("required");
            type.Add("field " + Marks(f.GetCustomAttributes()) + string.Join(" ", fm) + " " + RefKindType(ftype, isParam: false) + " " + fname, required: required);
        }

        // Accessors are listed through their property / event.
        var accessors = new HashSet<MethodDefinitionHandle>();
        foreach (var ph in def.GetProperties())
        {
            var acc = _r.GetPropertyDefinition(ph).GetAccessors();
            if (!acc.Getter.IsNil) accessors.Add(acc.Getter);
            if (!acc.Setter.IsNil) accessors.Add(acc.Setter);
            foreach (var o in acc.Others) accessors.Add(o);
        }
        foreach (var eh in def.GetEvents())
        {
            var acc = _r.GetEventDefinition(eh).GetAccessors();
            if (!acc.Adder.IsNil) accessors.Add(acc.Adder);
            if (!acc.Remover.IsNil) accessors.Add(acc.Remover);
            if (!acc.Raiser.IsNil) accessors.Add(acc.Raiser);
            foreach (var o in acc.Others) accessors.Add(o);
        }

        // Methods and constructors.
        foreach (var mh in def.GetMethods())
        {
            if (accessors.Contains(mh)) continue;
            var m = _r.GetMethodDefinition(mh);
            var mname = _r.GetString(m.Name);
            if (mname == ".cctor" || mname.StartsWith('<')) continue;
            var acc = MemberAccess(m.Attributes, sealedType);
            if (acc == null) continue;
            var mctx = ctx with { MethodParameters = m.GetGenericParameters().Select(g => _r.GetString(_r.GetGenericParameter(g).Name)).ToImmutableArray() };
            var mods2 = MethodModifiers(m, acc, isInterface, kind);
            if (mname == ".ctor")
            {
                type.Add("ctor " + Marks(m.GetCustomAttributes()) + mods2 + " " + Pretty(name) + Parameters(m, mctx, isExtension: false, out _));
                continue;
            }
            type.Add("method " + Marks(m.GetCustomAttributes()) + mods2 + " " + Signature(m, mctx, mname) + Constraints(m.GetGenericParameters(), mctx, NullableContext(m)), m.Attributes);
        }

        // Properties.
        foreach (var ph in def.GetProperties())
        {
            var p = _r.GetPropertyDefinition(ph);
            var acc = p.GetAccessors();
            var getter = acc.Getter.IsNil ? (MethodDefinition?)null : _r.GetMethodDefinition(acc.Getter);
            var setter = acc.Setter.IsNil ? (MethodDefinition?)null : _r.GetMethodDefinition(acc.Setter);
            string? ga = getter is { } g ? MemberAccess(g.Attributes, sealedType) : null;
            string? sa = setter is { } st ? MemberAccess(st.Attributes, sealedType) : null;
            if (ga == null && sa == null) continue;
            var primary = ga != null ? getter!.Value : setter!.Value;
            // The property's own accessibility is the wider of the two; the narrower accessor is spelled out.
            string propAcc = Wider(ga, sa);
            var sigP = p.DecodeSignature(_p, ctx);
            var ptype = TypeNameProvider.Final(sigP.ReturnType, Annotations(p.GetCustomAttributes(), context));
            var mods3 = MethodModifiers(primary, propAcc, isInterface, kind);
            var pname = _r.GetString(p.Name);
            string indexer = "";
            if (sigP.ParameterTypes.Length > 0)
            {
                indexer = Parameters(primary, ctx, isExtension: false, out _, maxCount: sigP.ParameterTypes.Length);
                indexer = "[" + indexer[1..^1] + "]";
            }
            var parts = new List<string>();
            if (ga != null) parts.Add(Marks(getter!.Value.GetCustomAttributes()) + (ga != propAcc ? ga + " " : "") + "get;");
            if (sa != null)
            {
                var setRet = TypeNameProvider.Final(setter!.Value.DecodeSignature(_p, ctx).ReturnType);
                var word = setRet.Contains(TypeNameProvider.InitMarker, StringComparison.Ordinal) ? "init;" : "set;";
                parts.Add(Marks(setter.Value.GetCustomAttributes()) + (sa != propAcc ? sa + " " : "") + word);
            }
            bool required = HasAttribute(p.GetCustomAttributes(), "System.Runtime.CompilerServices.RequiredMemberAttribute");
            type.Add("property " + Marks(p.GetCustomAttributes()) + mods3 + (required ? " required" : "") + " " + RefKindType(ptype, isParam: false) + " " + pname + indexer + " { " + string.Join(" ", parts) + " }", primary.Attributes, required);
        }

        // Events.
        foreach (var eh in def.GetEvents())
        {
            var e = _r.GetEventDefinition(eh);
            var acc = e.GetAccessors();
            if (acc.Adder.IsNil) continue;
            var adder = _r.GetMethodDefinition(acc.Adder);
            var ea = MemberAccess(adder.Attributes, sealedType);
            if (ea == null) continue;
            var etype = TypeNameProvider.Final(DecodeEntity(e.Type, ctx), Annotations(e.GetCustomAttributes(), context));
            type.Add("event " + Marks(e.GetCustomAttributes()) + MethodModifiers(adder, ea, isInterface, kind) + " " + etype + " " + _r.GetString(e.Name), adder.Attributes);
        }

        return type;
    }

    static string Pretty(string displayName)
    {
        // Constructor lines use the simple type name without generic arguments: "ctor public Foo(int x)".
        var n = displayName;
        int lt = n.IndexOf('<');
        var head = lt >= 0 ? n[..lt] : n;
        int dot = head.LastIndexOf('.');
        return dot >= 0 ? head[(dot + 1)..] : head;
    }

    static string Wider(string? a, string? b)
    {
        static int Rank(string? s) => s switch { "public" => 3, "protected internal" => 2, "protected" => 1, _ => 0 };
        return Rank(a) >= Rank(b) ? a! : b!;
    }

    bool IsVisibleInterface(EntityHandle h)
    {
        if (h.Kind == HandleKind.TypeDefinition) return IsVisible((TypeDefinitionHandle)h);
        if (h.Kind == HandleKind.TypeSpecification)
        {
            var br = _r.GetBlobReader(_r.GetTypeSpecification((TypeSpecificationHandle)h).Signature);
            if (br.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance)
            {
                br.ReadSignatureTypeCode();
                var gh = br.ReadTypeHandle();
                if (gh.Kind == HandleKind.TypeDefinition) return IsVisible((TypeDefinitionHandle)gh);
                if (gh.Kind == HandleKind.TypeReference) return IsVisibleReference((TypeReferenceHandle)gh);
            }
        }
        if (h.Kind == HandleKind.TypeReference) return IsVisibleReference((TypeReferenceHandle)h);
        return true;
    }

    /// <summary>A top-level type from another assembly is visible unless that assembly (one of the peers, or next to the dumped one)
    /// declares it non-public: an internal interface reachable only through InternalsVisibleTo. Nested references and assemblies
    /// that cannot be found (the framework) count as visible.</summary>
    bool IsVisibleReference(TypeReferenceHandle h)
    {
        var tr = _r.GetTypeReference(h);
        if (tr.ResolutionScope.Kind != HandleKind.AssemblyReference) return true;
        var asm = _r.GetString(_r.GetAssemblyReference((AssemblyReferenceHandle)tr.ResolutionScope).Name);
        if (!_publicTypesByAssembly.TryGetValue(asm, out var publicTypes))
        {
            publicTypes = null;
            var file = _peers.FirstOrDefault(d => string.Equals(Path.GetFileNameWithoutExtension(d), asm, StringComparison.Ordinal))
                ?? (_dir is null ? "" : Path.Combine(_dir, asm + ".dll"));
            if (File.Exists(file))
            {
                using var fs = File.OpenRead(file);
                using var pe = new PEReader(fs, PEStreamOptions.PrefetchEntireImage);
                var r = pe.GetMetadataReader();
                publicTypes = new HashSet<string>(StringComparer.Ordinal);
                foreach (var th in r.TypeDefinitions)
                {
                    var def = r.GetTypeDefinition(th);
                    if (def.GetDeclaringType().IsNil && (def.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public)
                        publicTypes.Add(r.GetString(def.Namespace) + "." + r.GetString(def.Name));
                }
            }
            _publicTypesByAssembly[asm] = publicTypes;
        }
        return publicTypes is null || publicTypes.Contains(_r.GetString(tr.Namespace) + "." + _r.GetString(tr.Name));
    }

    string MethodModifiers(MethodDefinition m, string access, bool isInterface, string kind)
    {
        var a = m.Attributes;
        var mods = new List<string> { access };
        bool isStatic = (a & MethodAttributes.Static) != 0;
        bool isVirtual = (a & MethodAttributes.Virtual) != 0;
        bool isAbstract = (a & MethodAttributes.Abstract) != 0;
        bool isFinal = (a & MethodAttributes.Final) != 0;
        bool newSlot = (a & MethodAttributes.NewSlot) != 0;
        if (isStatic) mods.Add("static");
        if (isInterface)
        {
            if (isAbstract) mods.Add("abstract");
            else if (isVirtual && !isFinal) mods.Add("virtual");
            else if (!isStatic) mods.Add("sealed");
        }
        else if (isAbstract) mods.Add(newSlot ? "abstract" : "abstract override");
        else if (isVirtual)
        {
            if (newSlot) { if (!isFinal) mods.Add("virtual"); }   // virtual-final + newslot = implicit interface implementation: not virtual for C#
            else mods.Add(isFinal ? "sealed override" : "override");
        }
        if (kind == "struct" && !isStatic && HasAttribute(m.GetCustomAttributes(), "System.Runtime.CompilerServices.IsReadOnlyAttribute")) mods.Add("readonly");
        return string.Join(" ", mods);
    }

    string Signature(MethodDefinition m, GenericContext ctx, string name, bool isDelegate = false)
    {
        var mctx = ctx;
        var sigM = m.DecodeSignature(_p, mctx);
        var context = NullableContext(m);
        var result = m.GetParameters().FirstOrDefault(h => _r.GetParameter(h).SequenceNumber == 0);
        var ret = TypeNameProvider.Final(sigM.ReturnType, result.IsNil
            ? new NullableFlags(context) : Annotations(_r.GetParameter(result).GetCustomAttributes(), context));
        var gen = m.GetGenericParameters().Count == 0 ? "" : "<" + string.Join(", ", m.GetGenericParameters().Select(g => _r.GetString(_r.GetGenericParameter(g).Name))) + ">";
        bool ext = HasAttribute(m.GetCustomAttributes(), "System.Runtime.CompilerServices.ExtensionAttribute");
        return RefKindType(ret, isParam: false) + " " + (isDelegate ? "" : name) + gen + Parameters(m, mctx, ext, out _);
    }

    static string RefKindType(string t, bool isParam)
    {
        if (t.StartsWith("ref ", StringComparison.Ordinal) && t.EndsWith(TypeNameProvider.InMarker, StringComparison.Ordinal))
            return (isParam ? "in " : "ref readonly ") + t[4..^TypeNameProvider.InMarker.Length];
        return t;
    }

    string Parameters(MethodDefinition m, GenericContext ctx, bool isExtension, out int count, int maxCount = int.MaxValue)
    {
        var sigM = m.DecodeSignature(_p, ctx);
        byte context = NullableContext(m);
        var names = new string[sigM.ParameterTypes.Length];
        var info = new Parameter?[sigM.ParameterTypes.Length];
        foreach (var ph in m.GetParameters())
        {
            var p = _r.GetParameter(ph);
            if (p.SequenceNumber == 0 || p.SequenceNumber > names.Length) continue;
            names[p.SequenceNumber - 1] = _r.GetString(p.Name);
            info[p.SequenceNumber - 1] = p;
        }
        var parts = new List<string>();
        count = Math.Min(maxCount, sigM.ParameterTypes.Length);
        for (int i = 0; i < count; i++)
        {
            var t = TypeNameProvider.Final(sigM.ParameterTypes[i], info[i] is { } parameter
                ? Annotations(parameter.GetCustomAttributes(), context) : new NullableFlags(context));
            var sb = new StringBuilder();
            if (i == 0 && isExtension) sb.Append("this ");
            if (info[i] is { } p)
            {
                var pa = p.GetCustomAttributes();
                if (HasAttribute(pa, "System.ParamArrayAttribute") || HasAttribute(pa, "System.Runtime.CompilerServices.ParamCollectionAttribute")) sb.Append("params ");
                if (HasAttribute(pa, "System.Runtime.CompilerServices.ScopedRefAttribute")) sb.Append("scoped ");
                if (t.StartsWith("ref ", StringComparison.Ordinal))
                {
                    // Virtual 'in' and 'ref readonly' both have modreq(InAttribute); only the latter requires a location.
                    bool inMarker = t.EndsWith(TypeNameProvider.InMarker, StringComparison.Ordinal);
                    if (inMarker) t = t[..^TypeNameProvider.InMarker.Length];
                    if (HasAttribute(pa, "System.Runtime.CompilerServices.RequiresLocationAttribute")) t = "ref readonly " + t[4..];
                    // Non-virtual 'in' parameters carry [IsReadOnly] on the parameter instead of the modreq(InAttribute) marker.
                    else if (inMarker || HasAttribute(pa, "System.Runtime.CompilerServices.IsReadOnlyAttribute")) t = "in " + t[4..];
                    else if ((p.Attributes & ParameterAttributes.Out) != 0 && (p.Attributes & ParameterAttributes.In) == 0) t = "out " + t[4..];
                }
                sb.Append(t).Append(' ').Append(names[i] ?? "arg" + i);
                if ((p.Attributes & ParameterAttributes.HasDefault) != 0) sb.Append(" = ").Append(ConstantText(p.GetDefaultValue(), t));
                else if ((p.Attributes & ParameterAttributes.Optional) != 0) sb.Append(" = <optional>");
            }
            else sb.Append(t).Append(" arg").Append(i);
            parts.Add(sb.ToString());
        }
        return "(" + string.Join(", ", parts) + ")";
    }

    static readonly HashSet<string> Keywords = ["bool", "byte", "sbyte", "char", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "nint", "nuint", "string", "object"];

    string ConstantText(ConstantHandle h, string? type)
    {
        if (h.IsNil) return "<none>";
        var c = _r.GetConstant(h);
        var br = _r.GetBlobReader(c.Value);
        string v = c.TypeCode switch
        {
            ConstantTypeCode.Boolean => br.ReadBoolean() ? "true" : "false",
            ConstantTypeCode.Char => "'\\u" + ((int)br.ReadChar()).ToString("X4", CultureInfo.InvariantCulture) + "'",
            ConstantTypeCode.SByte => br.ReadSByte().ToString(CultureInfo.InvariantCulture),
            ConstantTypeCode.Byte => br.ReadByte().ToString(CultureInfo.InvariantCulture),
            ConstantTypeCode.Int16 => br.ReadInt16().ToString(CultureInfo.InvariantCulture),
            ConstantTypeCode.UInt16 => br.ReadUInt16().ToString(CultureInfo.InvariantCulture),
            ConstantTypeCode.Int32 => br.ReadInt32().ToString(CultureInfo.InvariantCulture),
            ConstantTypeCode.UInt32 => br.ReadUInt32().ToString(CultureInfo.InvariantCulture),
            ConstantTypeCode.Int64 => br.ReadInt64().ToString(CultureInfo.InvariantCulture),
            ConstantTypeCode.UInt64 => br.ReadUInt64().ToString(CultureInfo.InvariantCulture),
            ConstantTypeCode.Single => br.ReadSingle().ToString("R", CultureInfo.InvariantCulture),
            ConstantTypeCode.Double => br.ReadDouble().ToString("R", CultureInfo.InvariantCulture),
            ConstantTypeCode.String => br.Length == 0 ? "\"\"" : Quote(br.ReadUTF16(br.Length)),
            ConstantTypeCode.NullReference => type is { } t && !t.EndsWith('?') && !IsReferenceLike(t) ? "default" : "null",
            _ => "?",
        };
        if (type is { } tt && c.TypeCode is not (ConstantTypeCode.NullReference or ConstantTypeCode.String or ConstantTypeCode.Boolean or ConstantTypeCode.Char))
        {
            var bare = tt.TrimEnd('?');
            if (!Keywords.Contains(bare) && !bare.StartsWith("in ", StringComparison.Ordinal)) v = "(" + bare + ")" + v;
        }
        return v;
    }

    static bool IsReferenceLike(string t) => t is "string" or "object" || t.EndsWith("[]", StringComparison.Ordinal) || !t.Contains('.');

    static string Quote(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (ch < 0x20 || ch > 0x7e) sb.Append("\\u").Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture));
                    else sb.Append(ch);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    // ---------------------------------------------------------------- text form

    public const string Header = "# Public API baseline: generated from compiled metadata by packaging/api-check.sh (GpxApiTool). Do not edit by hand.";

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.Append(Header).Append('\n');
        sb.Append("# assembly: ").Append(AssemblyName).Append('\n');
        sb.Append("# Review changes with docs/VERSIONING.md. Format: a type's display name, then indented 'decl' + member lines.").Append('\n');
        foreach (var t in Types.Values)
        {
            sb.Append(t.Name).Append('\n');
            sb.Append("  decl ").Append(t.Declaration).Append('\n');
            foreach (var m in t.Members) sb.Append("  ").Append(m).Append('\n');
        }
        return sb.ToString();
    }
}
