// abi-check: verifies Gpx.Platform.Windows interop against Windows.Win32.winmd (x64 layout rules).
// Usage: AbiCheck <winmd> <Interop source dir> <Gpx.Platform.Windows.dll> <out.json>
// Checks: (1) every "const int Method = slot" in Vtbl.cs equals the method's vtable slot (IUnknown = 0..2, bases first);
// (2) every IID_<Interface> GUID equals the interface's [Guid]; (4) LibraryImport parameter counts; (5) UiaIds constants;
// (3) every struct in the Interop namespace whose name is a
// Win32 struct has the same size as the metadata struct computed with x64 alignment. Exit 1 on any mismatch.
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using SA = (int Size, int Align);

var (winmdPath, srcDir, dllPath, outPath) = (args[0], args[1], args[2], args[3]);
using var fs = File.OpenRead(winmdPath);
using var pe = new PEReader(fs);
var md = pe.GetMetadataReader();

// Index type definitions by simple name (first wins; Win32 names are unique enough for the types we use).
var byName = new Dictionary<string, TypeDefinitionHandle>();
foreach (var h in md.TypeDefinitions)
{
    var td = md.GetTypeDefinition(h);
    var n = md.GetString(td.Name);
    if (td.GetDeclaringType().IsNil) byName.TryAdd(n, h);
}

var results = new List<string>();
int fail = 0, pass = 0;
void Report(string kind, string name, bool ok, string detail)
{
    if (ok) pass++; else fail++;
    Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {kind} {name} {detail}");
    results.Add($"{{\"kind\":\"{kind}\",\"name\":\"{name}\",\"ok\":{(ok ? "true" : "false")},\"detail\":\"{detail.Replace("\"", "'")}\"}}");
}

TypeDefinitionHandle? BaseInterface(TypeDefinitionHandle h)
{
    var td = md.GetTypeDefinition(h);
    foreach (var ih in td.GetInterfaceImplementations())
    {
        var ii = md.GetInterfaceImplementation(ih);
        if (ii.Interface.Kind == HandleKind.TypeDefinition) return (TypeDefinitionHandle)ii.Interface;
        if (ii.Interface.Kind == HandleKind.TypeReference)
        {
            var tr = md.GetTypeReference((TypeReferenceHandle)ii.Interface);
            if (byName.TryGetValue(md.GetString(tr.Name), out var b)) return b;
        }
    }
    return null;
}
List<string> Methods(TypeDefinitionHandle h) => md.GetTypeDefinition(h).GetMethods().Select(m => md.GetString(md.GetMethodDefinition(m).Name)).ToList();
int SlotBase(TypeDefinitionHandle h) { var b = BaseInterface(h); return b is null ? 0 : SlotBase(b.Value) + Methods(b.Value).Count; }
string Name(TypeDefinitionHandle h) => md.GetString(md.GetTypeDefinition(h).Name);

// (1) vtable slots
var vtbl = File.ReadAllText(Path.Combine(srcDir, "Vtbl.cs"));
foreach (Match cls in Regex.Matches(vtbl, @"static class (I[A-Z]\w+)\s*\{([^}]*)\}"))
{
    var iface = cls.Groups[1].Value;
    if (!byName.TryGetValue(iface, out var ih)) { Report("vtable", iface, false, "interface not in metadata"); continue; }
    foreach (Match m in Regex.Matches(cls.Groups[2].Value, @"const int (\w+) = (\d+);"))
    {
        var method = m.Groups[1].Value; int slot = int.Parse(m.Groups[2].Value);
        // Look in the named interface first, then its bases (most derived first).
        int? actual = null; string where = "";
        for (TypeDefinitionHandle? cur = ih; cur is not null && actual is null; cur = BaseInterface(cur.Value))
        {
            var ms = Methods(cur.Value);
            int i = ms.IndexOf(method);
            if (i >= 0) { actual = SlotBase(cur.Value) + i; where = Name(cur.Value); }
        }
        if (actual is null) { Report("vtable", $"{iface}.{method}", false, "method not found"); continue; }
        Report("vtable", $"{iface}.{method}", actual == slot, $"source={slot} metadata={actual} (declared in {where})");
    }
}

