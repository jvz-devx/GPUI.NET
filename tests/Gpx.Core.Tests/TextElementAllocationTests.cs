using System.Globalization;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class TextElementAllocationTests
{
    static readonly string[] Labels = Enumerable.Range(0, 400).Select(i => "label " + i).ToArray();

    public static void Register(TestRegistry tests) => tests.Group("text element allocations", group =>
    {
        group.Test("equal refinements of one style share an immutable result", () =>
        {
            var root = new TextStyle();
            var first = root.Refine(new TextStyleRefinement { FontSize = Length.Px(9) });
            var second = root.Refine(new TextStyleRefinement { FontSize = Length.Px(9) });
            Assert.True(ReferenceEquals(first, second), "equal refinements reuse the refined style");
            Assert.Equal(root with { FontSize = Length.Px(9) }, first);

            var refinement = new TextStyleRefinement { FontSize = Length.Px(9) };
            Assert.True(ReferenceEquals(first, root.Refine(refinement)));
            refinement.Color = Rgba.White;
            Assert.Equal(root with { FontSize = Length.Px(9), Color = Rgba.White }, root.Refine(refinement));

            var other = new TextStyle { FontFamily = "Other" };
            Assert.Equal(other with { FontSize = Length.Px(9) }, other.Refine(new TextStyleRefinement { FontSize = Length.Px(9) }));
            for (int size = 1; size <= 1000; size++)
                Assert.Equal(root with { FontSize = Length.Px(size), LineClamp = size % 3 },
                    root.Refine(new TextStyleRefinement { FontSize = Length.Px(size), LineClamp = size % 3 }));

            TextStyle? fromThread = null;
            var thread = new Thread(() => fromThread = root.Refine(new TextStyleRefinement { FontSize = Length.Px(9) }));
            thread.Start(); thread.Join();
            Assert.Equal(first, fromThread);
        });

        group.Test("min-content width walks the same grapheme clusters as ParseCombiningCharacters", () =>
        {
            string[] samples =
            [
                "", "a", "e\u0301 \u0301x", "family \U0001F468\u200D\U0001F469\u200D\U0001F467 end", "\U0001F1F3\U0001F1F1\U0001F1E7\U0001F1EA",
                "line\r\nbreak", "\uD55C\uAD6D\uC5B4 \u4E2D\u6587\u5B57", "well-known x\u200Dy  ",
                string.Concat(Enumerable.Repeat("ab\u0301 c- \u4E00", 80)),
            ];
            foreach (var sample in samples.Append("lone \uD800 surrogates \uDC00"))
            {
                var offsets = new List<int>();
                for (int index = 0; index < sample.Length; index += StringInfo.GetNextTextElementLength(sample.AsSpan(index))) offsets.Add(index);
                Assert.SequenceEqual(StringInfo.ParseCombiningCharacters(sample), offsets);
            }
            // The headless shaper cannot shape an unpaired high surrogate, so widths are compared on the other samples.
            var text = new TextSystem(new HeadlessTextSystem());
            foreach (var sample in samples)
            {
                var line = text.ShapeLine(sample, 16, [new TextRun(sample.Length, new Font(Font.SystemUi), Rgba.Black)]);
                Assert.Equal(ReferenceMinContentWidth(sample, line), LineWrapper.MinContentWidth(sample, line));
            }
        });

        group.Test("truncation that fits keeps the caller's runs", () =>
        {
            var text = new TextSystem(new HeadlessTextSystem());
            const string value = "short label";
            TextRun[] runs = [new(5, new Font(Font.SystemUi), Rgba.Black), new(value.Length - 5, new Font(Font.SystemUi), Rgba.White)];
            foreach (var side in new[] { TruncateSide.End, TruncateSide.Start, TruncateSide.Middle })
            {
                var (fitText, fitRuns) = text.TruncateIfWider(value, 16, runs, 1000, "…", side);
                Assert.Equal(value, fitText);
                Assert.True(fitRuns is null, "a fitting line returns no runs");
                var (publicText, publicRuns) = text.TruncateLine(value, 16, runs, 1000, "…", side);
                Assert.Equal(value, publicText);
                Assert.SequenceEqual(runs, publicRuns);

                var (cutText, cutRuns) = text.TruncateIfWider(value, 16, runs, 40, "…", side);
                var (expectedText, expectedRuns) = text.TruncateLine(value, 16, runs, 40, "…", side);
                Assert.Equal(expectedText, cutText);
                Assert.SequenceEqual(expectedRuns, cutRuns!);
                Assert.True(cutText.Contains('…'), $"{side} truncation adds the ellipsis");
            }
            var (endText, endRuns) = text.TruncateLine(value, 16, runs, 40, "…");
            var (sideText, sideRuns) = text.TruncateLine(value, 16, runs, 40, "…", TruncateSide.End);
            Assert.Equal(sideText, endText, "End overloads agree");
            Assert.SequenceEqual(sideRuns, endRuns);
        });

        group.Test("inspected text leaves get private layout styles", () =>
        {
            using var cx = TestAppContext.New(new Size(400, 300));
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexCol().Child("first").Child("second")));
            var inspector = new RecordingInspector(true);
            handle.Window.Inspector = inspector;
            cx.Draw(handle.Window);
            var leaves = inspector.Frames[^1].Nodes.Where(node => node.ElementType == nameof(StyledText)).ToArray();
            Assert.Equal(2, leaves.Length);
            Assert.False(ReferenceEquals(leaves[0].LayoutStyle, leaves[1].LayoutStyle), "each inspected leaf has its own style");
            Assert.Equal(Length.Auto, leaves[0].LayoutStyle!.Width);
            handle.Window.Inspector = null;
        });

        group.Test("plain text stays within its full and paint-only frame allocation budgets", () =>
        {
            var small = Measure(100);
            var large = Measure(300);
            double fullPerText = (large.Full - small.Full) / 200.0, paintPerText = (large.Paint - small.Paint) / 200.0;
            Console.WriteLine($"text element allocations: full {fullPerText:F0} B/text, paint-only {paintPerText:F1} B/text " +
                $"(100 texts: {small.Full} / {small.Paint} B/frame; 300 texts: {large.Full} / {large.Paint} B/frame)");
            // .NET 11 Linux x64: 396 B per new text element and no per-text allocation on repaint.
            Assert.True(fullPerText <= 512, $"a full frame allocated {fullPerText:F0} B per plain text");
            Assert.True(paintPerText <= 32, $"a paint-only frame allocated {paintPerText:F1} B per plain text");
        });
    });

    static (long Full, long Paint) Measure(int count)
    {
        using var cx = TestAppContext.New(new Size(4000, 4000));
        var handle = cx.OpenWindow(() => new FnView((_, _, _) =>
        {
            var root = Ui.Div().Flex().FlexWrap().SizeFull().TextSize(Length.Px(9));
            for (int index = 0; index < count; index++) root.Child(Labels[index]);
            return root;
        }));
        var window = handle.Window;
        long PerFrame(Action frame, bool paintOnly)
        {
            const int frames = 20;
            for (int warmup = 0; warmup < frames; warmup++) { cx.Update(_ => frame()); cx.RunUntilParked(); }
            long start = 0, paints = 0;
            long bytes = Alloc.Measure(() =>
            {
                for (int index = 0; index < frames; index++) { cx.Update(_ => frame()); cx.RunUntilParked(); }
            }, setup: () => { start = window.FrameCount; paints = window.Diagnostics.PaintOnlyFrames; });
            Assert.Equal((long)frames, window.FrameCount - start);
            Assert.Equal(paintOnly ? frames : 0L, window.Diagnostics.PaintOnlyFrames - paints);
            return bytes / frames;
        }
        // Headless reuses its scene until a reader asks for it. Measure the actual warmed frames.
        return (PerFrame(window.Refresh, false), PerFrame(window.RefreshPaint, true));
    }

    // LineWrapper.MinContentWidth before it stopped allocating cluster offsets (measuring logical advances, as it does now), with
    // the UAX #14 break opportunities it uses today.
    static float ReferenceMinContentWidth(string text, ShapedLine shaped)
    {
        if (text.Length == 0) return 0;
        var starts = StringInfo.ParseCombiningCharacters(text);
        var breaks = new byte[text.Length];
        LineBreaker.Opportunities(text, breaks);
        int cluster = 0;
        float best = 0, segStartX = 0, lastNonSpaceRight = 0, right = 0, advance = 0;
        for (int ci = 0; ci < starts.Length; ci++)
        {
            int idx = starts[ci];
            int next = ci + 1 < starts.Length ? starts[ci + 1] : text.Length;
            if (ci > 0 && breaks[idx] != LineBreaker.None)
            {
                best = MathF.Max(best, lastNonSpaceRight - segStartX);
                segStartX = right;
                lastNonSpaceRight = segStartX;
            }
            right = shaped.LogicalAdvance(next, ref cluster, ref advance);
            if (!LineWrapper.Hangs(text, idx)) lastNonSpaceRight = right;
        }
        return MathF.Max(best, lastNonSpaceRight - segStartX);
    }
}
