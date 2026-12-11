using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Mutation testing (R11) found ListState's splice, reset, remeasure and scroll bookkeeping reached through rendered frames only,
// where most of it never changes a pixel. This property runs random operation sequences against a model of the documented rules:
// heights and their running sum, the logical scroll top, tail following, the pending reveal and one invalidation per change.
static class ListStateProperties
{
    readonly record struct Step(int Kind, int A, int B, int C, float F, ulong Seed);

    sealed class Model(bool bottom)
    {
        public readonly List<float?> Heights = [];
        public double Sum;
        public int Measured;
        public ListOffset Top;
        public bool FollowTail;
        public int? Reveal;
        public float Width = -1;
        public ulong Version;

        public void Forget(int start, int end)
        {
            for (int i = start; i < end; i++)
                if (Heights[i] is { } h) { Heights[i] = null; Sum -= h; Measured--; }
            if (Measured == 0) Sum = 0;
        }

        public float Estimate() => Measured == 0 ? 24 : (float)(Sum / Measured);
        float RowHeight(int i, float est) => Heights[i] ?? est;

        public void Reset(int count)
        {
            Heights.Clear();
            for (int i = 0; i < count; i++) Heights.Add(null);
            Sum = 0; Measured = 0;
            Top = default; FollowTail = bottom; Reveal = null;
            Version++;
        }

        public void Splice(int start, int removed, int inserted)
        {
            int count = Heights.Count;
            Forget(start, start + removed);
            Heights.RemoveRange(start, removed);
            Heights.InsertRange(start, Enumerable.Repeat<float?>(null, inserted));
            int top = Top.ItemIndex;
            if (top >= start + removed && top < count) Top = Top with { ItemIndex = top + inserted - removed };
            else if (top >= start) Top = new ListOffset(Math.Min(start, Math.Max(0, Heights.Count - 1)), 0);
            Version++;
        }

        public void ScrollBy(float dy)
        {
            if (Heights.Count == 0 || dy == 0 || !float.IsFinite(dy)) return;
            float est = Estimate();
            int ix = Top.ItemIndex;
            float off = MathF.Min(Top.OffsetInItem + dy, float.MaxValue);
            while (off < 0 && ix > 0) { ix--; off += RowHeight(ix, est); }
            if (off < 0) off = 0;
            while (ix < Heights.Count - 1 && off >= RowHeight(ix, est)) { off -= RowHeight(ix, est); ix++; }
            Top = new ListOffset(ix, off);
            if (dy < 0) FollowTail = false;
            Reveal = null;
            Version++;
        }

        public void SetHeight(int ix, float h)
        {
            if (Heights[ix] is { } previous) Sum -= previous; else Measured++;
            Heights[ix] = h;
            Sum += h;
        }
    }

    // Heights far apart in magnitude, so the double running sum is inexact and only the reset at zero measured rows clears it.
    static readonly float[] HeightPicks = [1e12f, 3e-6f, 7.25f, 0.1f, 24f, 1f];

    static Step NextStep(Gen g) => new(g.Int(0, 10), g.Int(-2, 14), g.Int(-2, 14), g.Int(-1, 4),
        g.Pick(0f, 5f, -5f, 30f, -30f, 1e13f, -1e13f, 0.05f, -0.05f, -0.5f, float.NaN, float.PositiveInfinity), g.NextULong());

    static void Check(ListState s, Model m, int step)
    {
        string at = $"step {step}";
        Assert.Equal(m.Heights.Count, s.ItemCount, at + " item count");
        Assert.Equal(m.Measured, s.MeasuredCount, at + " measured count");
        Assert.Equal(m.Estimate(), s.Estimate(), at + " estimate");
        for (int i = 0; i < m.Heights.Count; i++) Assert.Equal(m.Heights[i], s.HeightOf(i), $"{at} height {i}");
        Assert.Equal(m.Top, s.LogicalScrollTop, at + " scroll top");
        Assert.Equal(m.FollowTail, s.IsFollowingTail, at + " following the tail");
        Assert.Equal(m.Version, s.PaintInput.Version, at + " invalidations");
    }

