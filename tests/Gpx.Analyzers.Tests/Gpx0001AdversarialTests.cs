using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX0001 under the adversarial transformations: every rejected shape (Gpx0001Tests and every async NegativeCompile probe) is
/// still rejected exactly once, by GPX0001 or by the guard's CS0619, after any sequence of transformations; the clean shapes stay clean;
/// and the code fix still leaves a clean file.</summary>
public static class Gpx0001AdversarialTests
{
    static readonly HashSet<string> Rejections = ["GPX0001", "CS0619"];

    /// <summary>Probes whose CS0619 is not an async callback (a wrong-arity Update), so transformations of it prove nothing here.</summary>
    static readonly string[] NotAsync = ["TypedWindowUpdateArguments"];

    public static void Register(TestRegistry t) => t.Group("GPX0001/adversarial", t =>
    {
        var probes = Gpx0001Tests.Rejected.Select(c => (c.Name, c.Source, c.Fixable))
            .Concat(Gpx0001Tests.NegativeCompileCases().Where(n => !NotAsync.Contains(n))
                .Select(n => (Name: n, Source: Gpx0001Tests.NegativeCompileSource(n), Fixable: !Gpx0001Tests.NotFixable.Contains(n))))
            .ToArray();
        var rejected = probes.Select(p => p.Source).ToArray();
        var fixable = probes.Where(p => p.Fixable).Select(p => p.Source).ToArray();
        var clean = Gpx0001Tests.Clean.Select(c => c.Source).ToArray();

        t.Test("random transformation sequences: each site is rejected exactly once and nothing else is reported", () =>
            Prop.ForAll(g => Adversarial.Generate(g, rejected, Transformations.All),
                x => Adversarial.Rejected(Adversarial.Run(x.Source, x.Steps, x.Random, Rejections), Rejections), cases: 120));

        t.Test("random transformation sequences: synchronous callbacks and blind spots stay clean", () =>
            Prop.ForAll(g => Adversarial.Generate(g, clean, Transformations.All),
                x => Adversarial.Clean(Adversarial.Run(x.Source, x.Steps, x.Random, Rejections)), cases: 60));

        t.Test("random transformation sequences: the fix leaves a clean file, unless a method group took the lambda's place", () =>
            Prop.ForAll(g => Adversarial.Generate(g, fixable, Transformations.All), x =>
            {
                var run = Adversarial.Run(x.Source, x.Steps, x.Random, Rejections);
                var document = Verify.FixAll(Verify.Document(run.Source), out _);
                var after = Compiler.Diagnostics(document.Project.GetCompilationAsync().GetAwaiter().GetResult()!);
                bool methodGroup = run.Applied.Contains(Transformations.MethodGroup.Name);
                if (after.Any(d => !Rejections.Contains(d.Id)) || after.Length > run.Diagnostics.Length || (!methodGroup && after.Length > 0))
                    Assert.Fail($"after the fix:\n  {string.Join("\n  ", after.Select(Compiler.Describe))}\n" +
                                $"{document.GetTextAsync().GetAwaiter().GetResult()}\nbefore the fix: {run}");
            }, cases: 60));

        foreach (var transformation in Transformations.All)
            t.Test($"{transformation.Name}: applies, and every probe is still rejected exactly once", () =>
            {
                int applied = 0;
                for (int i = 0; i < probes.Length; i++)
                {
                    var seed = 0x6770_7830_3030_31UL + (ulong)i;
                    var run = Adversarial.Run(probes[i].Source, [transformation], new Gen(seed), Rejections);
                    // A transformation with nothing to work on in the bare probe (no local for var/explicit) gets one made first.
                    if (run.Applied.Count == 0 && transformation != Transformations.Alias)
                        run = Adversarial.Run(probes[i].Source, [Transformations.Alias, transformation], new Gen(seed), Rejections);
                    if (!run.Applied.Contains(transformation.Name)) continue;
                    applied++;
                    Adversarial.Rejected(run, Rejections);
                }
                Assert.True(applied > 0, $"'{transformation.Name}' applied to none of the {probes.Length} probes");
            });
    });
}
