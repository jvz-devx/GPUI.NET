using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// R11 edge-case hunt: branches no test reached before (coverage at ea37824), driven with extreme sizes and every DPI.
static class HazardEdgeTests
{
    static readonly Rgba[] Palette = Enumerable.Range(1, 32).Select(i => new Rgba(i / 64f, 0.25f, 0.75f, 1)).ToArray();

    public static void Register(TestRegistry tests)
    {
        // LayoutEngine align-content for wrapped lines (End, Center, Between, Around, Evenly, Stretch were unreached).
        tests.Test("hazard/edge: wrapped flex lines honour align-content without overlap or leaving a container that fits them", () =>
            Prop.ForAll(g => (Width: g.Int(40, 600), Height: g.Int(0, 900), Align: g.Int(0, 6), Gap: g.Int(0, 12),
                Scale: g.Pick(1f, 1.25f, 1.5f, 2f, 3f), Items: g.List(1, 12, g => (W: g.Int(1, 400), H: g.Int(1, 140)))), input =>
            {
                var container = Ui.Div().Flex().FlexWrap().ItemsStart().GapY(input.Gap).W(input.Width).H(input.Height);
                container = input.Align switch
                {
                    0 => container.ContentStart(), 1 => container.ContentEnd(), 2 => container.ContentCenter(), 3 => container.ContentBetween(),
                    4 => container.ContentAround(), 5 => container.ContentEvenly(), _ => container.ContentStretch(),
                };
                for (int i = 0; i < input.Items.Count; i++) container = container.Child(Ui.Div().W(input.Items[i].W).H(input.Items[i].H).Bg(Palette[i]));
                // Overflowing lines may start above the container (Center, End), so it sits well inside a tall window.
                const float offset = 2000;
                using var test = TestAppContext.New(new Size(700, 4200), input.Scale);
                test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Child(container.Mt(Units.Px(offset)))));
                test.RunUntilParked();
                var quads = test.Scene()!.Quads.AsSpan().ToArray();
                var boxes = new List<Bounds>();
                for (int i = 0; i < input.Items.Count; i++)
                {
                    var q = quads.Single(quad => quad.Background.Color0 == Palette[i]).Bounds;
                    var b = new Bounds(q.Left / input.Scale, q.Top / input.Scale - offset, q.Width / input.Scale, q.Height / input.Scale);
                    Assert.True(float.IsFinite(b.Left) && float.IsFinite(b.Top) && float.IsFinite(b.Width) && float.IsFinite(b.Height), $"item {i} not finite: {b}");
                    boxes.Add(b);
                }
                // Lines: items sharing a top (ItemsStart), in order.
                var lines = boxes.GroupBy(b => MathF.Round(b.Top)).OrderBy(group => group.Key)
                    .Select(group => (Top: group.Min(b => b.Top), Bottom: group.Max(b => b.Bottom))).ToList();
                const float px = 1.01f; // device-pixel snapping at any scale stays within one logical pixel
                for (int i = 1; i < lines.Count; i++)
                    Assert.True(lines[i].Top >= lines[i - 1].Bottom - px, $"line {i} at {lines[i].Top} overlaps line {i - 1} ending at {lines[i - 1].Bottom}");
                float used = lines.Sum(line => line.Bottom - line.Top) + input.Gap * (lines.Count - 1);
                if (used <= input.Height - 2 * px)
                {
                    Assert.True(lines[0].Top >= -px && lines[^1].Bottom <= input.Height + px, $"lines {lines[0].Top}..{lines[^1].Bottom} leave a {input.Height} tall container that fits them");
                    if (input.Align == 1) Assert.True(MathF.Abs(lines[^1].Bottom - input.Height) <= px, $"End: last line ends at {lines[^1].Bottom}, not {input.Height}");
                    float above = lines[0].Top, below = input.Height - lines[^1].Bottom;
                    if (input.Align is 2 or 4 or 5) Assert.True(MathF.Abs(above - below) <= 2 * px, $"align {input.Align}: {above} above vs {below} below");
                    if (input.Align is 0 or 6 || (input.Align == 3 && lines.Count > 1)) Assert.True(above <= px, $"align {input.Align}: first line at {above}");
                    if (input.Align == 3 && lines.Count > 1) Assert.True(below <= px, $"Between: last line ends {below} above the bottom");
                }
            }, cases: 150));
    }
}
