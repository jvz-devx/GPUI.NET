using Gpx;
using Gpx.ComponentKit;
using Gpx.Components;
using Gpx.Examples;

namespace ActionsTodoExample;

// GPUI: actions!(todo, [AddTodo, DeleteSelected, SelectNext, SelectPrev, ToggleSelected, OpenSummary, CloseWindow])
public sealed record AddTodo : IAction;
public sealed record DeleteSelected : IAction;
public sealed record SelectNext : IAction;
public sealed record SelectPrev : IAction;
public sealed record ToggleSelected : IAction;
public sealed record OpenSummary : IAction;
public sealed record CloseWindow : IAction;

/// <summary>The main window: a text field to add items and the list (Tab moves focus between them).</summary>
public sealed class TodoListView : IRender<TodoListView>
{
    readonly Entity<TodoStore> _store;
    readonly Entity<TextInput> _input;
    readonly FocusHandle _listFocus;
    readonly List<Subscription> _subscriptions = [];

    public int Selected { get; private set; }
    /// <summary>What the last Render showed (lets the self-test check this window really re-rendered).</summary>
    public (int Count, int Done) Rendered { get; private set; }
    public FocusHandle ListFocus => _listFocus;
    public Entity<TextInput> Input => _input;

    public TodoListView(Entity<TodoStore> store, Window window, Context<TodoListView> cx)
    {
        _store = store;
        _input = TextInput.New(cx, placeholder: "What needs doing? (enter adds)");
        _listFocus = cx.FocusHandle().TabStop(true);

        // Re-render whenever the store notifies (GPUI: cx.observe(&store, |_, _, cx| cx.notify())).
        _subscriptions.Add(cx.Observe(store, (self, _, cx) => cx.Notify()));
        // Keep the selection valid when items disappear (GPUI: cx.subscribe(&store, |this, _, event, cx| ..)).
        _subscriptions.Add(cx.Subscribe<TodoStore, TodoEvent>(store, (self, s, e, cx) =>
        {
            if (e is ItemRemoved or DoneCleared) self.Selected = Math.Clamp(self.Selected, 0, Math.Max(0, s.Read(cx).Items.Count - 1));
        }));
        // Enter in the text field adds the item.
        _subscriptions.Add(cx.SubscribeIn<TextInput, TextInputSubmitted>(_input, window, (self, input, e, w, cx) => self.AddFromInput(w, cx)));

        window.Focus(_input.Read(cx).FocusHandle);
    }

    void AddFromInput(Window window, Context<TodoListView> cx)
    {
        window.Focus(_input.Read(cx).FocusHandle); // after Add (button, enter or cmd-enter) the user keeps typing

        var text = _input.Read(cx).Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        _store.Update(cx, (s, c) => s.Add(text, c));
        _input.Update(cx, (t, c) => t.SetText("", c));
        Selected = _store.Read(cx).Items.Count - 1;
        cx.Notify();
    }

    TodoItem? SelectedItem(App cx)
    {
        var items = _store.Read(cx).Items;
        return Selected >= 0 && Selected < items.Count ? items[Selected] : null;
    }

    void Move(int delta, Context<TodoListView> cx)
    {
        int n = _store.Read(cx).Items.Count;
        if (n == 0) return;
        Selected = Math.Clamp(Selected + delta, 0, n - 1);
        cx.Notify();
    }

