using Gpx;
using Gpx.Examples;

namespace BoardExample;

public sealed record MoveCardLeft : IAction;
public sealed record MoveCardRight : IAction;

/// <summary>The value a drag carries. Drop targets accept it by type (.OnDrop&lt;CardDrag&gt;).</summary>
public sealed record CardDrag(int Id, string Title);

/// <summary>What follows the mouse while a card is dragged (GPUI: the view returned from on_drag).</summary>
public sealed class CardPreview(string title) : IRender<CardPreview>
{
    public const uint Color = 0xfde68a;
    public IIntoElement Render(Window window, Context<CardPreview> cx) =>
        Ui.Div().W(Length.Px(BoardView.CardWidth)).Px3().Py2().RoundedMd().Bg(Colors.Rgb(Color)).Border(1).BorderColor(Colors.Rgb(0xd97706))
            .TextSm().Child(title);
}

/// <summary>Three columns of cards. Drag a card onto another column, or select it and press cmd-right / cmd-left.
/// GPUI equivalents: on_drag / drag_over / on_drop on div (gpui/src/elements/div.rs), examples/drag_drop.rs.</summary>
public sealed class BoardView : IRender<BoardView>
{
    public const float CardWidth = 220;
    public const uint Background = 0xf8fafc, ColumnBg = 0xeef2f7, DropHighlight = 0xbfdbfe, CardBg = 0xffffff, Selected = 0x3b82f6;
    public static readonly string[] Names = ["To do", "Doing", "Done"];

    public List<CardDrag>[] Columns { get; } =
    [
        [new(1, "Write the release notes"), new(2, "Fix the flaky test"), new(3, "Review the API guide"), new(4, "Profile scrolling"), new(5, "Update icons")],
        [new(6, "Port the tree view"), new(7, "Draft the blog post")],
        [new(8, "Set up CI")],
    ];
    public int? SelectedId { get; private set; }
    public int Moves { get; private set; }
    readonly FocusHandle _focus;

    public BoardView(Window window, Context<BoardView> cx)
    {
        _focus = cx.FocusHandle();
        window.Focus(_focus);   // the cmd-left/right bindings live in the "Board" key context
    }

    public int ColumnOf(int id) => Array.FindIndex(Columns, c => c.Exists(x => x.Id == id));

    public void Move(int id, int column)
    {
        int from = ColumnOf(id);
        if (from < 0 || column < 0 || column >= Columns.Length || from == column) return;
        var card = Columns[from].Find(x => x.Id == id)!;
        Columns[from].Remove(card);
        Columns[column].Add(card);
        Moves++;
    }

    public IIntoElement Render(Window window, Context<BoardView> cx)
    {
        var self = cx.Entity;
        void Do(App app, Action<BoardView> f) => self.Update(app, (v, c) => { f(v); c.Notify(); });

        var board = Ui.Div().Flex().Gap4().P4();
        for (int col = 0; col < Columns.Length; col++)
        {
            int target = col;
            var column = Ui.Div().Id(("column", col)).W(Length.Px(CardWidth + 24)).H(Length.Px(420)).P3().Flex().FlexCol().Gap2()
                .RoundedLg().Bg(Colors.Rgb(ColumnBg))
                .Role(AccessibilityRole.List).AriaLabel(Names[col])                  // accessibility: each column is a list of cards
                .DragOver<CardDrag>(s => s.Bg(Colors.Rgb(DropHighlight)))          // highlight while a card is over this column
                .OnDrop<CardDrag>((card, _, app) => Do(app, v => v.Move(card.Id, target)))
                .Child(Ui.Div().TextSm().FontWeight(FontWeight.Semibold).Child($"{Names[col]} ({Columns[col].Count})"));
            foreach (var card in Columns[col])
            {
                var c = card;
                bool selected = SelectedId == c.Id;
                column.Child(Probe.Wrap($"card-{c.Id}", Ui.Div().Id(("card", c.Id)).W(Length.Px(CardWidth)).Px3().Py2().RoundedMd()
                    .Bg(Colors.Rgb(CardBg)).Border(selected ? 2 : 1).BorderColor(Colors.Rgb(selected ? Selected : 0xcbd5e1))
                    .TextSm().CursorGrab()
                    .Role(AccessibilityRole.ListItem).AriaLabel(c.Title).AriaSelected(selected)
                    .OnClick((_, _, app) => Do(app, v => v.SelectedId = c.Id))
                    .OnDrag(c, (v, _, _, app) => app.New<CardPreview>(_ => new CardPreview(v.Title)))
                    .Child(c.Title)));
            }
            board.Child(Probe.Wrap($"col-{col}", column));
        }

        return Ui.Div().SizeFull().Flex().FlexCol().Bg(Colors.Rgb(Background)).TextColor(Colors.Rgb(0x0f172a))
            .KeyContext("Board").TrackFocus(_focus)
            .OnAction<MoveCardRight>((_, _, app) => Do(app, v => { if (v.SelectedId is { } id) v.Move(id, v.ColumnOf(id) + 1); }))
            .OnAction<MoveCardLeft>((_, _, app) => Do(app, v => { if (v.SelectedId is { } id) v.Move(id, v.ColumnOf(id) - 1); }))
            .Child(Probe.Wrap("header", Ui.Div().Px4().Pt4().Flex().Gap3().ItemsCenter()
                .Child(Ui.Div().TextLg().Child("Board"))
                .Child(Ui.Div().TextSm().TextColor(Colors.Rgb(0x64748b))
                    .Child($"Drag a card to another column, or click it and press {Gpx.ComponentKit.KeyDisplay.ForAction(cx, new MoveCardRight())} / {Gpx.ComponentKit.KeyDisplay.ForAction(cx, new MoveCardLeft())}"))))
            .Child(board);
    }
}
