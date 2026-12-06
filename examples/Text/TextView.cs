using Gpx;
using Gpx.Examples;

namespace TextExample;

/// <summary>Text layout features side by side. GPUI equivalents: StyledText / InteractiveText (gpui/src/elements/text.rs),
/// TextOverflow::Truncate/TruncateStart/TruncateMiddle and line_clamp (gpui/src/style.rs), examples/text_wrapper.rs.</summary>
public sealed class TextView : IRender<TextView>
{
    public const string Paragraph =
        "Gpx lays text out with its own wrapper: words break at spaces, long words break anywhere, and the paragraph re-wraps " +
        "when its container changes width. Mixed scripts share a line: 日本語のテキスト, emoji 👩‍👩‍👧 and Arabic مرحبا بالعالم.";
    public const string Path = "src/Gpx.Renderer.Wgpu/Native/WgpuNative.Generated.Bindings.cs";
    public const string Links = "Read the docs or open settings";
    public static readonly (int Start, int End)[] LinkRanges = [(0, 13), (17, 30)];   // "Read the docs", "open settings"

    public bool Narrow { get; private set; }
    public List<int> Clicked { get; } = [];
    public int? HoveredIndex { get; private set; }
    public StyledText? ParagraphText { get; private set; }   // kept so the self-test can read the laid-out lines
    public StyledText? LinksText { get; private set; }

    public IIntoElement Render(Window window, Context<TextView> cx)
    {
        var self = cx.Entity;
        var muted = Colors.Rgb(0x64748b);
        var link = Colors.Rgb(0x2563eb);
        Div Section(string title) => Ui.Div().Flex().FlexCol().Gap2().Child(Ui.Div().TextXs().TextColor(muted).Child(title));

        ParagraphText = new StyledText(Paragraph);
        var wrap = Section($"Wrapping ({(Narrow ? 260 : 520)} px wide)")
            .Child(Probe.Wrap("para", Ui.Div().W(Length.Px(Narrow ? 260 : 520)).Child(ParagraphText)))
            .Child(Probe.Wrap("toggle", Ui.Div().Id("toggle").W(Length.Px(200)).Px3().Py1().RoundedMd().Bg(Colors.Rgb(0xe2e8f0))
                .CursorPointer().OnClick((_, _, app) => self.Update(app, (v, c) => { v.Narrow = !v.Narrow; c.Notify(); }))
                .Child(Narrow ? "Make it wider" : "Make it narrower")));

        Div Truncated(string probe, string label, Func<Div, Div> how) => Ui.Div().Flex().ItemsCenter().Gap3()
            .Child(Ui.Div().W(Length.Px(70)).TextSm().TextColor(muted).Child(label))
            .Child(Probe.Wrap(probe, how(Ui.Div().W(Length.Px(240)).Px2().Bg(Colors.Rgb(0xf1f5f9))).Child(Path)));
        var truncate = Section("Truncation (one line, 240 px)")
            .Child(Truncated("trunc-end", "end", d => d.TruncateText()))
            .Child(Truncated("trunc-start", "start", d => d.TruncateText().TextOverflow(TextOverflow.TruncateStart)))
            .Child(Truncated("trunc-middle", "middle", d => d.TruncateText().TextOverflow(TextOverflow.TruncateMiddle)));

        var clamp = Section("Line clamp (2 lines)")
            .Child(Probe.Wrap("clamp", Ui.Div().W(Length.Px(360)).LineClamp(2).Child(Paragraph)));

        var underline = new UnderlineStyle(Thickness: 1, Color: link);
        LinksText = new StyledText(Links).WithHighlights(LinkRanges.Select(r => (r.Start, r.End, new HighlightStyle(Color: link, Underline: underline))));
        var links = Section("Clickable ranges")
            .Child(Probe.Wrap("links", Ui.Div().Child(Ui.InteractiveText("links", LinksText)
                .OnClick(LinkRanges, (i, _, app) => self.Update(app, (v, c) => { v.Clicked.Add(i); c.Notify(); }))
                .OnHover((ix, _, _, app) => self.Update(app, (v, c) => { v.HoveredIndex = ix; c.Notify(); })))))
            .Child(Ui.Div().TextSm().TextColor(muted).Child(Clicked.Count == 0 ? "click a link" : $"clicked: {string.Join(", ", Clicked.Select(i => i == 0 ? "docs" : "settings"))}"));

        return Ui.Div().SizeFull().Flex().FlexCol().Gap6().P6().Bg(Colors.Rgb(0xffffff)).TextColor(Colors.Rgb(0x0f172a))
            .Child(Ui.Div().TextLg().Child("Text"))
            .Child(wrap).Child(truncate).Child(clamp).Child(links);
    }
}
