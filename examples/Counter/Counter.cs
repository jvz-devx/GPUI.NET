// Counter: the Gpx translation of a typical GPUI counter.
// Shape mirrors gpui/examples/testing.rs: an entity with state, a Render impl that builds a div tree, buttons with
// on_click via cx.listener, Increment/Decrement/Reset actions bound to keys inside a "Counter" key context, and a
// focus handle so that key context is active.
using Gpx;
using Gpx.Examples;

namespace CounterExample;

// GPUI: actions!(counter, [Increment, Decrement, Reset]);
public sealed record Increment : IAction;
public sealed record Decrement : IAction;
public sealed record Reset : IAction;

/// <summary>The view. Its fields are the state; Render turns the state into an element tree every frame it is dirty.</summary>
public sealed class Counter : IRender<Counter>
{
    readonly FocusHandle _focus;
    StyledText _countLabel = new("");

    public Counter(Window window, Context<Counter> cx)
    {
        _focus = cx.FocusHandle();
        window.Focus(_focus); // key bindings with context "Counter" apply while focus is inside this view
    }

    public int Count { get; private set; }
    public string DisplayedCount => _countLabel.Layout.Text;

    public void Add(int delta, Context<Counter> cx)
    {
        Count += delta;
        cx.Notify(); // marks the window dirty; the next frame calls Render again
    }

    public IIntoElement Render(Window window, Context<Counter> cx)
    {
        _countLabel = new StyledText(Count.ToString());
        return Ui.Div()
            .Id("counter")
            .KeyContext("Counter")
            .TrackFocus(_focus)
            .OnAction(cx.Listener<Increment>((self, _, _, cx) => self.Add(+1, cx)))
            .OnAction(cx.Listener<Decrement>((self, _, _, cx) => self.Add(-1, cx)))
            .OnAction(cx.Listener<Reset>((self, _, _, cx) => self.Add(-self.Count, cx)))
            .Flex().FlexCol().Gap4()
            .SizeFull()
            .JustifyCenter().ItemsCenter()
            .Bg(Theme.Background)
            .TextColor(Theme.Text)
            .Child(Ui.Div().Id("count").Role(AccessibilityRole.StaticText).AriaLabel(_countLabel.Text).Text3xl().Child(_countLabel))
            .Child(Ui.Div().Flex().Gap2()
                // Probe.Wrap only records the button's bounds so the self-test/unit test can click it; it draws nothing.
                .Child(Probe.Wrap("decrement", Button("decrement", "−", cx.Listener<ClickEvent>((self, _, _, cx) => self.Add(-1, cx)))))
                .Child(Probe.Wrap("increment", Button("increment", "+", cx.Listener<ClickEvent>((self, _, _, cx) => self.Add(+1, cx))))))
            .Child(Ui.Div().TextSm().TextColor(Theme.Muted).Child($"↑/↓ or click · {Gpx.Examples.KeyHints.For(cx, new Reset())} resets"));   // "cmd-0" on macOS, "ctrl-0" elsewhere
    }

    // A tiny reusable piece of UI is just a method that returns an element (GPUI: a fn returning Stateful<Div>).
    static Div Button(string id, string label, Action<ClickEvent, Window, App> onClick) =>
        Ui.Div()
            .Id(id).Role(AccessibilityRole.Button).AriaLabel(label)
            .Px4().Py2()
            .RoundedMd()
            .Bg(Theme.Button)
            .Hover(s => s.Bg(Theme.ButtonHover))
            .Active(s => s.Bg(Theme.ButtonActive))
            .CursorPointer()
            .OnClick(onClick)
            .Child(label);
}

public static class Theme
{
    public static readonly Rgba Background = Colors.Rgb(0x1e1e2e);
    public static readonly Rgba Text = Colors.Rgb(0xcdd6f4);
    public static readonly Rgba Muted = Colors.Rgb(0x6c7086);
    public static readonly Rgba Button = Colors.Rgb(0x313244);
    public static readonly Rgba ButtonHover = Colors.Rgb(0x45475a);
    public static readonly Rgba ButtonActive = Colors.Rgb(0x585b70);
}