// (2) IIDs
foreach (Match m in Regex.Matches(vtbl, @"IID_(\w+) = new\(""([0-9a-fA-F-]+)""\)"))
{
    var iface = m.Groups[1].Value; var guid = Guid.Parse(m.Groups[2].Value);
    if (!byName.TryGetValue(iface, out var ih)) { Report("iid", iface, false, "interface not in metadata"); continue; }
    var g = GuidOf(ih);
    Report("iid", iface, g == guid, $"source={guid} metadata={g}");
}
// (2c) other well-known GUID constants (BHID_*, GUID_* e.g. WIC pixel/container formats) against metadata's constant fields
foreach (var f in Directory.GetFiles(srcDir, "*.cs"))
    foreach (Match m in Regex.Matches(File.ReadAllText(f), @"((?:BHID|GUID)_\w+) = new\(""([0-9a-fA-F-]+)""\)"))
    {
        var name = m.Groups[1].Value; var guid = Guid.Parse(m.Groups[2].Value);
        var g = GuidConst(name);
        Report("guid", name, g == guid, g is null ? "constant not in metadata" : $"source={guid} metadata={g} ({Path.GetFileName(f)})");
    }
// (2b) CLSIDs (CLSID_<CoClass> anywhere in the interop sources) against the coclass's [Guid]
foreach (var f in Directory.GetFiles(srcDir, "*.cs"))
    foreach (Match m in Regex.Matches(File.ReadAllText(f), @"CLSID_(\w+) = new\(""([0-9a-fA-F-]+)""\)"))
    {
        var cls = m.Groups[1].Value; var guid = Guid.Parse(m.Groups[2].Value);
        // a coclass TypeDef with [Guid], or (newer metadata) a CLSID_<Name> constant field with [Guid] in an Apis class
        Guid? g = byName.TryGetValue(cls, out var ch) ? GuidOf(ch) : GuidConst("CLSID_" + cls);
        if (g is null) { Report("clsid", cls, false, "neither coclass nor CLSID constant in metadata"); continue; }
        Report("clsid", cls, g == guid, $"source={guid} metadata={g} ({Path.GetFileName(f)})");
    }
Guid? GuidConst(string field)
{
    foreach (var th in md.TypeDefinitions)
    {
        var td = md.GetTypeDefinition(th);
        if (md.GetString(td.Name) != "Apis") continue;
        foreach (var fh in td.GetFields())
        {
            var fd = md.GetFieldDefinition(fh);
            if (md.GetString(fd.Name) == field) return GuidFromAttributes(fd.GetCustomAttributes());
        }
    }
    return null;
}
Guid? GuidOf(TypeDefinitionHandle h) => GuidFromAttributes(md.GetTypeDefinition(h).GetCustomAttributes());
Guid? GuidFromAttributes(CustomAttributeHandleCollection attrs)
{
    foreach (var ah in attrs)
    {
        var a = md.GetCustomAttribute(ah);
        string an = a.Constructor.Kind == HandleKind.MemberReference
            ? md.GetString(md.GetTypeReference((TypeReferenceHandle)md.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent).Name) : "";
        if (an != "GuidAttribute") continue;
        var br = md.GetBlobReader(a.Value);
        br.ReadUInt16();
        uint d1 = br.ReadUInt32(); ushort d2 = br.ReadUInt16(), d3 = br.ReadUInt16();
        var rest = br.ReadBytes(8);
        return new Guid(d1, d2, d3, rest[0], rest[1], rest[2], rest[3], rest[4], rest[5], rest[6], rest[7]);
    }
    return null;
}

// (2b) call signatures: every "(delegate* unmanaged[Stdcall]<...>)V(p)[Vt.I.M]" in the Interop sources must have
// metadata's parameter count (+1 for this) and a matching return kind (HRESULT -> int, void -> void).
var sigProv = new Layout(md, byName);
foreach (var f in Directory.GetFiles(srcDir, "*.cs"))
{
    var text = File.ReadAllText(f);
    foreach (Match m in Regex.Matches(text, @"delegate\* unmanaged\[Stdcall\]<([^>]*)>\)V\(\w+\)\[Vt\.(\w+)\.(\w+)\]"))
    {
        var parts = m.Groups[1].Value.Split(',').Select(s => s.Trim()).ToArray();
        var iface = m.Groups[2].Value; var method = m.Groups[3].Value;
        if (!byName.TryGetValue(iface, out var ih)) { Report("signature", $"{iface}.{method}", false, "interface not in metadata"); continue; }
        MethodDefinition? found = null;
        for (TypeDefinitionHandle? cur = ih; cur is not null && found is null; cur = BaseInterface(cur.Value))
            foreach (var mh in md.GetTypeDefinition(cur.Value).GetMethods())
            { var mdef = md.GetMethodDefinition(mh); if (md.GetString(mdef.Name) == method) { found = mdef; break; } }
        if (found is null) { Report("signature", $"{iface}.{method}", false, "method not found"); continue; }
        var sig = found.Value.DecodeSignature(new RetKind(), null);
        int expected = sig.ParameterTypes.Length + 1;
        int actual = parts.Length - 1;
        string ret = parts[^1];
        bool retOk = sig.ReturnType switch { "HRESULT" => ret == "int", "void" => ret == "void", "BOOL" => ret == "int", "uint" => ret == "uint", "int" => ret == "int", "ptr" => ret.EndsWith("*") || ret == "nint", "nuint" => ret == "nuint", var t when IsEnum(t) => ret is "int" or "uint", _ => false };
        Report("signature", $"{iface}.{method}", expected == actual && retOk, $"params source={actual} metadata={expected} ret source={ret} metadata={sig.ReturnType} ({Path.GetFileName(f)})");
    }
}

