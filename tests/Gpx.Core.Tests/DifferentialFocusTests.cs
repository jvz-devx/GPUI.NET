using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential: the accessibility tree settles which node is focused at the end of each frame. It takes the node whose element
// holds keyboard focus, moves focus to an aria-activedescendant inside it, or to an AriaActiveDescendantFor claim of the focused
// element, and then rewrites every node's Focused flag only when that moved focus (Window.AccessibilityEndFrame). The reference
// is the rule written out over a plain model: which label is focused, and exactly that node carries Focused.
static class DifferentialFocusTests
{
    sealed class Model
    {
        public int Rows = 3, Active = -1, Claim = -1;   // Active: the row marked AriaActiveDescendant; Claim: the row claimed for "query"
        public string? Focus;                           // "list", "query", "button" or none
    }

    abstract record Op;
    sealed record SetRows(int Rows) : Op;
    sealed record SetActive(int Row) : Op;
    sealed record SetClaim(int Row) : Op;
    sealed record SetFocus(string? Key) : Op;
    sealed record Frame(bool PaintOnly) : Op;

    static readonly string?[] FocusKeys = [null, "list", "query", "button"];

    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("a11y focus: random active descendants, claims, focus moves and frames focus the node the aria rules name, and only it", () =>
            Prop.ForAll(g => g.List(1, 30, g => g.Int(0, 9) switch
            {
                < 2 => (Op)new SetActive(g.Int(-1, 5)),
                < 4 => new SetClaim(g.Int(-1, 5)),
                < 7 => new SetFocus(g.Pick(FocusKeys)),
                7 => new SetRows(g.Int(1, 5)),
                _ => new Frame(g.Bool()),
            }), ops =>
            {
                var model = new Model();
                using var cx = TestAppContext.New(new Size(300, 400));
                var handles = new Dictionary<string, FocusHandle>(StringComparer.Ordinal);
                FocusHandle Handle(string key, App app) => handles.TryGetValue(key, out var h) ? h : handles[key] = app.FocusHandle();
                var window = cx.OpenWindow(() => new FnView((_, _, c) =>
                {
                    var list = Ui.Div().Id("list").Role(AccessibilityRole.List).AriaLabel("list").FlexCol().TrackFocus(Handle("list", c));
                    for (int i = 0; i < model.Rows; i++)
                    {
                        var row = Ui.Div().Id($"row{i}").Role(AccessibilityRole.ListItem).AriaLabel($"row{i}").W(40).H(10);
                        if (i == model.Active) row.AriaActiveDescendant();
                        if (i == model.Claim) row.AriaActiveDescendantFor(Handle("query", c));
                        list.Child(row);
                    }
                    return Ui.Div().Id("root").FlexCol()
                        .Child(Ui.Div().Id("query").Role(AccessibilityRole.TextInput).AriaLabel("query").W(80).H(12).TrackFocus(Handle("query", c)))
                        .Child(list)
                        .Child(Ui.Div().Id("button").Role(AccessibilityRole.Button).AriaLabel("button").W(30).H(12).TrackFocus(Handle("button", c)));
                })).Window;
                window.AccessibilityActive = true;
                cx.RunUntilParked();
                for (int step = 0; step < ops.Count; step++)
                {
                    var op = ops[step];
                    switch (op)
                    {
                        case SetRows r: model.Rows = r.Rows; break;
                        case SetActive a: model.Active = a.Row; break;
                        case SetClaim c: model.Claim = c.Row; break;
                        case SetFocus f:
                            model.Focus = f.Key;
                            cx.Update(app => { if (f.Key is { } key) Handle(key, app).Focus(window); else window.Blur(); });
                            break;
                    }
                    bool paintOnly = op is Frame { PaintOnly: true };
                    cx.Update(_ => { if (paintOnly) window.RefreshPaint(); else window.Refresh(); });
                    cx.RunUntilParked();

                    var tree = window.AccessibilityTree;
                    string where = $"step {step} ({op})";
                    Assert.Equal(Expected(model), tree.Focused < 0 ? null : tree.Nodes[tree.Focused].Label, $"{where}: focused node");
                    foreach (var node in tree.Nodes)
                        Assert.Equal(node.Index == tree.Focused, node.Focused, $"{where}: Focused flag of {node.Label}");
                }
            }, cases: 200));
    });

    // aria-activedescendant counts while the list (its ancestor) is focused; a claim counts while its owner ("query") is focused.
    static string? Expected(Model m) => m.Focus switch
    {
        "list" when m.Active >= 0 && m.Active < m.Rows => $"row{m.Active}",
        "query" when m.Claim >= 0 && m.Claim < m.Rows => $"row{m.Claim}",
        _ => m.Focus,
    };
}
