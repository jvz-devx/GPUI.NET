using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class TextShapingCacheTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("text shaping cache: paint-only frames do not reshape after layout reuse or notify", PaintOnlyReuse);
        tests.Test("text shaping cache: public results reject writes and snapshot constructor arrays", ReadOnlyResults);
        tests.Test("text shaping cache: shaped line and wrapped text cache hits allocate at most 64 bytes", ShapeAllocations);
        tests.Test("text shaping cache: unchanged wrapped paragraphs stay within the notify allocation budget", ParagraphAllocations);
        tests.Test("text shaping cache: shaped results honor style, wrap and clamp and age out with their frame", ShapeCacheLifetime);
        tests.Test("text shaping cache: standalone shaped and wrapped caches evict without frame boundaries", StandaloneEviction);
        tests.Test("text shaping cache: full frame reuses shaped text after three paint-only frames", PaintOnlyCacheLifetime);
    }

    sealed class Grid : IRender<Grid>
    {
        public int Tick;

        public IIntoElement Render(Window window, Context<Grid> cx)
        {
            var root = Ui.Div().FlexCol().SizeFull();
            for (int row = 0; row < 20; row++)
            {
                var line = Ui.Div().FlexRow();
                for (int col = 0; col < 50; col++)
                    line.Child(Ui.Div().W(Length.Px(12)).H(Length.Px(10)).Bg(Tick % 2 == 0 ? Rgba.White : Rgba.Black).Child("label"));
                root.Child(line);
            }
            return root;
        }
    }

    static void PaintOnlyReuse()
    {
        using var app = TestAppContext.New(new Size(1000, 800));
        var view = app.OpenWindow(() => new Grid());
        var window = view.Window;
        var text = window.TextSystem;

        void Paint()
        {
            app.Update(_ => window.RefreshPaint());
            app.RunUntilParked();
        }

        (long Lookups, long BytesPerFrame) MeasurePaint()
        {
            const int frames = 20;
            for (int warmup = 0; warmup < frames; warmup++) Paint();
            long lookups = 0, paintFrames = 0;
            long bytes = Alloc.Measure(() => { for (int frame = 0; frame < frames; frame++) Paint(); },
                setup: () => { lookups = text.CacheHits + text.CacheMisses; paintFrames = window.Diagnostics.PaintOnlyFrames; });
            Assert.Equal((long)frames, window.Diagnostics.PaintOnlyFrames - paintFrames);
            return (text.CacheHits + text.CacheMisses - lookups, bytes / frames);
        }

        var opened = MeasurePaint();
        long reuses = window.Diagnostics.LayoutReuses;
        app.Update(_ => window.Refresh());
        app.RunUntilParked();
        Assert.Equal(reuses + 1, window.Diagnostics.LayoutReuses);
        var refreshed = MeasurePaint();

        app.Update(appContext => view.RootView.Update(appContext, (state, context) => { state.Tick++; context.Notify(); }));
        app.RunUntilParked();
        Assert.Equal(reuses + 2, window.Diagnostics.LayoutReuses);
        var notified = MeasurePaint();

        Console.WriteLine($"text shaping cache paint-only: open {opened}; refresh {refreshed}; notify {notified} (lookups/20 frames, bytes/frame)");
        Assert.Equal(0L, opened.Lookups);
        Assert.Equal(0L, refreshed.Lookups);
        Assert.Equal(0L, notified.Lookups);
        Assert.True(refreshed.BytesPerFrame <= opened.BytesPerFrame + 4096);
        Assert.True(notified.BytesPerFrame <= opened.BytesPerFrame + 4096);
    }

    static void ShapeAllocations()
    {
        const string line = "The quick brown fox jumps over the lazy dog 0123456789 and keeps running for a while.";
        const string multiline = line + "\n" + line;
        var font = new Font(Font.SystemUi);
        TextRun[] runs = [new(10, font, Rgba.Black), new(line.Length - 10, font with { Weight = FontWeight.Bold }, Rgba.White)];
        TextRun[] alternate = [.. runs];
        TextRun[] wrappedRuns = [.. runs, new(1, font, Rgba.Black), .. runs];
        TextRun[] wrappedAlternate = [.. wrappedRuns];
        var text = new TextSystem(new HeadlessTextSystem());
        var lineBytes = Measure(() => text.ShapeLine(line, 16, runs), () => text.ShapeLine(line, 16, alternate));
        var wrapBytes = Measure(() => text.ShapeText(multiline, 16, wrappedRuns, 200), () => text.ShapeText(multiline, 16, wrappedAlternate, 200));

        long Measure(Action warm, Action hit)
        {
            const int iterations = 1000;
            for (int count = 0; count < iterations; count++) { warm(); hit(); }
            text.FinishFrame();
            long misses = text.CacheMisses;
            long bytes = Alloc.Measure(() => { for (int count = 0; count < iterations; count++) hit(); });
            Assert.Equal(misses, text.CacheMisses);
            return bytes / iterations;
        }

        Console.WriteLine($"text shaping cache cache hits: ShapeLine {lineBytes} B/op; ShapeText {wrapBytes} B/op");
        Assert.True(lineBytes <= 64, $"ShapeLine cache hit allocated {lineBytes} B/op");
        Assert.True(wrapBytes <= 64, $"ShapeText cache hit allocated {wrapBytes} B/op");
    }

    static void ReadOnlyResults()
    {
        const string value = "abc def";
        var text = new TextSystem(new HeadlessTextSystem());
        var font = new Font(Font.SystemUi);
        TextRun[] runs = [new(value.Length, font, Rgba.Black)];
        var paragraphs = text.ShapeText(value, 16, runs, 26);
        var wrapped = paragraphs[0];
        var line = text.ShapeLine(value, 16, runs);
        var layout = text.LayoutLine(value, 16, [new FontRun(value.Length, text.ResolveFont(font))]);
        Assert.True(ReferenceEquals(line, wrapped.Unwrapped));
        Assert.True(ReferenceEquals(layout, line.Layout));
        RejectWrite(paragraphs);
        RejectWrite(wrapped.WrapBoundaries);
        RejectWrite(line.Glyphs);
        RejectWrite(line.Decorations);
        RejectWrite(layout.Runs);
        RejectWrite(layout.Runs[0].Glyphs);
        RejectWrite(new FontFeatures(("calt", 1)).Settings);
        RejectWrite(new FontFallbacks("first", "second").Families);
        Assert.True(ReferenceEquals(paragraphs, text.ShapeText(value, 16, runs, 26)));
        Assert.Equal(4, wrapped.Segment(1).Start);
        Assert.Equal(Rgba.Black, line.Decorations[0].Color);

        var glyphs = layout.Runs[0].Glyphs.ToArray();
        ShapedRun[] shaped = [new(layout.Runs[0].FontId, glyphs)];
        var copy = new LineLayout(16, line.Width, line.Ascent, line.Descent, shaped, value.Length);
        var decorations = line.Decorations.ToArray();
        var boundaries = wrapped.WrapBoundaries.ToArray();
        var snapshot = new WrappedLine(new ShapedLine(value, copy, decorations), boundaries);
        glyphs[0] = default;
        shaped[0] = null!;
        decorations[0] = default;
        boundaries[0] = 0;
        Assert.Equal(layout.Runs[0].Glyphs[0], copy.Runs[0].Glyphs[0]);
        Assert.Equal(line.Decorations[0], snapshot.Unwrapped.Decorations[0]);
        Assert.Equal(wrapped.Segment(1), snapshot.Segment(1));

        static void RejectWrite<T>(IReadOnlyList<T> items)
        {
            Assert.True(items.Count > 0);
            Assert.False(items is T[]);
            if (items is IList<T> list) Assert.Throws<NotSupportedException>(() => list[0] = default!);
        }
    }

    static void ShapeCacheLifetime()
    {
        const string value = "abc def\nghi";
        var text = new TextSystem(new HeadlessTextSystem());
        TextRun[] runs = [new(value.Length, new Font(Font.SystemUi), Rgba.Black)];
        var initial = text.ShapeText(value, 16, runs, 26);
        Assert.Equal(2, initial.Count);
        Assert.Equal(2, initial[0].LineCount);
        var wide = text.ShapeText(value, 16, runs, 100);
        Assert.Equal(1, wide[0].LineCount);
        var clamped = text.ShapeText(value, 16, runs, 100, maxLines: 1);
        Assert.Equal(1, clamped.Count);

        runs[0] = runs[0] with { Color = Rgba.White, Underline = new UnderlineStyle(2) };
        var recolored = text.ShapeText(value, 16, runs, 26);
        Assert.Equal(Rgba.White, recolored[0].Unwrapped.Decorations[0].Color);
        Assert.Equal(Rgba.Black, initial[0].Unwrapped.Decorations[0].Color);
        runs[0] = runs[0] with { Color = Rgba.Black, Underline = null };
        text.FinishFrame();
        Assert.True(ReferenceEquals(initial, text.ShapeText(value, 16, runs, 26)));
        text.FinishFrame();
        text.FinishFrame();
        long misses = text.CacheMisses;
        Assert.True(!ReferenceEquals(initial, text.ShapeText(value, 16, runs, 26)));
        Assert.Equal(misses + 2, text.CacheMisses);
    }

    static void StandaloneEviction()
    {
        const string value = "abc def ghi";
        var text = new TextSystem(new HeadlessTextSystem());
        TextRun[] runs = [new(value.Length, new Font(Font.SystemUi), Rgba.Black)];
        var firstWrapped = text.ShapeText(value, 16, runs, 26);
        var firstShaped = text.ShapeLine(value, 16, runs);
        for (int index = 0; index < 5000; index++) text.ShapeText(value, 16, runs, 27 + index);
        var recentWrapped = text.ShapeText(value, 16, runs, 5026);
        Assert.True(ReferenceEquals(recentWrapped, text.ShapeText(value, 16, runs, 5026)));
        Assert.True(!ReferenceEquals(firstWrapped, text.ShapeText(value, 16, runs, 26)), "old wrap widths must be evicted without drawing");

        for (int index = 1; index <= 5000; index++)
        {
            runs[0] = runs[0] with { Color = Rgba.FromRgb((uint)index) };
            text.ShapeLine(value, 16, runs);
        }
        var recentShaped = text.ShapeLine(value, 16, runs);
        Assert.True(ReferenceEquals(recentShaped, text.ShapeLine(value, 16, runs)));
        runs[0] = runs[0] with { Color = Rgba.Black };
        Assert.True(!ReferenceEquals(firstShaped, text.ShapeLine(value, 16, runs)), "old decorated lines must be evicted without drawing");
        Assert.Equal(1L, text.CacheMisses);
    }

    sealed class PaintOnlyParagraph : IRender<PaintOnlyParagraph>
    {
        const string Paragraph = "The quick brown fox jumps over the lazy dog and keeps running.";
        static readonly TextRun[] Runs = [new(Paragraph.Length, new Font(Font.SystemUi), Rgba.Black)];
        public IReadOnlyList<WrappedLine> Wrapped = [];
        public ShapedLine? Shaped;

        public IIntoElement Render(Window window, Context<PaintOnlyParagraph> cx)
        {
            Wrapped = window.TextSystem.ShapeText(Paragraph, 16, Runs, 120);
            Shaped = window.TextSystem.ShapeLine(Paragraph, 16, Runs);
            return Ui.Div().W(Length.Px(120)).Child(Paragraph);
        }
    }

    static void PaintOnlyCacheLifetime()
    {
        using var app = TestAppContext.New(new Size(240, 160));
        var state = new PaintOnlyParagraph();
        var view = app.OpenWindow(() => state);
        var window = view.Window;
        var text = window.TextSystem;
        var wrapped = state.Wrapped;
        var shaped = state.Shaped;
        var pixels = app.Capture(window)!.Pixels;
        long renders = window.Diagnostics.RenderPasses;
        long paintFrames = window.Diagnostics.PaintOnlyFrames;
        long hits = text.CacheHits;
        long misses = text.CacheMisses;
        for (int frame = 0; frame < 3; frame++)
        {
            app.Update(_ => window.RefreshPaint());
            app.RunUntilParked();
        }
        Assert.Equal(paintFrames + 3, window.Diagnostics.PaintOnlyFrames);
        Assert.Equal(hits, text.CacheHits);
        Assert.Equal(misses, text.CacheMisses);
        Assert.True(pixels.AsSpan().SequenceEqual(app.Capture(window)!.Pixels));

        app.Update(cx => view.RootView.Update(cx, (_, context) => context.Notify()));
        app.RunUntilParked();
        Assert.Equal(renders + 1, window.Diagnostics.RenderPasses);
        Assert.Equal(misses, text.CacheMisses);
        Assert.True(ReferenceEquals(wrapped, state.Wrapped), "full frame must reuse the wrapped result");
        Assert.True(ReferenceEquals(shaped, state.Shaped), "full frame must reuse the shaped result");
        Assert.True(pixels.AsSpan().SequenceEqual(app.Capture(window)!.Pixels));
    }

    sealed class Paragraphs : IRender<Paragraphs>
    {
        public int Tick;
        public const int Count = 60;
        static readonly string Paragraph = string.Join(" ", Enumerable.Range(0, 50).Select(index => "word" + (index * 7 % 13)));

        public IIntoElement Render(Window window, Context<Paragraphs> cx)
        {
            var root = Ui.Div().FlexCol().W(Length.Px(700));
            for (int index = 0; index < Count; index++) root.Child(Ui.Div().Child(Paragraph));
            return root.Child(Ui.Div().Child("tick " + Tick));
        }
    }

    static void ParagraphAllocations()
    {
        using var app = TestAppContext.New(new Size(800, 6000));
        var view = app.OpenWindow(() => new Paragraphs());
        void Notify()
        {
            app.Update(appContext => view.RootView.Update(appContext, (state, context) => { state.Tick++; context.Notify(); }));
            app.RunUntilParked();
        }

        for (int warmup = 0; warmup < 20; warmup++) Notify();
        const int frames = 60;
        long renders = 0;
        long bytes = Alloc.Measure(() => { for (int frame = 0; frame < frames; frame++) Notify(); }, setup: () => renders = view.Window.Diagnostics.RenderPasses);
        Assert.Equal(renders + frames, view.Window.Diagnostics.RenderPasses);
        long perParagraph = bytes / frames / Paragraphs.Count;
        Console.WriteLine($"text shaping cache notify: {perParagraph} B/paragraph");
        Assert.True(perParagraph <= 2_000, $"notify frame allocated {perParagraph} B/paragraph");
    }
}
