// Text elements (GPUI: impl Element for SharedString, StyledText, TextLayout; gpui/src/elements/text.rs).
// Text inherits the window text style stack (div.TextColor(..) etc.), wraps at the available width unless
// WhitespaceNowrap, truncates with an ellipsis when TextOverflow is set, and honors LineClamp and TextAlign.
namespace Gpx;

/// <summary>Shaped/wrapped text of a painted text element, for hit testing and caret positioning (GPUI: TextLayout).</summary>
public sealed class TextLayout
{
    internal WrappedLine[] Lines = [];
    internal float? WrapWidth;
    internal bool Measured;
    internal TextAlign Align;
    /// <summary>Visual lines grouped by paragraph (text split at '\n').</summary>
    public IReadOnlyList<WrappedLine> Paragraphs => Lines;
    /// <summary>Bounds of the element in the last prepaint (window coordinates).</summary>
    public Bounds Bounds { get; internal set; }
    /// <summary>Line height in pixels.</summary>
    public float LineHeight { get; internal set; }
    /// <summary>Font size in pixels.</summary>
    public float FontSize { get; internal set; }
    /// <summary>The displayed text (after truncation, if any).</summary>
    public string Text { get; internal set; } = "";
    /// <summary>Size of the laid-out text.</summary>
    public Size Size
    {
        get
        {
            float w = 0, h = 0;
            foreach (var l in Lines) { w = MathF.Max(w, l.Width); h += l.LineCount * LineHeight; }
            return new Size(w, h);
        }
    }

    /// <summary>Caret position (window coordinates, top of the line) for a UTF-16 index into Text.</summary>
    public Point? PositionForIndex(int index)
    {
        float y = Bounds.Top; int start = 0;
        foreach (var l in Lines)
        {
            if (index >= start && index <= start + l.Length)
                return l.PositionForIndex(index - start, LineHeight) is { } p ? new Point(Bounds.Left + p.X, y + p.Y) : null;
            y += l.LineCount * LineHeight;
            start += l.Length + 1;
        }
        return null;
    }

    /// <summary>UTF-16 index of the glyph at a window position, or null when outside any glyph.</summary>
    public int? IndexForPosition(Point position)
    {
        float y = Bounds.Top; int start = 0;
        foreach (var l in Lines)
        {
            float h = l.LineCount * LineHeight;
            if (position.Y >= y && position.Y < y + h)
                return l.IndexForPosition(new Point(position.X - Bounds.Left, position.Y - y), LineHeight) is { } i ? start + i : null;
            y += h; start += l.Length + 1;
        }
        return null;
    }

    /// <summary>The caret index closest to a window position (clamped to the text).</summary>
    public int ClosestIndexForPosition(Point position)
    {
        float y = Bounds.Top; int start = 0;
        for (int k = 0; k < Lines.Length; k++)
        {
            var l = Lines[k];
            float h = l.LineCount * LineHeight;
            if (position.Y < y + h || k == Lines.Length - 1)
                return start + l.ClosestIndexForPosition(new Point(position.X - Bounds.Left, position.Y - y), LineHeight);
            y += h; start += l.Length + 1;
        }
        return 0;
    }
}

/// <summary>Text with optional highlight ranges or explicit runs (GPUI: StyledText). Plain strings become StyledText.</summary>
public sealed class StyledText : Element<TextLayout, TextLayout>
{
    readonly string _text;
    List<(int Start, int End, HighlightStyle Style)>? _highlights;
    List<TextRun>? _runs;
    readonly TextLayout _layout = new();

    /// <summary>Creates styled text (runs can be added with WithRuns / WithHighlights).</summary>
    public StyledText(string text) { _text = text ?? ""; }
    /// <summary>The text.</summary>
    public string Text => _text;
    /// <summary>Layout of the last frame (valid after prepaint).</summary>
    public TextLayout Layout => _layout;

    /// <summary>Applies highlight styles to UTF-16 ranges [Start, End) (GPUI: with_highlights). Ranges must not overlap.</summary>
    public StyledText WithHighlights(IEnumerable<(int Start, int End, HighlightStyle Style)> highlights)
    {
        _highlights = highlights.OrderBy(h => h.Start).ToList();
        _runsStyle = null;
        return this;
    }
    /// <summary>Uses explicit text runs (GPUI: with_runs). Runs must cover the text.</summary>
    public StyledText WithRuns(IEnumerable<TextRun> runs) { _runs = runs.ToList(); _runsStyle = null; return this; }

    List<TextRun> BuildRuns(TextStyle style)
    {
        if (_runs is not null) return _runs;
        var runs = new List<TextRun>();
        var baseRun = style.ToRun(0);
        int pos = 0;
        if (_highlights is not null)
            foreach (var (s0, e0, h) in _highlights)
            {
                int s = Math.Clamp(s0, pos, _text.Length), e = Math.Clamp(e0, s, _text.Length);
                if (s > pos) runs.Add(baseRun with { Length = s - pos });
                if (e > s)
                {
                    var font = style.Font with { Weight = h.FontWeight ?? style.FontWeight, Style = h.FontStyle ?? style.FontStyle };
                    var color = h.Color ?? style.Color;
                    if (h.FadeOut is { } f) color = color with { A = color.A * (1 - Math.Clamp(f, 0, 1)) };
                    runs.Add(new TextRun(e - s, font, color, h.BackgroundColor ?? style.BackgroundColor, h.Underline ?? style.Underline, h.Strikethrough ?? style.Strikethrough));
                }
                pos = e;
            }
        if (pos < _text.Length || runs.Count == 0) runs.Add(baseRun with { Length = _text.Length - pos });
        return runs;
    }