    public IIntoElement Render(Window window, Context<TodoListView> cx)
    {
        var store = _store.Read(cx);
        Rendered = (store.Items.Count, store.DoneCount);
        bool listFocused = _listFocus.IsFocused(window);

        var rows = store.Items.Select((item, ix) => (IIntoElement)Probe.Wrap($"todo-row-{ix}", Ui.Div()
            .Id(("todo", item.Id))
            .Flex().ItemsCenter().Gap2().Px2().Py1().RoundedMd()
            .When(ix == Selected, d => d.Bg(listFocused ? Palette.SelectionFocused : Palette.Selection))
            .Child(Probe.Wrap($"todo-check-{ix}", Kit.Checkbox(("done", item.Id), item.Done)
                .OnChange(cx.Listener<bool>((self, _, _, cx) => self._store.Update(cx, (s, c) => s.Toggle(item.Id, c))))))
            .Child(Ui.Div().Flex1().When(item.Done, d => d.LineThrough().TextColor(Palette.Muted)).Child(item.Title))
            .Child(Kit.Button("×").Id(("remove", item.Id)).Outline().AriaLabel("Remove")
                .OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => self._store.Update(cx, (s, c) => s.Remove(item.Id, c)))))));

        return Ui.Div()
            .Id("todo-root")
            .KeyContext("TodoList")
            .OnAction(cx.Listener<AddTodo>((self, _, w, cx) => self.AddFromInput(w, cx)))
            .OnAction(cx.Listener<OpenSummary>((self, _, _, cx) => SummaryView.Open(self._store, cx)))
            .OnAction(cx.Listener<CloseWindow>((_, _, w, _) => w.Close()))
            .SizeFull().Flex().FlexCol().Gap3().P4()
            .Bg(Palette.Background).TextColor(Palette.Text).TextSm()
            // Tab order follows the tree: text field → list → buttons below the list.
            .Child(Probe.Wrap("input", _input))
            .Child(Probe.Wrap("list", Ui.Div()
                .Id("todo-list")
                .KeyContext("TodoItems")
                .TrackFocus(_listFocus)
                .OnAction(cx.Listener<SelectNext>((self, _, _, cx) => self.Move(+1, cx)))
                .OnAction(cx.Listener<SelectPrev>((self, _, _, cx) => self.Move(-1, cx)))
                .OnAction(cx.Listener<ToggleSelected>((self, _, _, cx) =>
                {
                    if (self.SelectedItem(cx) is { } it) self._store.Update(cx, (s, c) => s.Toggle(it.Id, c));
                }))
                .OnAction(cx.Listener<DeleteSelected>((self, _, _, cx) =>
                {
                    if (self.SelectedItem(cx) is { } it) self._store.Update(cx, (s, c) => s.Remove(it.Id, c));
                }))
                .Flex1().Flex().FlexCol().Gap1().P2().RoundedLg().Border(1)
                .BorderColor(listFocused ? Palette.Accent : Palette.Border)
                .OverflowYScroll()
                .Children(rows)
                .When(store.Items.Count == 0, d => d.Child(Ui.Div().TextColor(Palette.Muted).Child("Nothing yet. Type above and press enter.")))))
            .Child(Ui.Div().Flex().ItemsCenter().Gap2()
                .Child(Probe.Wrap("add", Kit.Button("Add").Id("add").OnClick(cx.Listener<ClickEvent>((self, _, w, cx) => self.AddFromInput(w, cx)))))
                .Child(Probe.Wrap("open-summary", Kit.Button("New summary window").Id("open-summary").Outline()
                    .OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => SummaryView.Open(self._store, cx))))))
            .Child(Ui.Div().TextColor(Palette.Muted).Child(
                $"{store.Items.Count} items · {store.DoneCount} done   —   tab: focus list · ↑/↓ select · space toggle · {Gpx.Examples.KeyHints.For(cx, new DeleteSelected())} delete · {Gpx.Examples.KeyHints.For(cx, new OpenSummary())} summary window · {Gpx.Examples.KeyHints.For(cx, new CloseWindow())} close"));
    }
}

public static class Palette
{
    public static readonly Rgba Background = Colors.Rgb(0xfafafa);
    public static readonly Rgba Text = Colors.Rgb(0x1f2328);
    public static readonly Rgba Muted = Colors.Rgb(0x6e7781);
    public static readonly Rgba Border = Colors.Rgb(0xd0d7de);
    public static readonly Rgba Accent = Colors.Rgb(0x0969da);
    public static readonly Rgba Selection = Colors.Rgb(0xeaeef2);
    public static readonly Rgba SelectionFocused = Colors.Rgb(0xddf4ff);
    public static readonly Rgba SummaryBackground = Colors.Rgb(0xf6f8fa);
}
