using Gpx;
using Gpx.Components;
using Gpx.Examples;

namespace ActionsTodoExample;

/// <summary>Live summary of the shared store in its own window. Any number can be open; each edits the same store.</summary>
public sealed class SummaryView : IRender<SummaryView>
{
    static int s_opened;

    readonly Entity<TodoStore> _store;
    readonly List<string> _log = [];
    readonly Subscription _observe, _events;

    public int Number { get; }
    public (int Count, int Done) Rendered { get; private set; }
    public IReadOnlyList<string> Log => _log;
    /// <summary>Live summary windows (decremented when a summary view is released, i.e. its window closed).</summary>
    public static int OpenCount { get; private set; }

    SummaryView(Entity<TodoStore> store, Context<SummaryView> cx)
    {
        _store = store;
        Number = ++s_opened;
        OpenCount++;
        _observe = cx.Observe(store, (self, _, cx) => cx.Notify());
        _events = cx.Subscribe<TodoStore, TodoEvent>(store, (self, _, e, cx) =>
        {
            self._log.Insert(0, e switch
            {
                ItemAdded a => $"added “{a.Item.Title}”",
                ItemToggled t => $"#{t.Id} {(t.Done ? "done" : "reopened")}",
                ItemRemoved r => $"removed “{r.Title}”",
                DoneCleared c => $"cleared {c.Count} done",
                _ => e.ToString(),
            });
            if (self._log.Count > 8) self._log.RemoveAt(8);
        });
        cx.OnRelease((_, _) => OpenCount--); // runs when the window closes (the root view is released)
    }

    public static WindowHandle<SummaryView> Open(Entity<TodoStore> store, App cx)
    {
        int n = s_opened + 1;
        return cx.OpenWindow(
            new WindowOptions { Title = $"Todo summary #{n}", Bounds = new Bounds(640 + 30 * (n - 1), 140 + 30 * (n - 1), 340, 360), BackgroundColor = Palette.SummaryBackground },
            (_, cx) => cx.New<SummaryView>(c => new SummaryView(store, c)));
    }

    public IIntoElement Render(Window window, Context<SummaryView> cx)
    {
        var s = _store.Read(cx);
        Rendered = (s.Items.Count, s.DoneCount);
        int pct = s.Items.Count == 0 ? 0 : s.DoneCount * 100 / s.Items.Count;
        return Ui.Div()
            .Id("summary-root")
            .KeyContext("TodoSummary")
            .OnAction(cx.Listener<CloseWindow>((_, _, w, _) => w.Close()))
            .OnAction(cx.Listener<OpenSummary>((self, _, _, cx) => Open(self._store, cx)))
            .SizeFull().Flex().FlexCol().Gap3().P4()
            .Bg(Palette.SummaryBackground).TextColor(Palette.Text).TextSm()
            .Child(Ui.Div().TextLg().FontBold().Child($"Summary #{Number}"))
            .Child(Ui.Div().Child($"{s.Items.Count} items, {s.DoneCount} done ({pct}%)"))
            .Child(Ui.Div().H(Length.Px(8)).WFull().RoundedFull().Bg(Palette.Border)
                .Child(Ui.Div().H(Length.Px(8)).W(Length.Fraction(pct / 100f)).RoundedFull().Bg(Palette.Accent)))
            .Child(Ui.Div().Flex().Gap2()
                .Child(Probe.Wrap($"all-done-{Number}", new Button("all-done", "Mark all done").OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => self._store.Update(cx, (st, c) => st.SetAllDone(c))))))
                .Child(Probe.Wrap($"clear-done-{Number}", new Button("clear-done", "Clear done").Style(ButtonStyle.Outlined)
                    .OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => self._store.Update(cx, (st, c) => st.ClearDone(c)))))))
            .Child(Ui.Div().TextColor(Palette.Muted).Child("Events received by this window (cx.Subscribe):"))
            .Child(Ui.Div().Flex().FlexCol().Gap1().Children(_log.Select(l => (IIntoElement)Ui.Div().Child(l))))
            .Child(Ui.Div().TextColor(Palette.Muted).Child($"open summary windows: {OpenCount} · {Gpx.Examples.KeyHints.For(cx, new CloseWindow())} closes this one"));
    }
}
