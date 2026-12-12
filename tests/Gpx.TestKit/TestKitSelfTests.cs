using System.Text;
using System.Text.Json;

namespace Gpx.Testing;

/// <summary>Self-tests of the shared runner: the --results file is strict JSON whatever a test name or error message
/// holds (RFC 8259: every control character escaped), and <see cref="TestFiles"/> explains a missing file. Registered by
/// Gpx.Testing.Tests.</summary>
public static class TestKitSelfTests
{
    static readonly string[] Nasty =
    [
        "tab\there", "nul\0here", "unit sep \u001f end", "all C0: " + new string(Enumerable.Range(0, 0x20).Select(i => (char)i).ToArray()),
        "cr\r\nlf", "quote \" and backslash \\ and slash /", "del \u007f, line sep \u2028, para sep \u2029",
        "emoji 👨‍👩‍👧 and é", "expected <a\t\"b\tc\"> but got <>",
    ];

    public static void Register(TestRegistry t) => t.Group("testkit", t =>
    {
        t.Test("async-void test cannot pass before a delayed assertion", () =>
        {
            var gate = new TaskCompletionSource();
            bool entered = false;
            Action callback = async () =>
            {
                entered = true;
                await gate.Task;
                Assert.Fail("delayed assertion");
            };
            Action body = callback + (() => { });
            using var output = new StringWriter();
            var previous = Console.Out;
            int exit;
            try
            {
                Console.SetOut(output);
                exit = TestRunner.Run("async-void probe", [], registry =>
                {
                    registry.Test("delayed assertion", body);
                    new WgpuPrerequisite(() => "v", "v").Test(registry, "wrapped assertion", body);
                });
            }
            finally { Console.SetOut(previous); }
            Assert.Equal(1, exit);
            Assert.True(output.ToString().Contains("async void is not supported", StringComparison.Ordinal), output.ToString());
            Assert.True(output.ToString().Contains("Complete async setup before the callback", StringComparison.Ordinal), output.ToString());
            Assert.True(output.ToString().Contains("FAIL wrapped assertion", StringComparison.Ordinal), output.ToString());
            Assert.False(entered);

            // The outer registered test is synchronous even when a property check is async void.
            Action<int> delayed = async _ => { entered = true; await gate.Task; Assert.Fail("late property"); };
            var error = Assert.Throws<AssertionException>(() => Prop.ForAll(_ => 1, delayed + (_ => { }), cases: 1));
            Assert.True(error.Message.Contains("async void is not supported", StringComparison.Ordinal));
            Assert.False(entered);
        });
        t.Test("Near rejects nonfinite operands and invalid tolerances", () =>
        {
            foreach (float invalid in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity })
            {
                Assert.Throws<AssertionException>(() => Assert.Near(42, invalid));
                Assert.Throws<AssertionException>(() => Assert.Near(invalid, 42));
                Assert.Throws<AssertionException>(() => Assert.Near(invalid, invalid));
                Assert.Throws<AssertionException>(() => Assert.Near(42, 42, invalid));
            }
            Assert.Throws<AssertionException>(() => Assert.Near(42, 42, -1));
            Assert.Throws<AssertionException>(() => Assert.Near(42, 43, 0.5f));
            Assert.Near(42, 42, 0);
            Assert.Near(42, 42.5f, 0.5f);
        });
        foreach (string[] invalid in new string[][] { ["--filter", "missing"], ["--only"], ["--bogus"], ["--results", "--list"], ["--filter", ""], ["--filter", "missing", "--list"] })
        {
            t.Test("invalid selection runs nothing: " + string.Join(" ", invalid.Select(arg => arg.Length == 0 ? "\"\"" : arg)), () =>
            {
                int executed = 0;
                using var diagnostic = new StringWriter();
                var previous = Console.Error;
                int code;
                try
                {
                    Console.SetError(diagnostic);
                    code = TestRunner.Run("fixture", invalid, fixture =>
                    {
                        fixture.Test("one", () => executed++);
                        fixture.Test("two", () => executed++);
                    });
                }
                finally { Console.SetError(previous); }
                Assert.NotEqual(0, code);
                Assert.Equal(0, executed);
                Assert.True(diagnostic.ToString().Contains(invalid[0]), diagnostic.ToString());
            });
        }
        t.Test("duplicate grouped IDs fail before selection or execution", () =>
        {
            using var diagnostic = new StringWriter();
            var previous = Console.Error;
            int executed = 0;
            int exit;
            try
            {
                Console.SetError(diagnostic);
                exit = TestRunner.Run("fixture", ["--filter", "unrelated"],
                    registry => registry.Group("group", group => group.Test("shared", () => executed++)),
                    registry => registry.Skip("group/shared", "unavailable"));
            }
            finally { Console.SetError(previous); }
            Assert.Equal(2, exit);
            Assert.Equal(0, executed);
            Assert.True(diagnostic.ToString().Contains("duplicate test id 'group/shared'", StringComparison.Ordinal), diagnostic.ToString());
        });
        t.Test("all selected tests skipped returns exit 4", () =>
        {
            using var output = new StringWriter();
            var previous = Console.Out;
            try
            {
                Assert.Equal(4, TestRunner.Run("skip probe", [], registry =>
                {
                    registry.Skip("registered skip", "unavailable");
                    registry.Test("runtime skip", () => throw new TestSkippedException("unavailable"));
                }));
            }
            finally { Console.SetOut(previous); }
        });
        t.Test("valid selection runs only the exact allowlisted id", () =>
        {
            var file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, "one\n");
                var ran = new List<string>();
                Assert.Equal(0, TestRunner.Run("fixture", ["--only", file], fixture =>
                {
                    fixture.Test("one", () => ran.Add("one"));
                    fixture.Test("one-more", () => ran.Add("one-more"));
                }));
                Assert.SequenceEqual(new[] { "one" }, ran);
            }
            finally { File.Delete(file); }
        });
        t.Test("--only allowlist: exact ids resolve; comments and blank lines are ignored", () =>
        {
            var set = TestRunner.ResolveAllowlist(["a/x", "a/xy", "b/z"], ["# approved for host run", "", "a/x", "b/z"], out var problems);
            Assert.NotNull(set, string.Join("; ", problems));
            Assert.SequenceEqual(new[] { "a/x", "b/z" }, set!.OrderBy(s => s, StringComparer.Ordinal), "exact ids only: 'a/x' does not pull in 'a/xy'");
        });
        t.Test("--only allowlist fails closed on an absent id, an ambiguous id, a duplicate line or an empty list", () =>
        {
            Assert.Null(TestRunner.ResolveAllowlist(["a/x"], ["a/x", "a/missing"], out var p1), "absent id");
            Assert.True(p1.Single().Contains("no test has the exact id 'a/missing'"), p1.Single());
            Assert.Null(TestRunner.ResolveAllowlist(["a/x", "a/x"], ["a/x"], out var p2), "ambiguous id");
            Assert.True(p2.Single().Contains("ambiguous"), p2.Single());
            Assert.Null(TestRunner.ResolveAllowlist(["a/x"], ["a/x", "a/x"], out var p3), "duplicate line");
            Assert.Null(TestRunner.ResolveAllowlist(["a/x"], ["# nothing"], out var p4), "empty list");
            Assert.Null(TestRunner.ResolveAllowlist(["a/x"], ["a/"], out _), "a group prefix is not an id");
        });
        t.Test("results JSON: control characters (tab, NUL, U+001F, all of C0) are escaped and round-trip through a strict parser", () =>
        {
            foreach (var s in Nasty)
            {
                var lit = TestRunner.JsonString(s);
                foreach (char c in lit)
                    Assert.False(c < 0x20 || c == '\u007f' || c == '\u2028' || c == '\u2029', $"raw U+{(int)c:X4} in {lit}");
                using var doc = JsonDocument.Parse(lit);
                Assert.Equal(s, doc.RootElement.GetString(), "round trip");
            }
            Assert.Equal("\"a\\tb\\u0000c\\u001fd\"", TestRunner.JsonString("a\tb\0c\u001fd"), "short form for tab, \\u00XX for the others");
        });
        t.Test("results JSON: a lone surrogate becomes U+FFFD (UTF-8 has no encoding for it)", () =>
        {
            using var doc = JsonDocument.Parse(TestRunner.JsonString("x\ud800y\udc00"));
            Assert.Equal("x\ufffdy\ufffd", doc.RootElement.GetString());
        });
        t.Test("results JSON: a whole results file with failing entries parses strictly (UTF-8 bytes, no trailing commas or comments)", () =>
        {
            var sb = new StringBuilder("[");
            for (int i = 0; i < Nasty.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(TestRunner.ResultJson("group/" + Nasty[i], i % 3 == 0 ? "fail" : i % 3 == 1 ? "skip" : "pass", 1234.5678 + i, i % 3 == 2 ? null : Nasty[i]));
            }
            sb.Append(']');
            var bytes = new UTF8Encoding(false, true).GetBytes(sb.ToString());
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
            var items = doc.RootElement.EnumerateArray().ToList();
            Assert.Equal(Nasty.Length, items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                Assert.Equal("group/" + Nasty[i], items[i].GetProperty("name").GetString());
                Assert.True(Math.Abs(1234.5678 + i - items[i].GetProperty("ms").GetDouble()) < 0.006, "ms with a '.' decimal point: " + items[i].GetProperty("ms").GetRawText());
                if (i % 3 == 2) Assert.False(items[i].TryGetProperty("error", out _), "no error on a pass");
                else Assert.Equal(Nasty[i], items[i].GetProperty("error").GetString());
            }
        });
        t.Test("TestFiles.Find names both places when a committed file is neither copied nor in the checkout", () =>
        {
            var ex = Assert.Throws<FileNotFoundException>(() => TestFiles.Find("tests/fixtures/does-not-exist-" + Guid.NewGuid().ToString("N") + ".json"));
            Assert.True(ex.Message.Contains(TestFiles.OutputFolder, StringComparison.Ordinal) && ex.Message.Contains("does-not-exist", StringComparison.Ordinal), ex.Message);
        });
        t.Test("prop: the same base seed generates the same inputs, a different seed different ones", () =>
        {
            List<string> Draw(ulong seed)
            {
                var seen = new List<string>();
                Prop.ForAll(g => $"{g.Int(-5, 5)}|{g.Float(-1, 1)}|{g.String(0, 6)}", seen.Add, cases: 50, seed: seed);
                return seen;
            }
            Assert.SequenceEqual(Draw(7), Draw(7));
            Assert.False(Draw(7).SequenceEqual(Draw(8)), "seeds 7 and 8 drew identical inputs");
        });
        t.Test("prop: ints and floats stay in range and reach both edges; strings respect length and never split a surrogate pair", () =>
        {
            bool intMin = false, intMax = false, floatMin = false, floatMax = false;
            Prop.ForAll(g => (g.Int(-3, 9), g.Float(0.5f, 2f), g.String(1, 4)), x =>
            {
                Assert.True(x.Item1 is >= -3 and <= 9, $"int {x.Item1} out of range");
                Assert.True(x.Item2 is >= 0.5f and <= 2f, $"float {x.Item2} out of range");
                Assert.True(x.Item3.Length is >= 1 and <= 4, $"string length {x.Item3.Length}");
                for (int i = 0; i < x.Item3.Length; i++)
                    if (char.IsHighSurrogate(x.Item3[i])) { Assert.True(i + 1 < x.Item3.Length && char.IsLowSurrogate(x.Item3[i + 1]), "split pair"); i++; }
                    else Assert.False(char.IsLowSurrogate(x.Item3[i]), "lone low surrogate");
                intMin |= x.Item1 == -3; intMax |= x.Item1 == 9; floatMin |= x.Item2 == 0.5f; floatMax |= x.Item2 == 2f;
            }, cases: 400);
            Assert.True(intMin && intMax && floatMin && floatMax, "edges not reached");
        });
        t.Test("prop: a failure names the case seed and the input, and that seed alone replays the same input", () =>
        {
            var ex = Assert.Throws<AssertionException>(() => Prop.ForAll(g => g.Int(0, 1000), v => Assert.True(v < 900, "too big"), seed: 42));
            Assert.True(ex.Message.Contains("GPX_PROP_SEED=0x", StringComparison.Ordinal) && ex.Message.Contains("too big", StringComparison.Ordinal), ex.Message);
            int at = ex.Message.IndexOf("GPX_PROP_SEED=0x", StringComparison.Ordinal) + "GPX_PROP_SEED=0x".Length;
            ulong caseSeed = ulong.Parse(ex.Message.AsSpan(at, 16), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
            int input = int.Parse(ex.Message.AsSpan(ex.Message.IndexOf("input <", StringComparison.Ordinal) + 7).ToString().Split('>')[0], System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(input, new Gen(caseSeed).Int(0, 1000), "replayed input");
        });
        AllocSelfTests.Register(t);
    });
}
