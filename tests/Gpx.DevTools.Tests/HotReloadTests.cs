// M2 lane 2 (worker R): dev-loop hot-reload hints (src/Gpx/App/HotReload.cs). Calls the MetadataUpdateHandler directly with a type list,
// so no dotnet watch is needed: a baseline taken from a "before" type stands in for the type as it was before the edit.
using System.Reflection;
using Gpx;
using Gpx.Testing;

namespace Gpx.DevTools.Tests;

// "Before" and "after" versions of edited views (the handler compares shapes, so two types stand in for one type before/after an edit).
sealed class CounterViewBefore { int _count = 0; public int Count => _count; }
sealed class CounterView { int _count = 0; int _extra = 7; public int Sum => _count + _extra; }
sealed class LabelViewBefore { readonly string _label = "a"; public string Label => _label; }
sealed class LabelView { readonly string _label = "b"; public string Label => _label; }

static class HotReloadTests
{
    static List<string> Update(params Type[] types)
    {
        var err = Console.Error;
        var sw = new StringWriter();
#if DEBUG
        var got = new List<string>();
        void On(string l) => got.Add(l);
        HotReloadHints.Hint += On;
#endif
        Console.SetError(sw);
        try { HotReload.UpdateApplication(types); }
        finally
        {
            Console.SetError(err);
#if DEBUG
            HotReloadHints.Hint -= On;
#endif
        }
        var printed = sw.ToString().Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l.StartsWith("GPX_HOT_RELOAD_HINT", StringComparison.Ordinal)).ToList();
#if DEBUG
        Assert.SequenceEqual(got, printed, "every hint is printed to stderr as one line");
#endif
        Assert.True(sw.ToString().Contains("GPX_HOT_RELOAD {", StringComparison.Ordinal), "the bench trace line is still printed");
        return printed;
    }

    public static void Register(TestRegistry t) => t.Group("hot-reload", t =>
    {
        t.Test("hints: gained field, changed initializer, setup code; method-body edits and closures stay silent (Debug JIT); absent from Release / Native AOT", () =>
        {
#if DEBUG
            Assert.True(HotReload.HintsSupported, "Debug JIT test build: hints compiled in and on");
            {
                // New field: existing instances keep default values.
                HotReloadHints.Baseline(typeof(CounterView), HotReloadHints.Shape(typeof(CounterViewBefore)));
                var l1 = Update(typeof(CounterView));
                Assert.Equal(1, l1.Count, string.Join("\n", l1));
                Assert.True(l1[0].Contains("CounterView gained field(s) _extra", StringComparison.Ordinal) && l1[0].Contains("default values", StringComparison.Ordinal)
                    && l1[0].Contains("Ctrl+R", StringComparison.Ordinal), l1[0]);
                Assert.Equal(0, Update(typeof(CounterView)).Count, "re-baselined after the update: the next update is quiet");

                // Field initializer changed (constructor IL differs, same fields).
                HotReloadHints.Baseline(typeof(LabelView), HotReloadHints.Shape(typeof(LabelViewBefore)) with { InstanceFields = HotReloadHints.Shape(typeof(LabelView)).InstanceFields });
                var l2 = Update(typeof(LabelView));
                Assert.True(l2.Count == 1 && l2[0].Contains("constructor or field initializer changed", StringComparison.Ordinal) && l2[0].Contains("Ctrl+R", StringComparison.Ordinal),
                    string.Join("\n", l2));

                // Method-body-only edit: same shape -> no hint. Unknown (new) type -> baselined silently.
                HotReloadHints.Baseline(typeof(HotReloadTests));
                Assert.Equal(0, Update(typeof(HotReloadTests)).Count);
                Assert.Equal(0, Update(typeof(InspectorTests)).Count, "type without a baseline");

                // Main / Application.Run setup changed: this test executable's entry point stands in for an app's Program.
                var program = Assert.NotNull(Assembly.GetEntryAssembly()?.EntryPoint?.DeclaringType, "entry point type");
                var shape = HotReloadHints.Shape(program);
                Assert.NotNull(shape.SetupHash, "the entry point's type gets a setup hash");
                HotReloadHints.Baseline(program, shape with { SetupHash = "0" });
                var l3 = Update(program);
                Assert.True(l3.Count == 1 && l3[0].Contains("Main / Application.Run setup changed", StringComparison.Ordinal) && l3[0].Contains("Ctrl+R", StringComparison.Ordinal),
                    string.Join("\n", l3));

                // Compiler-generated closure classes gain fields when a lambda captures a new local: not user state, no hint.
                var closure = typeof(HotReloadTests).GetNestedTypes(BindingFlags.NonPublic).FirstOrDefault(n => n.Name.Contains('<'));
                if (closure is not null)
                {
                    HotReloadHints.Baseline(closure, HotReloadHints.Shape(closure) with { InstanceFields = [] });
                    Assert.Equal(0, Update(closure).Count, "closure " + closure.Name);
                }
                Assert.Null(HotReloadHints.Describe(typeof(CounterView), HotReloadHints.Shape(typeof(CounterView)), HotReloadHints.Shape(typeof(CounterView))));
            }
#else
            {
                // Release (every Native AOT publish): Gpx is compiled without the hint code; the handler still redraws and prints its
                // trace line, but never a hint.
                Assert.False(HotReload.HintsSupported, "Release build: no hint code");
                Assert.Equal(0, Update(typeof(CounterView), typeof(LabelView)).Count);
            }
#endif
        });
    });
}
