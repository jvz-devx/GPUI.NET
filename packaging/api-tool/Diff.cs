using System.Text;
using System.Text.RegularExpressions;

namespace GpxApiTool;

/// <summary>A parsed baseline file: type name -&gt; (declaration, member lines).</summary>
sealed class ApiText
{
    public SortedDictionary<string, (string Decl, SortedSet<string> Members)> Types { get; } = new(StringComparer.Ordinal);

    public static ApiText Parse(string text)
    {
        var r = new ApiText();
        string? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (!line.StartsWith("  ", StringComparison.Ordinal)) { current = line; r.Types[current] = ("", new SortedSet<string>(StringComparer.Ordinal)); continue; }
            if (current == null) continue;
            var body = line[2..];
            if (body.StartsWith("decl ", StringComparison.Ordinal)) r.Types[current] = (body[5..], r.Types[current].Members);
            else r.Types[current].Members.Add(body);
        }
        return r;
    }
}

/// <summary>
/// Baseline vs current. Breaking (or needing review): a removed type or member, a changed type declaration (kind, modifiers, base
/// type, interfaces, constraints), and new abstract members (including static abstract interface members) or required
/// fields and properties on existing types. A changed member signature shows as the old line
/// removed and the new line added; both are listed under breaking. All other additions are listed apart.
/// </summary>
sealed class Diff
{
    public List<(string Type, string Line)> Breaking { get; } = [];
    public List<(string Type, string Line)> Additions { get; } = [];
    public bool IsEmpty => Breaking.Count == 0 && Additions.Count == 0;

    static readonly Regex NameRx = new(@"^(?<kind>ctor|method|property|field|event|value)\s(?:\[[^\]]+\] )*.*?(?<name>[A-Za-z_][A-Za-z0-9_]*|this)(?:<[^()]*>)?\s*(?:\(|\[|\s\{|\s=|$)", RegexOptions.Compiled);

    static string MemberKey(string line)
    {
        // kind + member name, used to show a removed and an added overload with the same name next to each other.
        var m = NameRx.Match(line);
        return m.Success ? m.Groups["kind"].Value + ":" + m.Groups["name"].Value : line;
    }

    public static Diff Compare(ApiText baseline, ApiDump current, bool allowDeprecations = false)
    {
        var d = new Diff();
        foreach (var (name, (decl, members)) in baseline.Types)
        {
            if (!current.Types.TryGetValue(name, out var now))
            {
                d.Breaking.Add((name, "- type removed: decl " + decl));
                continue;
            }
            if (now.Declaration != decl && !(allowDeprecations && now.Declaration == "[Obsolete(warning)] " + decl))
            {
                d.Breaking.Add((name, "- decl " + decl));
                d.Breaking.Add((name, "+ decl " + now.Declaration));
            }
            var removed = members.Where(m => !now.Members.Contains(m)).ToList();
            var added = now.Members.Where(m => !members.Contains(m)).ToList();
            if (allowDeprecations)
            {
                // A minor may warn about an old member, but may not turn a warning into an error.
                removed.RemoveAll(m => added.Remove(m.Insert(m.IndexOf(' ') + 1, "[Obsolete(warning)] ")));
            }
            var removedKeys = removed.Select(MemberKey).ToHashSet(StringComparer.Ordinal);
            foreach (var m in removed) d.Breaking.Add((name, "- " + m));
            foreach (var m in added)
            {
                if (removedKeys.Contains(MemberKey(m))) d.Breaking.Add((name, "+ " + m + "    (replaces a removed member of the same name)"));
                else if (now.AbstractMembers.Contains(m)) d.Breaking.Add((name, "+ " + m + "    (new abstract member: breaks existing implementations/derived types)"));
                else if (now.RequiredMembers.Contains(m)) d.Breaking.Add((name, "+ " + m + "    (new required member: review existing object initializers)"));
                else d.Additions.Add((name, "+ " + m));
            }
        }
        foreach (var (name, t) in current.Types)
        {
            if (baseline.Types.ContainsKey(name)) continue;
            d.Additions.Add((name, "+ new type: decl " + t.Declaration + " (" + t.Members.Count + " members)"));
        }
        return d;
    }

    public void Write(StringBuilder sb)
    {
        if (Breaking.Count > 0)
        {
            sb.Append("  BREAKING OR CHANGED (needs review; a 1.x release may not ship these):\n");
            WriteGroup(sb, Breaking);
        }
        if (Additions.Count > 0)
        {
            sb.Append("  ADDITIONS (compatible; review naming and docs):\n");
            WriteGroup(sb, Additions);
        }
    }

    static void WriteGroup(StringBuilder sb, List<(string Type, string Line)> items)
    {
        foreach (var g in items.GroupBy(i => i.Type).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            sb.Append("    ").Append(g.Key).Append('\n');
            foreach (var (_, line) in g) sb.Append("      ").Append(line).Append('\n');
        }
    }
}