// (2c) our own COM vtables (TextRendererShim): "vtbl[Vt.I.M] = (delegate* unmanaged<self, ..., ret>)&F" must match too.
foreach (var f in Directory.GetFiles(Path.Combine(srcDir, ".."), "*.cs", SearchOption.AllDirectories))
{
    foreach (Match m in Regex.Matches(File.ReadAllText(f), @"vtbl\[Vt\.(\w+)\.(\w+)\] = \(delegate\* unmanaged<([^>]*)>\)"))
    {
        var iface = m.Groups[1].Value; var method = m.Groups[2].Value;
        var parts = m.Groups[3].Value.Split(',').Select(s => s.Trim()).ToArray();
        if (!byName.TryGetValue(iface, out var ih)) { Report("callback", $"{iface}.{method}", false, "interface not in metadata"); continue; }
        MethodDefinition? found = null;
        for (TypeDefinitionHandle? cur = ih; cur is not null && found is null; cur = BaseInterface(cur.Value))
            foreach (var mh in md.GetTypeDefinition(cur.Value).GetMethods())
            { var mdef = md.GetMethodDefinition(mh); if (md.GetString(mdef.Name) == method) { found = mdef; break; } }
        if (found is null) { Report("callback", $"{iface}.{method}", false, "method not found"); continue; }
        var sig = found.Value.DecodeSignature(new RetKind(), null);
        int expected = sig.ParameterTypes.Length + 1, actual = parts.Length - 1;
        Report("callback", $"{iface}.{method}", expected == actual, $"params source={actual} metadata={expected} ({Path.GetFileName(f)})");
    }
}

bool IsEnum(string n) => byName.TryGetValue(n, out var h) && md.GetTypeDefinition(h).BaseType.Kind == HandleKind.TypeReference
    && md.GetString(md.GetTypeReference((TypeReferenceHandle)md.GetTypeDefinition(h).BaseType).Name) == "Enum";

// (3) struct sizes: C# struct types in the Interop namespace with a metadata twin.
var asm = Assembly.LoadFrom(dllPath);
var sizeOf = typeof(Unsafe).GetMethod("SizeOf", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)!;
var layout = new Layout(md, byName);
foreach (var t in asm.GetTypes().Where(t => t.IsValueType && !t.IsEnum && t.Namespace == "Gpx.Platform.Windows.Interop" && !t.IsNested))
{
    if (!byName.TryGetValue(t.Name, out var th)) continue;
    var td = md.GetTypeDefinition(th);
    if ((td.Attributes & TypeAttributes.Interface) != 0) continue;
    int cs = (int)sizeOf.MakeGenericMethod(t).Invoke(null, null)!;
    var (ms, al) = layout.Of(th);
    Report("struct", t.Name, cs == ms, $"csharp={cs} metadata_x64={ms} align={al}");
}

// (4) P/Invokes: every [LibraryImport("dll", EntryPoint = "X")] ... static partial <ret> Name(<params>); in the platform sources
// must name a function the metadata knows, with the same parameter count.
var apis = new Dictionary<string, MethodDefinition>();
foreach (var h in md.TypeDefinitions)
{
    var td = md.GetTypeDefinition(h);
    if (md.GetString(td.Name) != "Apis") continue;
    foreach (var mh in td.GetMethods()) { var mdef = md.GetMethodDefinition(mh); apis.TryAdd(md.GetString(mdef.Name), mdef); }
}
foreach (var f in Directory.GetFiles(Path.Combine(srcDir, ".."), "*.cs", SearchOption.AllDirectories))
{
    var text = File.ReadAllText(f);
    foreach (Match m in Regex.Matches(text, @"\[LibraryImport\(""([\w.]+)""([^\]]*)\)\]\s*(?:\[[^\]]*\]\s*)*(?:public |internal |private )?static (?:unsafe )?(?:extern )?partial ([\w*]+) (\w+)\(([^)]*)\);"))
    {
        var dll = m.Groups[1].Value; var opts = m.Groups[2].Value; var name = m.Groups[4].Value; var ps = m.Groups[5].Value.Trim();
        var ep = Regex.Match(opts, @"EntryPoint\s*=\s*""(\w+)""");
        var entry = ep.Success ? ep.Groups[1].Value : name;
        int actual = ps.Length == 0 ? 0 : ParamText.TopLevelCommas(ps) + 1; // commas inside delegate*<...> / generics don't separate parameters
        if (!apis.TryGetValue(entry, out var api)) { Report("pinvoke", $"{dll}!{entry}", false, "function not in metadata"); continue; }
        var sig = api.DecodeSignature(new RetKind(), null);
        Report("pinvoke", $"{dll}!{entry}", sig.ParameterTypes.Length == actual, $"params source={actual} metadata={sig.ParameterTypes.Length} ({Path.GetFileName(f)})");
    }
}

