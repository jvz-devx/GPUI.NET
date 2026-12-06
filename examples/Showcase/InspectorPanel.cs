using System.Globalization;
using Gpx;
using Gpx.Examples;

namespace ShowcaseExample;

/// <summary>Live view of the shared state, Unicode text samples, renderer info and frame statistics.</summary>
public sealed class InspectorPanel : IRender<InspectorPanel>
{
    readonly Entity<ShowcaseState> _state;
    readonly Func<string[]> _rendererLines;
    readonly List<string> _log = [];
    public long RenderedRevision { get; private set; }

    public InspectorPanel(Entity<ShowcaseState> state, Func<string[]> rendererLines, Context<InspectorPanel> cx)
    {
        _state = state;
        _rendererLines = rendererLines;
        cx.Observe(state, (_, _, cx) => cx.Notify()).Detach();
        cx.Subscribe<ShowcaseState, StateEvent>(state, (self, _, e, cx) =>
        {
            self._log.Insert(0, e.What);
            if (self._log.Count > 6) self._log.RemoveAt(6);
        }).Detach();
    }

    public IIntoElement Render(Window window, Context<InspectorPanel> cx)
    {
        var s = _state.Read(cx);
        var p = Palette.For(s);
        RenderedRevision = s.Revision;
        int graphemes = new StringInfo(s.Note).LengthInTextElements;

        var root = Ui.Div()
            .Id("inspector")
            .Flex().FlexCol().Gap2().P4().HFull().OverflowYScroll()
            .Bg(p.Panel).TextColor(p.Text).TextSm()
            .Child(Title("Shared state", p))
            .Child(Kv("clicks", s.Clicks.ToString(), p))
            .Child(Kv("theme", s.Dark ? "dark" : "light", p))
            .Child(Kv("zebra rows", s.Zebra ? "on" : "off", p))
            .Child(Kv("selected row", s.SelectedRow.ToString("N0"), p))
            .Child(Kv("note", s.Note.Length == 0 ? "(empty)" : s.Note, p))
            .Child(Kv("note length", $"{s.Note.Length} UTF-16 units · {graphemes} graphemes", p))
            .Child(Title("Recent changes (cx.Subscribe)", p))
            .Child(Ui.Div().Flex().FlexCol().Gap0p5().TextColor(p.Muted).Children(_log.Count == 0 ? new[] { "—" } : _log.ToArray()));

        if (s.ShowUnicode)
        {
            root.Child(Title("Unicode text", p));
            foreach (var (label, text) in UnicodeSamples.All)
                root.Child(Ui.Div().Flex().Gap2()
                    .Child(Ui.Div().W(Length.Px(84)).FlexShrink0().TextColor(p.Muted).Child(label))
                    .Child(Ui.Div().Flex1().Child(text)));
            root.Child(Ui.Div().Child(UnicodeSamples.Styled(p)));
        }

        root.Child(Title("Renderer", p));
        foreach (var line in _rendererLines()) root.Child(Ui.Div().TextColor(p.Muted).Child(line));
        root.Child(Ui.Div().TextColor(p.Muted).Child($"window {window.ViewportSize} @{window.ScaleFactor}x · frame #{window.FrameCount}"));
        return root;
    }

    static Div Title(string t, Palette p) => Ui.Div().Mt2().TextXs().FontBold().TextColor(p.Muted).Child(t.ToUpperInvariant());
    static Div Kv(string k, string v, Palette p) => Ui.Div().Flex().Gap2()
        .Child(Ui.Div().W(Length.Px(96)).FlexShrink0().TextColor(p.Muted).Child(k))
        .Child(Ui.Div().Flex1().Child(v));
}

public static class UnicodeSamples
{
    public static readonly (string Label, string Text)[] All =
    [
        ("Latin", "Ångström façade naïve — Œuvre, Ærø, Łódź, Đorđe, ﬁ ligature"),
        ("Combining", "e\u0301 a\u0308 n\u0303 · Z\u0335\u0327a\u0336lgo"),
        ("CJK", "日本語のテキスト · 中文字体 · 한국어 텍스트"),
        ("Emoji", "👍🏽 👩‍👩‍👧‍👦 🏳️‍🌈 🇳🇱 ❤️‍🔥 🧑🏾‍💻"),
        ("Arabic", "مرحبا بالعالم — النص العربي"),
        ("Hebrew", "שלום עולם — טקסט בעברית"),
        ("Mixed bidi", "abc مرحبا 123 שלום xyz"),
    ];

    /// <summary>One StyledText with highlight runs (GPUI: StyledText::with_highlights).</summary>
    public static StyledText Styled(Palette p)
    {
        const string text = "Styled runs: bold, italic, accent, underline, 日本語 bold.";
        int Idx(string s) => text.IndexOf(s, StringComparison.Ordinal);
        return new StyledText(text).WithHighlights(
        [
            (Idx("bold"), Idx("bold") + 4, new HighlightStyle(FontWeight: FontWeight.Bold)),
            (Idx("italic"), Idx("italic") + 6, new HighlightStyle(FontStyle: FontStyle.Italic)),
            (Idx("accent"), Idx("accent") + 6, new HighlightStyle(Color: p.Accent)),
            (Idx("underline"), Idx("underline") + 9, new HighlightStyle(Underline: new UnderlineStyle(1))),
            (Idx("日本語"), Idx("日本語") + 3 + 5, new HighlightStyle(FontWeight: FontWeight.Bold, Color: p.Accent)),
        ]);
    }
}