    /// <inheritdoc/>
    public override (LayoutId, TextLayout) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        var style = window.TextStyle();
        float rem = window.RemSize;
        float fontSize = style.FontSizePx(rem), lineHeight = style.LineHeightPx(rem);
        var currentRuns = RunsFor(style);
        _styleCur = style;
        var layout = _layout;
        layout.LineHeight = lineHeight; layout.FontSize = fontSize; layout.Measured = false; layout.Align = style.TextAlign;
        var ts = window.TextSystem;
        bool nowrap = style.WhiteSpace == WhiteSpace.Nowrap;
        var overflow = style.TextOverflow;
        int? clamp = style.LineClamp;

        void Shape(float? width, bool minContent)
        {
            var runs = _runsCur!;
            string text = _text; IReadOnlyList<TextRun> rs = runs;
            float? wrap = nowrap ? null : width;
            if (overflow is not null && width is { } w && (nowrap || clamp == 1) && !_text.Contains('\n'))
            {
                (text, var truncRuns) = ts.TruncateLine(_text, fontSize, runs, w, overflow.Ellipsis, overflow.Side);
                rs = truncRuns; wrap = null;
            }
            layout.Lines = ts.ShapeText(text, fontSize, rs, wrap, clamp);
            layout.Text = text;
            layout.WrapWidth = width;
            layout.Measured = true;
        }

        float MinContentWidth()
        {
            float m = 0;
            foreach (var para in _text.Split('\n'))
            {
                var line = ts.ShapeLine(para, fontSize, [style.ToRun(para.Length)]);
                m = MathF.Max(m, LineWrapper.MinContentWidth(para, line));
            }
            return m;
        }

        var reuseKey = new TextMeasureKey(_text, fontSize, lineHeight, nowrap, overflow, clamp, currentRuns);
        var layoutId = window.RequestMeasuredLayout(new Style(), cx, (known, avail, w, c) =>
        {
            bool minContent = avail.Width.Kind == AvailableSpaceKind.MinContent;
            float? width = known.Width ?? (avail.Width.IsDefinite ? avail.Width.Value : minContent ? MinContentWidth() : null);
            if (minContent && overflow is not null) { Shape(null, true); return new Size(0, layout.Size.Height); }
            Shape(width, minContent);
            var size = layout.Size;
            float lines = 0; foreach (var l in layout.Lines) lines += l.LineCount;
            return new Size(known.Width ?? size.Width, known.Height ?? lines * lineHeight);
        }, reuseKey);
        _shape = Shape;
        return (layoutId, layout);
    }

    // Everything the measure result depends on (colors and decorations do not change metrics).
    sealed record TextMeasureKey(string Text, float FontSize, float LineHeight, bool Nowrap, TextOverflow? Overflow, int? Clamp, List<TextRun> Runs)
    {
        public bool Equals(TextMeasureKey? other)
        {
            if (other is null || Text != other.Text || !FontSize.Equals(other.FontSize) || !LineHeight.Equals(other.LineHeight) ||
                Nowrap != other.Nowrap || Overflow != other.Overflow || Clamp != other.Clamp || Runs.Count != other.Runs.Count)
                return false;
            for (int index = 0; index < Runs.Count; index++)
                if (Runs[index].Font != other.Runs[index].Font || (Runs.Count > 1 && Runs[index].Length != other.Runs[index].Length))
                    return false;
            return true;
        }

        public override int GetHashCode() => HashCode.Combine(Text, FontSize, LineHeight, Nowrap, Overflow, Clamp);
    }

    Action<float?, bool>? _shape;
    List<TextRun>? _runsCur;
    TextStyle? _runsStyle;
    TextStyle? _styleCur;

    List<TextRun> RunsFor(TextStyle style)
    {
        if (_runsStyle == style && _runsCur is { } runs) return runs;
        _runsStyle = style;
        return _runsCur = BuildRuns(style);
    }

    /// <inheritdoc/>
    public override TextLayout Prepaint(GlobalElementId? id, Bounds bounds, ref TextLayout layout, Window window, App cx)
    {
        // Paint-only frames may change inherited paint properties (color, decorations): rebuild runs, reuse shaping (cache hit).
        var now = window.TextStyle();
        bool restyled = _runs is null && _styleCur is { } prev && (prev.Color != now.Color || prev.BackgroundColor != now.BackgroundColor
            || prev.Underline != now.Underline || prev.Strikethrough != now.Strikethrough);
        if (restyled) { RunsFor(now with { FontFamily = _styleCur!.FontFamily, FontSize = _styleCur.FontSize, FontWeight = _styleCur.FontWeight, FontStyle = _styleCur.FontStyle }); _styleCur = now; }
        // Layout snaps edges to device pixels, so bounds.Width can be up to one device pixel narrower than the width the text was
        // measured with. Shaping at bounds.Width would then wrap the last glyph onto a line layout never made room for (frames that
        // reuse the previous layout do not measure; E-B-text-wrap-regression). Allow that pixel of slack.
        float slack = 1f / (window.ScaleFactor > 0 ? window.ScaleFactor : 1f) + 0.01f;
        float maxWrapWidth = bounds.Width + slack;
        bool fits = layout.Measured && layout.WrapWidth is { } width && width >= bounds.Width - slack && width <= maxWrapWidth;
        if (restyled || !fits)
            _shape?.Invoke(fits ? layout.WrapWidth : maxWrapWidth, false);
        layout.Bounds = bounds;
        return layout;
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref TextLayout layout, ref TextLayout prepaint, Window window, App cx)
    {
        var align = layout.Align;
        float y = bounds.Top;
        foreach (var line in layout.Lines)
        {
            line.Paint(new Point(bounds.Left, y), layout.LineHeight, align, bounds.Width, window, cx);
            y += line.LineCount * layout.LineHeight;
        }
    }
}