// (5) named constants: "public const int NAME = value;" inside "static class UiaIds { ... }" must equal the metadata literal
// (a const field or an enum member) of the same name.
var wantedConsts = new Dictionary<string, (long Value, string File)>();
foreach (var f in Directory.GetFiles(srcDir, "*.cs"))
    foreach (Match cls in Regex.Matches(File.ReadAllText(f), @"static class UiaIds\s*\{([^}]*)\}"))
        foreach (Match c in Regex.Matches(cls.Groups[1].Value, @"const int (\w+) = (-?\d+);"))
            wantedConsts[c.Groups[1].Value] = (long.Parse(c.Groups[2].Value), Path.GetFileName(f));
var foundConsts = new Dictionary<string, long>();
foreach (var h in md.FieldDefinitions)
{
    var fd = md.GetFieldDefinition(h);
    var fname = md.GetString(fd.Name);
    if (!wantedConsts.ContainsKey(fname) || foundConsts.ContainsKey(fname)) continue;
    var ch = fd.GetDefaultValue();
    if (ch.IsNil) continue;
    var c = md.GetConstant(ch);
    var br = md.GetBlobReader(c.Value);
    long v = c.TypeCode switch
    {
        ConstantTypeCode.Int32 => br.ReadInt32(), ConstantTypeCode.UInt32 => br.ReadUInt32(), ConstantTypeCode.Int16 => br.ReadInt16(),
        ConstantTypeCode.UInt16 => br.ReadUInt16(), ConstantTypeCode.Int64 => br.ReadInt64(), ConstantTypeCode.Byte => br.ReadByte(),
        ConstantTypeCode.SByte => br.ReadSByte(), _ => long.MinValue,
    };
    foundConsts[fname] = v;
}
foreach (var (cname, (value, file)) in wantedConsts.OrderBy(kv => kv.Key, StringComparer.Ordinal))
{
    if (!foundConsts.TryGetValue(cname, out var mv)) { Report("const", cname, false, $"not in metadata ({file})"); continue; }
    Report("const", cname, (mv & 0xFFFFFFFF) == (value & 0xFFFFFFFF), $"source={value} metadata={mv}");
}

File.WriteAllText(outPath, $"{{\"winmd\":\"{Path.GetFileName(winmdPath)}\",\"pass\":{pass},\"fail\":{fail},\"checks\":[{string.Join(",", results)}]}}");
Console.WriteLine($"== abi-check: {pass} ok, {fail} failed -> {outPath}");
return fail == 0 ? 0 : 1;

