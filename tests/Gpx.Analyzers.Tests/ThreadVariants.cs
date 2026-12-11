using System.Text.RegularExpressions;
using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>Semantics-preserving rewrites of a marked probe, for the thread and async rules (GPX3xxx, GPX4xxx). <see cref="Check"/> runs
/// <see cref="Prop.ForAll"/> over random combinations: renamed locals and parameters, <c>using static Task</c>, a <c>using</c> alias for
/// Task, a file-scoped namespace, parenthesised receivers and fully qualified Gpx types. The markup moves with the code, so every
/// marked diagnostic must survive each rewrite and unmarked code must stay clean.</summary>
public static partial class ThreadVariants
{
    static readonly string[] Names = ["a", "it", "value", "handle", "target", "x1", "@event", "item"];

    /// <summary>Checks <paramref name="markup"/> under <paramref name="cases"/> random rewrites. <paramref name="identifiers"/> are the
    /// locals and parameters that may be renamed and parenthesised as receivers.</summary>
    public static void Check(string markup, string[] identifiers, int cases = 24, ulong seed = 0x3001_4004)
    {
        Prop.ForAll(g =>
        {
            var steps = new List<string>();
            string source = markup;
            foreach (string identifier in identifiers)
                if (g.Bool())
                {
                    string name = Names[g.Int(0, Names.Length - 1)] + "_" + identifier.TrimStart('@');
                    source = Regex.Replace(source, $@"(?<![\w.]){Regex.Escape(identifier)}\b", name);
                    steps.Add($"rename {identifier}->{name}");
                    if (g.Bool()) { source = Regex.Replace(source, $@"(?<![\w.(]){Regex.Escape(name)}(?=\??\.)", $"({name})"); steps.Add($"parenthesise {name}"); }
                }
            switch (g.Int(0, 2))
            {
                case 1:
                    source = "using static System.Threading.Tasks.Task;\n" + TaskMember().Replace(source, "$1");
                    steps.Add("using static Task");
                    break;
                case 2:
                    source = "using Tasks = System.Threading.Tasks.Task;\n" + TaskMember().Replace(source, "Tasks.$1");
                    steps.Add("Task alias");
                    break;
            }
            if (g.Bool()) { source = Regex.Replace(source, @"(?<![\w.])(Entity|WeakEntity|Context|Window|App)(?=[<\s>,)])", "global::Gpx.$1"); steps.Add("qualified Gpx types"); }
            if (g.Bool())
            {
                var usings = UsingDirective().Matches(source);
                int end = usings.Count == 0 ? 0 : usings[^1].Index + usings[^1].Length + 1;
                source = source.Insert(end, "namespace Probe.Variants;\n");
                steps.Add("file-scoped namespace");
            }
            return (Steps: string.Join(", ", steps), Source: source);
        }, variant =>
        {
            try { Verify.Diagnostics(variant.Source); }
            catch (AssertionException e) { throw new AssertionException($"[{variant.Steps}]\n{variant.Source}\n{e.Message}"); }
        }, cases, seed);
    }

    /// <summary><c>Task.Run(</c> and <c>Task.Delay(</c>, keeping markup that starts at the member name.</summary>
    [GeneratedRegex(@"(?<![\w.])Task\.((?:\{\|GPX\d{4}:)?(?:Run|Delay)\b)")]
    private static partial Regex TaskMember();

    [GeneratedRegex(@"^using [^\n]*;$", RegexOptions.Multiline)]
    private static partial Regex UsingDirective();
}
