// Text elements (GPUI: impl Element for SharedString, StyledText, TextLayout; gpui/src/elements/text.rs).
// Text inherits the window text style stack (div.TextColor(..) etc.), wraps at the available width unless
// WhitespaceNowrap, truncates with an ellipsis when TextOverflow is set, and honors LineClamp and TextAlign.
namespace Gpx;

/// <summary>Shaped/wrapped text of a painted text element, for hit testing and caret positioning (GPUI: TextLayout).</summary>
public sealed class TextLayout
{
    internal float? WrapWidth;
    internal bool Measured;
    internal TextAlign Align;
    /// <summary>Visual lines grouped by paragraph (text split at '\n').</summary>
    public IReadOnlyList<WrappedLine> Paragraphs { get; internal set; } = [];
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
            for (int i = 0; i < Paragraphs.Count; i++)
            {
                var l = Paragraphs[i];
                w = MathF.Max(w, l.Width); h += l.LineCount * LineHeight;
            }
            return new Size(w, h);
        }
    }

    /// <summary>Caret position (window coordinates, top of the line) for a UTF-16 index into Text.</summary>
    public Point? PositionForIndex(int index)
    {
        float y = Bounds.Top; int start = 0;
        for (int i = 0; i < Paragraphs.Count; i++)
        {
            var l = Paragraphs[i];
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
        for (int k = 0; k < Paragraphs.Count; k++)
        {
            var l = Paragraphs[k];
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
        for (int k = 0; k < Paragraphs.Count; k++)
        {
            var l = Paragraphs[k];
            float h = l.LineCount * LineHeight;
            if (position.Y < y + h || k == Paragraphs.Count - 1)
                return start + l.ClosestIndexForPosition(new Point(position.X - Bounds.Left, position.Y - y), LineHeight);
            y += h; start += l.Length + 1;
        }
        return 0;
    }
}

/// <summary>Text with optional highlight ranges or explicit runs (GPUI: StyledText). Plain strings become StyledText.</summary>
public sealed class StyledText : Element<TextLayout, TextLayout>, ILeafMeasure
{
    // The layout engine only reads node styles, so measured text leaves share one. Inspected windows get a private style per
    // node, like divs (Window.ResolveDivBaseStyle).
    static readonly Style s_leafStyle = new();
    // Consecutive plain texts usually inherit the same style instance (TextStyle.Refine reuses results), so they share its base
    // run and, at equal length, its run array. Run arrays are never written after they are built.
    [ThreadStatic] static TextStyle? t_runStyle;
    [ThreadStatic] static TextRun t_baseRun;

    readonly string _text;
    List<(int Start, int End, HighlightStyle Style)>? _highlights;
    TextRun[]? _runs;
    readonly TextLayout _layout = new();

    /// <summary>Creates styled text (runs can be added with WithRuns / WithHighlights).</summary>
    /// <param name="text">The text; null is treated as empty.</param>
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
    public StyledText WithRuns(IEnumerable<TextRun> runs) { _runs = runs.ToArray(); _runsStyle = null; return this; }

    static TextRun BaseRun(TextStyle style)
    {
        if (!ReferenceEquals(t_runStyle, style)) { t_baseRun = style.ToRun(0); t_runStyle = style; }
        return t_baseRun;
    }

    // One-run arrays by text length for the last few style instances (compared by reference), so neighbouring texts of
    // different lengths, and the min-content measure of a text after its layout request, share arrays instead of each
    // allocating one per frame.
    const int PlainRunStyles = 4, PlainRunLengths = 128;
    [ThreadStatic] static TextStyle?[]? t_plainRunStyles;
    [ThreadStatic] static TextRun[]?[][]? t_plainRunTables;
    [ThreadStatic] static int t_plainRunNext;

    static TextRun[] PlainRuns(TextStyle style, int length)
    {
        if ((uint)length >= PlainRunLengths) return [BaseRun(style) with { Length = length }];
        var styles = t_plainRunStyles ??= new TextStyle?[PlainRunStyles];
        var tables = t_plainRunTables ??= new TextRun[]?[PlainRunStyles][];
        int slot = -1;
        for (int index = 0; index < PlainRunStyles; index++) if (ReferenceEquals(styles[index], style)) { slot = index; break; }
        if (slot < 0)
        {
            slot = t_plainRunNext; t_plainRunNext = (slot + 1) % PlainRunStyles;
            styles[slot] = style;
            if (tables[slot] is { } table) Array.Clear(table); else tables[slot] = new TextRun[]?[PlainRunLengths];
        }
        return tables[slot][length] ??= [BaseRun(style) with { Length = length }];
    }

    IReadOnlyList<TextRun> BuildRuns(TextStyle style)
    {
        if (_runs is not null) return _runs;
        if (_highlights is null) return PlainRuns(style, _text.Length);
        var runs = new List<TextRun>();
        var baseRun = BaseRun(style);
        int pos = 0;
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
        _styleCur = _layoutStyle = style;
        var layout = _layout;
        layout.LineHeight = lineHeight; layout.FontSize = fontSize; layout.Measured = false; layout.Align = style.TextAlign;
        _textSystem = window.TextSystem;
        _nowrap = style.WhiteSpace == WhiteSpace.Nowrap;
        _overflow = style.TextOverflow;
        _clamp = style.LineClamp;
        var reuseKey = new TextMeasureKey(_text, fontSize, lineHeight, _nowrap, _overflow, _clamp, currentRuns);
        var nodeStyle = window.Inspector is null && !window.Diagnostics.Enabled ? s_leafStyle : new Style();
        return (window.RequestMeasuredLayout(nodeStyle, cx, (ILeafMeasure)this, reuseKey), layout);
    }

    // Measure and Shape read the state of the last RequestLayout (an element is laid out once per frame).
    TextSystem? _textSystem;
    TextStyle? _layoutStyle;
    bool _nowrap;
    TextOverflow? _overflow;
    int? _clamp;

    Size ILeafMeasure.Measure(KnownSize known, AvailableSize avail, Window window, App cx)
    {
        var layout = _layout;
        bool minContent = avail.Width.Kind == AvailableSpaceKind.MinContent;
        float? width = known.Width ?? (avail.Width.IsDefinite ? avail.Width.Value : minContent ? MinContentWidth() : null);
        if (minContent && _overflow is not null) { Shape(null); return new Size(0, layout.Size.Height); }
        Shape(width);
        var size = layout.Size;
        float lines = 0;
        for (int i = 0; i < layout.Paragraphs.Count; i++) lines += layout.Paragraphs[i].LineCount;
        return new Size(known.Width ?? size.Width, known.Height ?? lines * layout.LineHeight);
    }

    void Shape(float? width)
    {
        var ts = _textSystem!;
        var layout = _layout;
        float fontSize = layout.FontSize;
        var runs = _runsCur!;
        string text = _text;
        float? wrap = _nowrap ? null : width;
        if (_overflow is { } overflow && width is { } w && (_nowrap || _clamp == 1) && !_text.Contains('\n'))
        {
            (text, var truncRuns) = ts.TruncateIfWider(_text, fontSize, runs, w, overflow.Ellipsis, overflow.Side);
            if (truncRuns is not null) runs = truncRuns;
            wrap = null;
        }
        layout.Paragraphs = ts.ShapeText(text, fontSize, runs, wrap, _clamp);
        layout.Text = text;
        layout.WrapWidth = width;
        layout.Measured = true;
    }

    float MinContentWidth()
    {
        var ts = _textSystem!;
        var style = _layoutStyle!;
        float fontSize = _layout.FontSize, m = 0;
        for (int start = 0; ;)
        {
            int nl = _text.IndexOf('\n', start);
            string para = nl < 0 && start == 0 ? _text : _text[start..(nl < 0 ? _text.Length : nl)];
            m = MathF.Max(m, ts.ShapeLine(para, fontSize, PlainRuns(style, para.Length)).MinContentWidth());
            if (nl < 0) return m;
            start = nl + 1;
        }
    }

    // Everything the measure result depends on (colors and decorations do not change metrics).
    sealed record TextMeasureKey(string Text, float FontSize, float LineHeight, bool Nowrap, TextOverflow? Overflow, int? Clamp, IReadOnlyList<TextRun> Runs)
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

    IReadOnlyList<TextRun>? _runsCur;
    TextStyle? _runsStyle;
    TextStyle? _styleCur;

    IReadOnlyList<TextRun> RunsFor(TextStyle style)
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
        if ((restyled || !fits) && _textSystem is not null)
            Shape(fits ? layout.WrapWidth : maxWrapWidth);
        layout.Bounds = bounds;
        return layout;
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref TextLayout layout, ref TextLayout prepaint, Window window, App cx)
    {
        // Screen readers and GetByText see the whole text, also when it shows truncated.
        if (window.AccessibilityActive) window.Accessibility.AddTextNode(_text, bounds);
        var align = layout.Align;
        float y = bounds.Top;
        // Lines outside the content mask insert nothing the scene keeps: skip them (long text in a scrolled or clipped box).
        var mask = window.TextDeviceMask();
        for (int i = 0; i < layout.Paragraphs.Count; i++)
        {
            var line = layout.Paragraphs[i];
            line.PaintVisible(new Point(bounds.Left, y), layout.LineHeight, align, bounds.Width, window, mask);
            y += line.LineCount * layout.LineHeight;
        }
    }
}