sealed class Layout(MetadataReader md, Dictionary<string, TypeDefinitionHandle> byName) : ISignatureTypeProvider<SA, object?>
{
    readonly Dictionary<TypeDefinitionHandle, SA> _cache = new();
    public SA Of(TypeDefinitionHandle h)
    {
        if (_cache.TryGetValue(h, out var c)) return c;
        _cache[h] = (8, 8); // placeholder while computing: self-references only occur behind pointers (VARIANT.pvarVal)
        var td = md.GetTypeDefinition(h);
        // Enums: size of value__.
        var baseName = td.BaseType.Kind == HandleKind.TypeReference ? md.GetString(md.GetTypeReference((TypeReferenceHandle)td.BaseType).Name) : "";
        if (baseName == "MulticastDelegate") return _cache[h] = (8, 8);
        if ((td.Attributes & TypeAttributes.Interface) != 0 || baseName == "Object") return _cache[h] = (8, 8);
        var tl = td.GetLayout();
        bool explicitLayout = (td.Attributes & TypeAttributes.ExplicitLayout) != 0;
        int pack = tl.PackingSize == 0 ? 8 : tl.PackingSize;
        int size = 0, align = 1;
        foreach (var fh in td.GetFields())
        {
            var f = md.GetFieldDefinition(fh);
            if ((f.Attributes & FieldAttributes.Static) != 0) continue;
            var (fs, fa) = f.DecodeSignature(this, null);
            if (baseName == "Enum") return _cache[h] = (fs, fa);
            fa = Math.Min(fa, pack);
            align = Math.Max(align, fa);
            if (explicitLayout) size = Math.Max(size, fs);
            else { size = (size + fa - 1) / fa * fa; size += fs; }
        }
        size = (size + align - 1) / align * align;
        return _cache[h] = (size, align);
    }
    public SA GetPrimitiveType(PrimitiveTypeCode t) => t switch
    {
        PrimitiveTypeCode.Boolean or PrimitiveTypeCode.Byte or PrimitiveTypeCode.SByte => (1, 1),
        PrimitiveTypeCode.Char or PrimitiveTypeCode.Int16 or PrimitiveTypeCode.UInt16 => (2, 2),
        PrimitiveTypeCode.Int32 or PrimitiveTypeCode.UInt32 or PrimitiveTypeCode.Single => (4, 4),
        _ => (8, 8),
    };
    public SA GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => Of(h);
    public SA GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var tr = r.GetTypeReference(h);
        var n = r.GetString(tr.Name);
        if (n == "Guid") return (16, 4);
        var d = Resolve(r, h);
        return d is { } def ? Of(def) : (8, 8);
    }

    // Nested types (VARIANT's anonymous unions) are referenced through their enclosing type's reference.
    TypeDefinitionHandle? Resolve(MetadataReader r, TypeReferenceHandle h)
    {
        var tr = r.GetTypeReference(h);
        var n = r.GetString(tr.Name);
        if (tr.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            if (Resolve(r, (TypeReferenceHandle)tr.ResolutionScope) is not { } outer) return null;
            foreach (var nh in r.GetTypeDefinition(outer).GetNestedTypes())
                if (r.GetString(r.GetTypeDefinition(nh).Name) == n) return nh;
            return null;
        }
        return byName.TryGetValue(n, out var d) ? d : null;
    }
    public SA GetPointerType(SA e) => (8, 8);
    public SA GetFunctionPointerType(MethodSignature<SA> s) => (8, 8);
    public SA GetArrayType(SA e, ArrayShape shape) => (e.Size * shape.Sizes.Aggregate(1, (a, b) => a * b), e.Align);
    public SA GetSZArrayType(SA e) => (8, 8);
    public SA GetByReferenceType(SA e) => (8, 8);
    public SA GetGenericInstantiation(SA g, ImmutableArray<SA> a) => g;
    public SA GetGenericMethodParameter(object? c, int i) => (8, 8);
    public SA GetGenericTypeParameter(object? c, int i) => (8, 8);
    public SA GetModifiedType(SA m, SA u, bool req) => u;
    public SA GetPinnedType(SA e) => e;
    public SA GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k) => (8, 8);
}

sealed class RetKind : ISignatureTypeProvider<string, object?>
{
    public string GetPrimitiveType(PrimitiveTypeCode t) => t switch
    {
        PrimitiveTypeCode.Void => "void", PrimitiveTypeCode.UInt32 => "uint", PrimitiveTypeCode.Int32 => "int",
        PrimitiveTypeCode.UIntPtr => "nuint", PrimitiveTypeCode.IntPtr => "nint", _ => t.ToString(),
    };
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => r.GetString(r.GetTypeDefinition(h).Name);
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => r.GetString(r.GetTypeReference(h).Name);
    public string GetPointerType(string e) => "ptr";
    public string GetFunctionPointerType(MethodSignature<string> s) => "ptr";
    public string GetArrayType(string e, ArrayShape s) => "array";
    public string GetSZArrayType(string e) => "array";
    public string GetByReferenceType(string e) => "ptr";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g;
    public string GetGenericMethodParameter(object? c, int i) => "T";
    public string GetGenericTypeParameter(object? c, int i) => "T";
    public string GetModifiedType(string m, string u, bool req) => u;
    public string GetPinnedType(string e) => e;
    public string GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k) => "spec";
}

static class ParamText
{
    /// <summary>Commas outside &lt;&gt;, () and [] (parameter separators of a C# parameter list).</summary>
    public static int TopLevelCommas(string s)
    {
        int depth = 0, n = 0;
        foreach (var c in s)
        {
            if (c is '<' or '(' or '[') depth++;
            else if (c is '>' or ')' or ']') depth--;
            else if (c == ',' && depth == 0) n++;
        }
        return n;
    }
}
