using Gpx;
using Gpx.ComponentKit;
using Gpx.Examples;

namespace ListsExample;

/// <summary>A chat-style log (variable-height rows, sticks to the bottom while you are at the end) and a file tree.
/// GPUI equivalents: list() + ListState (gpui/src/elements/list.rs) for the log; a uniform_list-based tree for the folders.</summary>
public sealed class ListsView : IRender<ListsView>
{
    public const int InitialMessages = 10_000;
    static readonly string[] Words =
        ["alpha", "bravo", "charlie", "delta", "echo", "foxtrot", "golf", "hotel", "india", "juliet", "kilo", "lima", "mike",
         "november", "oscar", "papa", "quebec", "romeo", "sierra", "tango", "uniform", "victor", "whiskey", "xray", "yankee", "zulu"];

    // ---- the log: message i has 1–4 body lines, so row heights differ
    public int MessageCount { get; private set; } = InitialMessages;
    public ListState Log { get; } = new(InitialMessages, ListAlignment.Bottom);
    public static int LinesOf(int i) => 1 + (int)((uint)(i * 2654435761u) >> 30);   // 1..4, deterministic

    // ---- the tree: 200 folders × 8 subfolders × 6 files (keys are ints)
    public TreeState<int> Tree { get; } = new();
    public IReadOnlyList<int> Roots { get; } = Enumerable.Range(0, 200).ToArray();
    public static IReadOnlyList<int> ChildrenOf(int key) => key switch
    {
        < 200 => Enumerable.Range(0, 8).Select(s => 10_000 + key * 8 + s).ToArray(),
        < 20_000 => Enumerable.Range(0, 6).Select(f => 100_000 + (key - 10_000) * 6 + f).ToArray(),
        _ => [],
    };
    public static string LabelOf(int key) => key switch
    {
        < 200 => $"{Words[key % 26]}-{key:000}",
        < 20_000 => $"module-{(key - 10_000) % 8}",
        _ => $"file-{(key - 100_000) % 6}.cs",
    };
    public string? Opened { get; private set; }

    public void Append(App cx)
    {
        Log.Splice(MessageCount, 0, 1);   // the list keeps following the tail only if it was at the end
        MessageCount++;
    }

    public static float ContentHeight(Window window) => Math.Max(200, window.ViewportSize.Height - 72);

    public IIntoElement Render(Window window, Context<ListsView> cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        float h = ContentHeight(window);
        var self = cx.Entity;
        void Do(App app, Action<ListsView> f) => self.Update(app, (v, c2) => { f(v); c2.Notify(); });

        var header = Ui.Div().Flex().ItemsCenter().Gap3().Px4().H(Length.Px(48)).Bg(c.Muted)
            .Child(Ui.Div().TextLg().Child("Lists"))
            .Child(Probe.Wrap("append", Kit.Button("Append message").Small().Id("append").OnClick((_, _, app) => Do(app, v => v.Append(app)))))
            .Child(Probe.Wrap("jump", Kit.Button("Jump to #5,000").Outline().Small().Id("jump").OnClick((_, _, app) => Do(app, v => v.Log.ScrollToRevealItem(5_000)))))
            .Child(Ui.Div().TextSm().TextColor(c.MutedForeground).WhitespaceNowrap()
                .Child($"{MessageCount:N0} messages · visible {Log.VisibleRange} · measured {Log.MeasuredCount:N0} · {(Log.IsFollowingTail ? "following the end" : "scrolled up")}"));

        var tree = Probe.Wrap("tree", Kit.Tree("files", Tree, Roots, ChildrenOf, LabelOf).Height(Length.Px(h - 28)).RowHeight(24)
            .OnActivate((key, w, app) => Do(app, v => v.Opened = LabelOf(key))));

        var log = Probe.Wrap("log", Ui.Div().Flex1().H(Length.Px(h)).Flex().FlexCol().Border(1).BorderColor(c.Border).RoundedMd()
            .Child(Ui.List(Log, (ix, _, _) => Message(ix, c)).Id("messages").Flex1().WFull()
                .Role(AccessibilityRole.List).AriaLabel("Messages")));   // accessibility nodes need an element id plus a role

        return Kit.Root(Ui.Div().SizeFull().Flex().FlexCol().Bg(c.Background).TextColor(c.Foreground)
            .Child(header)
            .Child(Ui.Div().Flex().Gap3().P3()
                .Child(Ui.Div().W(Length.Px(300)).Flex().FlexCol().Gap2()
                    .Child(tree)
                    .Child(Ui.Div().TextSm().TextColor(c.MutedForeground).Child(Opened is null ? "Enter or double-click a file" : $"opened {Opened}")))
                .Child(log)));
    }

    static IIntoElement Message(int ix, KitColors c)
    {
        var row = Ui.Div().Id(("msg", ix)).Role(AccessibilityRole.ListItem).AriaLabel($"Message {ix:N0}").WFull().Px3().Py2().Flex().FlexCol().Gap1()
            .Bg(ix % 2 == 0 ? c.Background : c.Muted)
            .Child(Ui.Div().TextSm().TextColor(c.MutedForeground).Child($"#{ix:N0} · {Words[ix % 26]}"));
        int lines = LinesOf(ix);
        for (int l = 0; l < lines; l++)
            row.Child(Ui.Div().Child(l == 0 ? $"Message {ix:N0}, {lines} line{(lines == 1 ? "" : "s")}" : $"line {l + 1} of message {ix:N0}"));
        return Probe.Wrap($"msg-{ix}", row);
    }
}