    public static void Register(TestRegistry t)
    {
        t.Test("regress/list state: splice, reset, remeasure, scroll and measured heights follow a model of the documented rules", () =>
            Prop.ForAll(g => (Count: g.Int(-1, 10), Bottom: g.Bool(), Overdraw: g.Pick(0f, 12.5f), Steps: g.List(1, 40, NextStep)), x =>
            {
                var alignment = x.Bottom ? ListAlignment.Bottom : ListAlignment.Top;
                var s = new ListState(x.Count, alignment, x.Overdraw);
                var m = new Model(x.Bottom) { FollowTail = x.Bottom };
                for (int i = 0; i < Math.Max(0, x.Count); i++) m.Heights.Add(null);
                Assert.Equal((alignment, x.Overdraw), (s.Alignment, s.Overdraw), "constructor");
                Check(s, m, -1);
                for (int i = 0; i < x.Steps.Count; i++)
                {
                    var st = x.Steps[i];
                    int n = m.Heights.Count;
                    switch (st.Kind)
                    {
                        case 0: s.Reset(st.A); m.Reset(Math.Max(0, st.A)); break;
                        case 1:
                        {
                            // Arguments around the valid range, so every check fails now and then; every third splice ends at the top item.
                            int removed = Math.Clamp(st.B, -1, n + 1), inserted = st.C;
                            int start = st.Seed % 3 == 0 ? m.Top.ItemIndex - Math.Max(0, removed) : Math.Clamp(st.A, -1, n + 1);
                            if (start < 0 || removed < 0 || inserted < 0 || start + removed > n)
                            {
                                var e = Assert.Throws<ArgumentOutOfRangeException>(() => s.Splice(start, removed, inserted));
                                Assert.True(e.Message.Contains($"ListState.Splice({start}, {removed}, {inserted})"), e.Message);
                            }
                            else { s.Splice(start, removed, inserted); m.Splice(start, removed, inserted); }
                            break;
                        }
                        case 2: s.Remeasure(); m.Forget(0, n); m.Version++; break;
                        case 3:
                            s.RemeasureItems(new ItemRange(st.A, st.B));
                            m.Forget(Math.Max(0, st.A), Math.Min(st.B, n)); m.Version++;
                            break;
                        case 4:
                        {
                            float offset = float.IsFinite(st.F) ? st.F : 3;
                            s.ScrollTo(new ListOffset(st.A, offset));
                            m.Top = new ListOffset(Math.Clamp(st.A, 0, Math.Max(0, n - 1)), MathF.Max(0, offset));
                            m.FollowTail = false; m.Reveal = null; m.Version++;
                            break;
                        }
                        case 5:
                            s.ScrollToRevealItem(st.A);
                            m.Reveal = Math.Clamp(st.A, 0, Math.Max(0, n - 1)); m.Version++;
                            break;
                        case 6: s.ScrollBy(st.F); m.ScrollBy(st.F); break;
                        case 7 or 8 when n > 0:
                        {
                            float h = HeightPicks[(int)(st.Seed % (ulong)HeightPicks.Length)];
                            s.SetHeight(Math.Abs(st.A) % n, h); m.SetHeight(Math.Abs(st.A) % n, h);
                            break;
                        }
                        case 9:
                        {
                            float w = st.C switch { -1 => -1, 0 => 0, 1 => 1, _ => 200 };
                            s.SetWidth(w);
                            if (w != m.Width) { m.Width = w; m.Forget(0, n); }
                            break;
                        }
                        case 10:
                            Assert.Equal(m.Reveal, s.TakeReveal(), $"step {i} reveal");
                            m.Reveal = null;
                            break;
                    }
                    Check(s, m, i);
                }
                Assert.Equal(m.Reveal, s.TakeReveal(), "final reveal");
                Assert.Null(s.TakeReveal(), "a reveal is taken once");
            }, cases: 400));

        t.Test("regress/list layout: items stack from the scroll position the documented rules give, and the visible range, top and tail follow it", () =>
            Prop.ForAll(g => (Bottom: g.Bool(), Overdraw: g.Pick(0, 15, 60), Pad: g.Pick(0, 3), Border: g.Pick(0, 2), Heights: g.List(0, 12, g2 => g2.Int(1, 60)),
                Steps: g.List(1, 14, g2 => (Kind: g2.Int(0, 6), A: g2.Int(-1, 14), B: g2.Int(0, 4), Seed: g2.NextULong()))), x =>
            {
                var heights = x.Heights.ToList();
                var alignment = x.Bottom ? ListAlignment.Bottom : ListAlignment.Top;
                var state = new ListState(heights.Count, alignment, x.Overdraw);
                // Padding and border on every side inset the items: the viewport is the list's height less both insets.
                int inset = x.Pad + x.Border, viewport = 100;
                ListElement Styled(ListElement list)
                {
                    var st = list.Style;
                    (st.PaddingTop, st.PaddingRight, st.PaddingBottom, st.PaddingLeft) = (x.Pad, x.Pad, x.Pad, x.Pad);
                    (st.BorderTop, st.BorderRight, st.BorderBottom, st.BorderLeft) = (x.Border, x.Border, x.Border, x.Border);
                    return list;
                }
                var (cx, handle) = H.Window((_, _, _) => Ui.Div().W(Units.Px(200)).H(Units.Px(viewport + 2 * inset)).Child(
                    Styled(Ui.List(state, (ix, _, _) => Ui.Div().W(Units.Px(200 - 2 * inset)).H(Units.Px(heights[ix]))).SizeFull())), 200, 300);
                using var _c = cx;
                cx.RunUntilParked();
                int? reveal = null;
                for (int i = 0; i < x.Steps.Count; i++)
                {
                    var (kind, a, b, seed) = x.Steps[i];
                    var g = new Gen(seed);
                    int n = heights.Count;
                    switch (kind)
                    {
                        case 0: state.ScrollTo(new ListOffset(a, g.Pick(0, 5, 30, 500))); reveal = null; break;
                        case 1: state.ScrollToRevealItem(a); reveal = Math.Clamp(a, 0, Math.Max(0, n - 1)); break;
                        case 2:
                        {
                            int start = g.Int(0, n), removed = g.Int(0, n - start);
                            heights.RemoveRange(start, removed);
                            heights.InsertRange(start, Enumerable.Range(0, b).Select(_ => g.Int(1, 60)));
                            state.Splice(start, removed, b);
                            break;
                        }
                        case 3: heights.AddRange(Enumerable.Range(0, b + 1).Select(_ => g.Int(1, 60))); state.Splice(n, 0, b + 1); break;
                        case 4:
                            heights = Enumerable.Range(0, Math.Max(0, a)).Select(_ => g.Int(1, 60)).ToList();
                            state.Reset(heights.Count); reveal = null;
                            break;
                        case 5:
                            for (int k = 0; k < n; k++) if (g.Chance(0.3)) heights[k] = g.Int(1, 60);
                            state.Remeasure();
                            break;
                        case 6: viewport = g.Pick(0, 1, 40, 100, 175); break;
                    }
                    // What the frame starts from: the logical top, tail following and a pending reveal.
                    var top = state.Top;
                    bool follow = state.FollowTail;
                    cx.Update(app => handle.RootView.Update(app, (_, c) => c.Notify()));
                    cx.RunUntilParked();
                    n = heights.Count;
                    string at = $"step {i} ({kind}, {a}, {b}) heights [{string.Join(",", heights)}] viewport {viewport}";
                    if (n == 0 || viewport == 0)
                    {
                        Assert.Equal(default(ItemRange), state.VisibleRange, at + " visible range");
                        Assert.Equal(0, state.ItemBounds.Count, at + " no item bounds");
                        Assert.Equal((top, follow), (state.Top, state.FollowTail), at + " top and tail unchanged");
                        continue;
                    }
                    var p = new int[n + 1];
                    for (int k = 0; k < n; k++) p[k + 1] = p[k] + heights[k];
                    int total = p[n];
                    // The content offset S: item k's top sits at P[k] - S.
                    int ti = Math.Clamp(top.ItemIndex, 0, n - 1);
                    float cur = p[ti] + top.OffsetInItem, wanted;
                    if (reveal is { } r0)
                    {
                        int r = Math.Min(r0, n - 1);
                        wanted = r <= ti ? p[r] : p[r + 1] > cur + viewport ? p[r + 1] - viewport : cur;
                    }
                    else wanted = follow ? total - viewport : cur;
                    float scroll = MathF.Max(0, MathF.Min(wanted, total - viewport));
                    if (x.Bottom && total < viewport) scroll = total - viewport;
                    var keys = state.ItemBounds.Keys.OrderBy(k => k).ToList();
                    Assert.True(keys.Count > 0 && keys[^1] - keys[0] == keys.Count - 1, $"{at}: rendered items [{string.Join(",", keys)}] are one run");
                    foreach (int k in keys)
                        Assert.Equal(new Bounds(inset, inset + p[k] - scroll, 200 - 2 * inset, heights[k]), state.ItemBounds[k], $"{at}: item {k} of {n} at scroll {scroll}");
                    var visible = Enumerable.Range(0, n).Where(k => p[k + 1] - scroll > 0 && p[k] - scroll < viewport).ToList();
                    Assert.True(visible.All(keys.Contains), $"{at}: visible items rendered");
                    Assert.Equal(new ItemRange(visible[0], visible[^1] + 1), state.VisibleRange, at + " visible range");
                    int first = Enumerable.Range(0, n).First(k => p[k + 1] - scroll > 0);
                    Assert.Equal(new ListOffset(first, MathF.Max(0, scroll - p[first])), state.Top, at + " logical top");
                    Assert.Equal(x.Bottom && total - scroll <= viewport + 0.5f || follow && reveal is null, state.FollowTail, at + " following the tail");
                    Assert.Null(state.TakeReveal(), at + " the reveal was taken");
                    reveal = null;
                }
            }, cases: 150));

        // Splice did not touch a pending reveal, so the next frame rendered and measured an item past the end and threw.
        t.Test("regress/list layout: a reveal left past the end by a splice reveals the last item", () =>
        {
            var state = new ListState(10);
            var (cx, _) = H.Window((_, _, _) => Ui.Div().W(Units.Px(200)).H(Units.Px(100)).Child(
                Ui.List(state, (_, _, _) => Ui.Div().W(Units.Px(200)).H(Units.Px(20))).SizeFull()), 200, 200);
            using var _c = cx;
            cx.RunUntilParked();
            state.ScrollToRevealItem(9);
            state.Splice(3, 7, 0);
            cx.RunUntilParked();
            Assert.Equal(new ItemRange(0, 3), state.VisibleRange);
            Assert.Equal(new Bounds(0, 40, 200, 20), state.BoundsForItem(2));
            Assert.Equal(new ListOffset(0, 0), state.LogicalScrollTop);
        });

        t.Test("regress/list wheel: a line wheel scrolls by lines times the line height, a pixel wheel by pixels, and an item that stops the wheel keeps the list still", () =>
        {
            var state = new ListState(20);
            bool stop = false;
            var (cx, handle) = H.Window((_, _, _) => Ui.Div().W(Units.Px(200)).H(Units.Px(100)).Child(
                Ui.List(state, (ix, _, _) => Ui.Div().Id($"row{ix}").W(Units.Px(200)).H(Units.Px(20))
                    .OnScrollWheel((_, _, app) => { if (stop) app.StopPropagation(); })).SizeFull()), 200, 200);
            using var _c = cx;
            cx.RunUntilParked();
            var expected = new ListState(20);
            for (int i = 0; i < 20; i++) expected.SetHeight(i, 20);
            cx.SimulateScroll(new Point(50, 50), new Point(0, -30));
            cx.RunUntilParked();
            expected.ScrollBy(30);
            Assert.Equal(new ListOffset(1, 10), state.LogicalScrollTop, "30 px");
            cx.PlatformWindow(handle.Window).SimulateInput(new ScrollWheelEvent(new Point(50, 50), new ScrollDelta(new Point(0, -2), false), default));
            cx.RunUntilParked();
            expected.ScrollBy(2 * handle.Window.LineHeight);
            Assert.Equal(expected.LogicalScrollTop, state.LogicalScrollTop, $"two lines of {handle.Window.LineHeight} px");
            stop = true;
            cx.SimulateScroll(new Point(50, 50), new Point(0, -30));
            cx.RunUntilParked();
            Assert.Equal(expected.LogicalScrollTop, state.LogicalScrollTop, "an item stopped the wheel");
        });

        t.Test("regress/list state: ItemRange counts, contains and enumerates its half-open span", () =>
            Prop.ForAll(g => (Start: g.Int(-3, 6), End: g.Int(-3, 6)), x =>
            {
                var r = new ItemRange(x.Start, x.End);
                var want = Enumerable.Range(x.Start, Math.Max(0, x.End - x.Start)).ToList();
                Assert.Equal(want.Count, r.Count, $"{r} count");
                Assert.SequenceEqual(want, r.ToList(), $"{r} items");
                Assert.SequenceEqual(want.Cast<object>().ToList(), ((System.Collections.IEnumerable)r).Cast<object>().ToList(), $"{r} untyped items");
                for (int i = -4; i <= 7; i++) Assert.Equal(want.Contains(i), r.Contains(i), $"{r} contains {i}");
            }));

        t.Test("regress/list element: ElementId is the id given with Id, and none without it", () =>
        {
            Assert.Null(Ui.List(new ListState(1), (_, _, _) => Ui.Div()).ElementId, "no id");
            Assert.Equal((ElementId?)"feed", Ui.List(new ListState(1), (_, _, _) => Ui.Div()).Id("feed").ElementId);
        });

        t.Test("regress/uniform list handle: LogicalScrollTop is the first row the offset reaches, and a strict scroll is deferred as strict", () =>
        {
            var h = new UniformListScrollHandle();
            Assert.Equal(0, h.LogicalScrollTop, "no row height yet");
            h.Offset = new Point(0, -95);
            Assert.Equal(0, h.LogicalScrollTop, "still no row height");
            h.ItemHeight = 20;
            Assert.Equal(4, h.LogicalScrollTop, "95 px down at 20 px a row");
            h.Offset = new Point(0, -100);
            Assert.Equal(5, h.LogicalScrollTop, "exactly on a row edge");
            h.ItemHeight = 0.5f;
            Assert.Equal(200, h.LogicalScrollTop, "rows shorter than a pixel");
            h.Offset = new Point(0, 0);
            Assert.Equal(0, h.LogicalScrollTop, "at the top");
            h.ScrollToItemStrict(7, ScrollStrategy.Center);
            Assert.Equal(((int, ScrollStrategy, bool)?)(7, ScrollStrategy.Center, true), h.Deferred);
            h.ScrollToItem(3);
            Assert.Equal(((int, ScrollStrategy, bool)?)(3, ScrollStrategy.Top, false), h.Deferred);
        });

        t.Test("regress/uniform list: padding and border inset the rows, the measured row sets the row height, and a deferred scroll lands where its strategy puts it", () =>
            Prop.ForAll(g => (Count: g.Int(0, 30), RowH: g.Pick(0f, 1f, 4f, 7f, 20f), Measure: g.Pick<int?>(null, -2, 0, 3, 50), Empty: g.Chance(0.1),
                Pad: new[] { g.Pick(0, 3, 10), g.Pick(0, 3, 10), g.Pick(0, 3, 10), g.Pick(0, 3, 10) }, Border: new[] { g.Pick(0, 2), g.Pick(0, 2), g.Pick(0, 2), g.Pick(0, 2) },
                H: g.Pick(40f, 95f, 200f), Start: g.Int(0, 400), Align: g.Int(0, 2), Ix: g.Int(-1, 32), Grow: g.Pick(0, 0, 3, 8), Wide: g.Chance(0.3), StartX: g.Int(0, 120),
                Strategy: g.Pick(ScrollStrategy.Top, ScrollStrategy.Center, ScrollStrategy.Bottom, ScrollStrategy.Nearest), Strict: g.Bool()), x =>
            {
                // Rows differ in height by index, so the row that is measured shows in the row height. Whole pixels: layout rounds sizes.
                float RowH(int i) => x.RowH == 0 ? 0 : x.RowH + i % 3;
                // Each row's width tells its quad apart; wide rows are wider than the list and scroll sideways.
                float RowW(int i) => (x.Wide ? 150 : 50) + i;
                int count = x.Count, listed = -1;
                var handle = new UniformListScrollHandle();
                using var cx = TestAppContext.New(new Size(100, x.H));
                cx.OpenWindow(() => new FnView((_, _, _) =>
                {
                    var list = Ui.UniformList("rows", count, (r, _, _) => x.Empty ? Enumerable.Empty<IIntoElement>()
                        : r.Select(i => (IIntoElement)Ui.Div().W(RowW(i)).H(RowH(i)).Bg(Rgba.FromRgb(0xff0000)))).WithWidthFromItem(x.Measure).TrackScroll(handle).W(100).H(x.H);
                    if (x.Wide) list = list.WithHorizontalSizingBehavior(ListHorizontalSizingBehavior.Unconstrained);
                    listed = list.ItemCount;
                    (list.Style.PaddingTop, list.Style.PaddingRight, list.Style.PaddingBottom, list.Style.PaddingLeft) = (x.Pad[0], x.Pad[1], x.Pad[2], x.Pad[3]);
                    (list.Style.BorderTop, list.Style.BorderRight, list.Style.BorderBottom, list.Style.BorderLeft) = (x.Border[0], x.Border[1], x.Border[2], x.Border[3]);
                    return list;
                }));
                cx.RunUntilParked();

                float top = x.Pad[0] + x.Border[0], right = x.Pad[1] + x.Border[1], bottom = x.Pad[2] + x.Border[2], left = x.Pad[3] + x.Border[3];
                float viewport = x.H - top - bottom, innerW = 100 - left - right;
                int Measured(int n) => Math.Min(Math.Max(0, x.Measure ?? 0), n - 1);
                float ItemH(int n) => n == 0 || x.Empty ? 0 : RowH(Measured(n));
                float ContentW(int n) => (x.Wide && n > 0 && !x.Empty ? MathF.Max(innerW, RowW(Measured(n))) : innerW) + left + right;
                float ContentH(int n) => ItemH(n) * n + top + bottom;
                void CheckContent(int n, string when)
                {
                    Assert.Equal(n, listed, $"ItemCount {when}");
                    Assert.Near(ItemH(n), handle.ItemHeight, msg: $"row height {when}");
                    Assert.Near(ContentW(n), handle.Base.ContentSize.Width, msg: $"content width {when}: the rows plus the side insets");
                    Assert.Near(ContentH(n), handle.Base.ContentSize.Height, msg: $"content height {when}: the rows plus the top and bottom insets");
                }
                CheckContent(count, "at first");

                // Start anywhere, or with the target row's top or bottom on the viewport's edge (the ties of the strategies).
                float itemH = ItemH(count), maxY = MathF.Max(0, ContentH(count) - x.H), maxX = MathF.Max(0, ContentW(count) - 100);
                float start = x.Align switch { 1 => x.Ix * itemH, 2 => x.Ix * itemH + itemH - viewport, _ => x.Start };
                handle.Offset = new Point(x.Wide ? -x.StartX : 0, -start);
                float y = Math.Clamp(-start, -maxY, 0), ox = Math.Clamp(x.Wide ? -x.StartX : 0, -maxX, 0);
                Assert.Near(y, handle.Offset.Y, msg: "start offset");
                Assert.Near(ox, handle.Offset.X, msg: "start offset x");

                // Rows added in the frame that takes the scroll: the scroll is clamped to the new content.
                count += x.Grow;
                if (x.Grow > 0) cx.Window!.Refresh();
                if (x.Strict) handle.ScrollToItemStrict(x.Ix, x.Strategy); else handle.ScrollToItem(x.Ix, x.Strategy);
                var deferred = handle.Deferred;
                cx.RunUntilParked();
                CheckContent(count, "after the scroll");
                itemH = ItemH(count); maxY = MathF.Max(0, ContentH(count) - x.H);
                y = Math.Clamp(y, -maxY, 0);
                if (itemH > 0)
                {
                    float rowTop = x.Ix * itemH, cur = -y;
                    bool visible = rowTop >= cur && rowTop + itemH <= cur + viewport;
                    if (x.Strict || !visible)
                    {
                        float target = x.Strategy switch
                        {
                            ScrollStrategy.Center => rowTop - (viewport - itemH) / 2,
                            ScrollStrategy.Bottom => rowTop + itemH - viewport,
                            ScrollStrategy.Nearest => rowTop < cur ? rowTop : rowTop + itemH - viewport,
                            _ => rowTop,
                        };
                        y = Math.Clamp(-target, -maxY, 0);
                    }
                    Assert.Null(handle.Deferred, "the scroll was taken");
                }
                else Assert.Equal(deferred, handle.Deferred, "without a row height the scroll waits");
                Assert.Near(y, handle.Offset.Y, msg: $"offset after scrolling to {x.Ix} ({x.Strategy}, strict {x.Strict}) from {-start}");

                var range = default(ItemRange);
                if (itemH > 0)
                {
                    int first = Math.Clamp((int)MathF.Floor(-y / itemH), 0, count);
                    range = new ItemRange(first, Math.Clamp((int)MathF.Ceiling((-y + viewport) / itemH), first, count));
                }
                Assert.Equal(range, handle.VisibleRange, "visible rows");
                var quads = H.Quads(cx.Scene()!);
                int drawn = 0;
                foreach (int i in range)
                {
                    float rowTop = top + y + i * itemH;
                    var found = quads.Where(q => q.Bounds.Width == RowW(i)).ToList();
                    // A row shorter than the row height can lie wholly outside the viewport while its slot reaches into it: it is culled.
                    if (found.Count == 0 && (rowTop + RowH(i) <= top || rowTop >= top + viewport)) continue;
                    Assert.Equal(1, found.Count, $"row {i} is drawn once");
                    drawn++;
                    Assert.Near(left + ox, found[0].Bounds.Left, msg: $"row {i} left");
                    Assert.Near(rowTop, found[0].Bounds.Top, msg: $"row {i} top");
                }
                Assert.Equal(drawn, quads.Count(q => q.Bounds.Width >= RowW(0) && q.Bounds.Width <= RowW(40) && q.Bounds.Width % 1 == 0), "only the visible rows are drawn");
            }, cases: 600));
    }
}
