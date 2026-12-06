using Gpx;
using Gpx.Components;
using Gpx.Examples;

namespace ShowcaseExample;

/// <summary>Buttons, a switch, checkboxes and a text field — every control writes to the shared state.</summary>
public sealed class ControlsPanel : IRender<ControlsPanel>
{
    readonly Entity<ShowcaseState> _state;
    public Entity<TextInput> Note { get; }
    public long RenderedRevision { get; private set; }

    public ControlsPanel(Entity<ShowcaseState> state, Context<ControlsPanel> cx)
    {
        _state = state;
        Note = TextInput.New(cx, placeholder: "Type anything: é, 日本語, 👩‍👩‍👧, مرحبا");
        Note.Update(cx, (t, _) => t.AccessibleLabel = "Note");   // the AXTextField's label for assistive clients
        // Gpx.Components controls (Button/Checkbox/Switch) take their colours from the app's control theme; follow light/dark.
        cx.SetControlTheme(Palette.For(state.Read(cx)).Controls);
        cx.Observe(state, (_, s, cx) => { cx.SetControlTheme(Palette.For(s.Read(cx)).Controls); cx.Notify(); }).Detach();
        // Every edit of the text field updates the shared note (GPUI: cx.subscribe(&input, |this, _, event, cx| ..)).
        cx.Subscribe<TextInput, TextInputChanged>(Note, (self, _, e, cx) => self._state.Update(cx, (s, c) => s.SetNote(e.Text, c))).Detach();
    }

    public IIntoElement Render(Window window, Context<ControlsPanel> cx)
    {
        var s = _state.Read(cx);
        var p = Palette.For(s);
        RenderedRevision = s.Revision;
        void Update(Action<ShowcaseState, Context<ShowcaseState>> f, App app) => _state.Update(app, f);

        return Ui.Div()
            .Flex().FlexCol().Gap3().P4().HFull()
            .Bg(p.Panel).TextColor(p.Text).TextSm()
            .Child(Section("Counter", p))
            .Child(Ui.Div().Flex().ItemsCenter().Gap2()
                .Child(Probe.Wrap("btn-dec", new Button("dec", "−1").Style(ButtonStyle.Outlined).OnClick((_, _, app) => Update((st, c) => st.AddClicks(-1, c), app))))
                .Child(Probe.Wrap("btn-inc", new Button("inc", "+1").OnClick((_, _, app) => Update((st, c) => st.AddClicks(+1, c), app))))
                .Child(Probe.Wrap("btn-reset", new Button("reset", "Reset").Style(ButtonStyle.Outlined).OnClick((_, _, app) => Update((st, c) => st.ResetClicks(c), app))))
                .Child(Ui.Div().TextXl().FontBold().Child(s.Clicks.ToString())))
            .Child(Section("Appearance", p))
            .Child(Probe.Wrap("switch-dark", new Switch("dark", s.Dark).Label("Dark theme").OnToggle((v, _, app) => Update((st, c) => st.SetDark(v, c), app))))
            .Child(Probe.Wrap("check-zebra", new Checkbox("zebra", s.Zebra).Label("Zebra rows").OnToggle((v, _, app) => Update((st, c) => st.SetZebra(v, c), app))))
            .Child(Probe.Wrap("check-unicode", new Checkbox("unicode", s.ShowUnicode).Label("Show Unicode samples").OnToggle((v, _, app) => Update((st, c) => st.SetShowUnicode(v, c), app))))
            .Child(Section("Note (shown on the selected row)", p))
            .Child(Probe.Wrap("note", Note))
            .Child(Section("Keyboard", p))
            .Child(Ui.Div().Flex().FlexCol().Gap1().TextColor(p.Muted)
                .Children(new[] {   // chords read from the keymap ("secondary-" bindings: cmd on macOS, ctrl elsewhere)
                    $"{KeyHints.For(cx, new Increment())} / {KeyHints.For(cx, new Decrement())} / {KeyHints.For(cx, new ResetClicks())}   counter",
                    $"{KeyHints.For(cx, new ToggleDark())}   dark theme   ·   {KeyHints.For(cx, new ToggleZebra())}   zebra rows",
                    $"{KeyHints.For(cx, new FocusNote())}   focus note   ·   {KeyHints.For(cx, new FocusList())}   focus list",
                    "tab / shift-tab   move focus",
                    "↑ ↓ home end pageup pagedown   list",
                    "space / enter   press focused control" }));
    }

    static Div Section(string title, Palette p) => Ui.Div().Mt2().TextXs().FontBold().TextColor(p.Muted).Child(title.ToUpperInvariant());
}
