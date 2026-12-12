// Command palette: modal search over commands, opened by an app key binding; uses TextInput for
// the query, Kit's FocusScope/overlay, fuzzy ranking, arrow/Enter/Escape keys.
using Gpx.ComponentKit.Base;
using Gpx.Components;

namespace Gpx.ComponentKit;

/// <summary>A palette command: <c>Kit.Command("Open file…").Group("File").Shortcut("cmd-o").OnRun((w, cx) =&gt; ...)</c>.</summary>
public sealed class Command
{
    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="title">The text shown in the list and matched against the query.</param>
    public Command(string title) { Title = title; }
    // Read back by the palette only.
    internal string Title { get; }
    internal string? GroupName { get; private set; }
    internal string? KeywordText { get; private set; }
    internal string? ShortcutText { get; private set; }
    internal Action<Window, App>? Run;
    internal IAction? BoundAction;

    /// <summary>Group heading shown above the command.</summary>
    /// <remarks>Results are listed by match quality, so a heading is drawn wherever the group differs from the previous
    /// result's group; keep commands of one group together in <see cref="CommandPalette.Commands"/> for one heading per group.</remarks>
    /// <param name="group">The heading text; also the command's accessible description.</param>
    /// <returns>This command, for chaining.</returns>
    public Command Group(string group) { GroupName = group; return this; }
    /// <summary>Extra words that match this command.</summary>
    /// <param name="words">Text matched like the title; a keyword match ranks below a title match of the same kind.</param>
    /// <returns>This command, for chaining.</returns>
    public Command Keywords(string words) { KeywordText = words; return this; }
    /// <summary>Shortcut hint ("cmd-o").</summary>
    /// <param name="keystrokes">Binding syntax, shown through <see cref="KeyDisplay.Format(string)"/> and exported as the accessible
    /// key shortcut. Display only: it binds nothing.</param>
    /// <returns>This command, for chaining.</returns>
    public Command Shortcut(string keystrokes) { ShortcutText = keystrokes; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Command OnRun(Func<Window, App, ValueTask> run) => throw new NotSupportedException();

    /// <summary>Runs after the palette closed.</summary>
    /// <param name="run">Runs on the UI thread when the command is clicked or run with Enter, right after the palette's
    /// <see cref="CommandPalette.OnOpenChange(Action{bool, Window, App})"/> handler got false, and before the
    /// <see cref="Action(IAction)"/> is dispatched. A later call replaces it.</param>
    /// <returns>This command, for chaining.</returns>
    public Command OnRun(Action<Window, App> run) { Run = run; return this; }
    /// <summary>Dispatches action after the palette closed (from the element focused before it opened); shows its binding.</summary>
    /// <param name="action">Dispatched to the element focused before the palette opened, or to the window when nothing was;
    /// its first key binding is shown unless <see cref="Shortcut"/> is set.</param>
    /// <returns>This command, for chaining.</returns>
    public Command Action(IAction action) { BoundAction = action; return this; }
}

/// <summary>Palette navigation actions, bound in the "KitCommandPalette &gt; TextInput" context.</summary>
public static class CommandPaletteActions
{
    /// <summary>Highlight the next command.</summary>
    public sealed record Next : IAction { /// <inheritdoc/>
        public string Name => "kit::PaletteNext"; }
    /// <summary>Highlight the previous command.</summary>
    public sealed record Prev : IAction { /// <inheritdoc/>
        public string Name => "kit::PalettePrev"; }
    /// <summary>Run the highlighted command.</summary>
    public sealed record Run : IAction { /// <inheritdoc/>
        public string Name => "kit::PaletteRun"; }

    sealed class Marker;

    const string Ctx = "KitCommandPalette > TextInput";

    /// <summary>The default palette bindings: down/ctrl-n, up/ctrl-p and enter in the "KitCommandPalette &gt; TextInput" context.</summary>
    public static IReadOnlyList<KeyBinding> DefaultBindings { get; } =
    [
        new("down", new Next(), Ctx), new("ctrl-n", new Next(), Ctx),
        new("up", new Prev(), Ctx), new("ctrl-p", new Prev(), Ctx),
        new("enter", new Run(), Ctx),
    ];

    /// <summary>Always binds <paramref name="bindings"/> (after TextInput's own bindings, so they win) and marks the defaults as
    /// installed, so <see cref="EnsureBindings"/> does not add <see cref="DefaultBindings"/> on top.</summary>
    public static void UseBindings(App cx, IReadOnlyList<KeyBinding> bindings)
    {
        TextInputActions.EnsureBindings(cx);
        cx.SetGlobal(new Marker());
        cx.BindKeys(bindings);
    }

    /// <summary>Binds <see cref="DefaultBindings"/> for the palette once per app (after TextInput's own bindings, so they win).</summary>
    public static void EnsureBindings(App cx)
    {
        if (cx.HasGlobal<Marker>()) return;
        UseBindings(cx, DefaultBindings);
    }
}

/// <summary>
/// A command palette with app-owned open state. Open it from a key binding:
/// <code>
/// cx.BindKeys(new KeyBinding("secondary-k", new OpenPalette()));   // cmd-k on macOS, ctrl-k on Windows/Linux
/// // root element: .OnAction&lt;OpenPalette&gt;((a, w, cx) =&gt; { _paletteOpen = true; w.Refresh(); })
/// Kit.CommandPalette("palette", _paletteOpen).Commands(...).OnOpenChange((v, w, cx) =&gt; { _paletteOpen = v; w.Refresh(); })
/// </code>
/// Typing filters (fuzzy: prefix, word starts, then subsequence), Up/Down move, Enter runs, Escape or a click outside closes,
/// and focus returns to where it was.
/// </summary>
public sealed class CommandPalette : IRenderOnce
{
    // The query belongs to the mounted palette, even when the app keeps rendering it closed.
    sealed class PaletteState : IDisposable
    {
        readonly App _owner;
        public readonly Entity<TextInput> Query;
        public KitFocusScopeState? Scope;
        public string LastQuery = "";
        public int Highlight;
        public bool WasOpen;

        public PaletteState(App owner)
        {
            _owner = owner;
            Query = TextInput.New(owner);
            Query.Read(owner).AccessibleLabel = "Search commands";
        }

        public void Dispose() => Query.Release(_owner);
    }

    readonly ElementId _id;
    readonly bool _open;
    readonly List<Command> _commands = [];
    Action<bool, Window, App>? _onOpenChange;
    string _placeholder = "Type a command or search…";

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <remarks>Rendering it binds <see cref="CommandPaletteActions.DefaultBindings"/> once per app, unless
    /// <see cref="CommandPaletteActions.UseBindings"/> ran first.</remarks>
    /// <param name="id">Keys the retained query and highlight state and the overlay.</param>
    /// <param name="open">The app-owned open state. While false the palette renders nothing (after it closes, its query is
    /// cleared); while true its render needs a <see cref="Kit.Root"/> in the window (without one it throws
    /// <see cref="InvalidOperationException"/>).</param>
    public CommandPalette(ElementId id, bool open) { _id = id; _open = open; }

    /// <summary>Commands to offer, inline or as a sequence.</summary>
    /// <param name="commands">Commands appended in order (each call adds to the earlier ones); the order breaks ties between
    /// equally good matches.</param>
    /// <returns>This palette, for chaining.</returns>
    public CommandPalette Commands(params IEnumerable<Command> commands) { _commands.AddRange(commands); return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public CommandPalette OnOpenChange(Func<bool, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with false when the palette asks to close (Escape, outside click, command run).</summary>
    /// <remarks>The palette stays open until the app passes <c>open: false</c>.</remarks>
    /// <param name="handler">Runs on the UI thread with false, the window and the app. A later call replaces it.</param>
    /// <returns>This palette, for chaining.</returns>
    public CommandPalette OnOpenChange(Action<bool, Window, App> handler) { _onOpenChange = handler; return this; }
    /// <summary>Query placeholder.</summary>
    /// <remarks>The value is read once, when the palette first renders and creates its query input; later values are
    /// ignored.</remarks>
    /// <param name="text">The placeholder (default "Type a command or search…").</param>
    /// <returns>This palette, for chaining.</returns>
    public CommandPalette Placeholder(string text) { _placeholder = text; return this; }

    /// <summary>
    /// Match score of query against text (higher is better), or null when it does not match: exact prefix &gt; word-start
    /// initials/prefix &gt; substring &gt; in-order subsequence. Case-insensitive.
    /// </summary>
    internal static int? Score(string query, string text)
    {
        query = query.Trim();
        if (query.Length == 0) return 0;
        var q = query.ToLowerInvariant(); var s = text.ToLowerInvariant();
        if (s.StartsWith(q, StringComparison.Ordinal)) return 1000 - s.Length;
        int ix = s.IndexOf(q, StringComparison.Ordinal);
        if (ix > 0 && !char.IsLetterOrDigit(s[ix - 1])) return 800 - ix;
        // Word initials ("of" -> "Open File").
        var initials = new string(s.Where((c, i) => char.IsLetterOrDigit(c) && (i == 0 || !char.IsLetterOrDigit(s[i - 1]))).ToArray());
        if (initials.StartsWith(q, StringComparison.Ordinal)) return 700 - s.Length;
        if (ix >= 0) return 600 - ix;
        int qi = 0, gaps = 0, last = -1;
        for (int i = 0; i < s.Length && qi < q.Length; i++)
            if (s[i] == q[qi]) { if (last >= 0) gaps += i - last - 1; last = i; qi++; }
        return qi == q.Length ? 300 - gaps : null;
    }

    /// <summary>Commands matching query, best first (stable for equal scores).</summary>
    internal static List<Command> Filter(IReadOnlyList<Command> commands, string query)
        // Keyword matches rank 100 below title matches. A missing match stays int.MinValue (subtracting from it would wrap around to
        // a huge score and rank every command with non-matching keywords first).
        => commands.Select((c, i) => (c, i, s: Math.Max(Score(query, c.Title) ?? int.MinValue,
                c.KeywordText is { } k && Score(query, k) is { } ks ? ks - 100 : int.MinValue)))
            .Where(x => x.s > int.MinValue).OrderByDescending(x => x.s).ThenBy(x => x.i).Select(x => x.c).ToList();

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        CommandPaletteActions.EnsureBindings(cx);
        var st = KitState.Get(window, _id, () => new PaletteState(cx));
        var query = st.Query;
        var input = query.Read(cx);
        input.Placeholder = _placeholder;
        if (!_open)
        {
            if (st.WasOpen)
            {
                st.WasOpen = false;
                var weak = query.Downgrade();
                cx.Defer(app => weak.TryUpdate(app, (ti, c) => ti.SetText("", c)));
            }
            return Ui.Empty();
        }
        st.WasOpen = true;
        var text = input.Text;
        if (text != st.LastQuery) { st.LastQuery = text; st.Highlight = 0; }
        var matches = Filter(_commands, text);
        if (st.Highlight >= matches.Count) st.Highlight = Math.Max(0, matches.Count - 1);
        var id = _id; var onOpenChange = _onOpenChange;
        OverlayRequest? req = null;
        void Close(Window w, App app) => onOpenChange?.Invoke(false, w, app);
        void RunAt(int i, Window w, App app)
        {
            if (i < 0 || i >= matches.Count) return;
            var cmd = matches[i];
            var ret = st.Scope?.FocusBeforeMount;
            Close(w, app);
            cmd.Run?.Invoke(w, app);
            if (cmd.BoundAction is { } a) { if (ret is not null) ret.DispatchAction(a, w, app); else w.DispatchAction(a, app); }
        }
        req = Overlays.Request(window, new OverlayRequest
        {
            Key = id,
            FullWindow = true,
            Build = (w, app) =>
            {
                var t = app.KitTheme();
                var c = t.Colors;
                var vp = w.ViewportSize;
                var queryFocus = query.Read(app).FocusHandle;
                var list = Ui.Div().Id(new ElementId(id.ToString() + ":list")).Role(AccessibilityRole.List).AriaLabel("Commands").Flex().FlexCol().P(4).MaxH(Length.Rems(20)).OverflowYScroll();
                string? lastGroup = null;
                for (int i = 0; i < matches.Count; i++)
                {
                    var cmd = matches[i]; int ix = i;
                    if (cmd.GroupName is { } g && g != lastGroup)
                        list.Child(Ui.Div().Px(8).Pt(8).Pb(4).TextSize(t.Typography.Xs).FontWeight(t.Typography.Semibold).TextColor(c.MutedForeground).Child(g));
                    lastGroup = cmd.GroupName;
                    var row = Ui.Div().Id(new ElementId(id.ToString() + ":cmd:" + i)).Flex().FlexRow().ItemsCenter().Gap(8).Px(8).H(Length.Rems(2.25f))
                        .Rounded(t.Radius.Sm).TextSize(t.Typography.Sm)
                        .Child(Ui.Div().Flex1().Child(cmd.Title))
                        // Focus stays in the query field; the highlighted row is its active descendant (reported as the focused
                        // node while the query has focus) and selected.
                        .Role(AccessibilityRole.ListItem).AriaLabel(cmd.Title)
                        .AriaSelected(ix == st.Highlight).AriaActiveDescendantFor(queryFocus, ix == st.Highlight).AriaPositionInSet(ix + 1, matches.Count)
                        .OnMouseMove((_, w2, _) => { if (st.Highlight != ix) { st.Highlight = ix; w2.Refresh(); } })
                        .OnClick((_, w2, a2) => RunAt(ix, w2, a2));
                    var sc = cmd.ShortcutText is { } s ? KeyDisplay.Format(s) : cmd.BoundAction is { } act ? KeyDisplay.ForAction(app, act) : null;
                    var keys = cmd.ShortcutText ?? (cmd.BoundAction is { } act2 ? KeyDisplay.BindingFor(app, act2) : null);
                    if (keys is not null) row.AriaKeyShortcuts(keys);
                    if (cmd.GroupName is { } groupName) row.AriaDescription(groupName);
                    if (sc is not null) row.Child(Ui.Div().TextSize(t.Typography.Xs).TextColor(c.MutedForeground).Child(sc));
                    if (ix == st.Highlight) row.Bg(c.Accent);
                    list.Child(row);
                }
                if (matches.Count == 0) list.Child(Ui.Div().P(Length.Rems(1.5f)).TextColor(c.MutedForeground).TextSize(t.Typography.Sm).Child("No results."));
                var panel = KitStyle.PopoverSurface(Ui.Div(), t).Id(new ElementId(id.ToString() + ":panel")).Occlude().Rounded(t.Radius.Xl)
                    .Flex().FlexCol().W(Length.Rems(36)).MaxW(vp.Width - 32).KeyContext("KitCommandPalette")
                    .Role(AccessibilityRole.Dialog).AriaLabel("Command palette")
                    .DismissableLayer((_, w2, a2) => Close(w2, a2), outsideClick: false, layerIndex: req!.Index)
                    .OnAction<CommandPaletteActions.Next>((_, w2, _) => { if (matches.Count > 0) { st.Highlight = (st.Highlight + 1) % matches.Count; w2.Refresh(); } })
                    .OnAction<CommandPaletteActions.Prev>((_, w2, _) => { if (matches.Count > 0) { st.Highlight = (st.Highlight - 1 + matches.Count) % matches.Count; w2.Refresh(); } })
                    .OnAction<CommandPaletteActions.Run>((_, w2, a2) => RunAt(st.Highlight, w2, a2))
                    .Child(Ui.Div().Flex().FlexRow().ItemsCenter().Gap(8).H(Length.Rems(3)).Px(Length.Rems(0.75f)).BorderB(1).BorderColor(c.Border)
                        .Child(Ui.Div().TextColor(c.MutedForeground).Child("⌕"))
                        .Child(Ui.Div().Flex1().Child(query)))
                    .Child(list);
                KitState.RegisterFocusable(query.Read(app).FocusHandle);
                return Ui.Div().Id(new ElementId(id.ToString() + ":scrim")).W(vp.Width).H(vp.Height).Occlude().Bg(KitColor.Fade(c.Overlay, 0.5f))
                    .Flex().FlexCol().ItemsCenter().Pt(vp.Height * 0.15f)
                    .OnMouseDown(MouseButton.Left, (_, w2, a2) => Close(w2, a2))
                    .Child(new FocusScope(new ElementId(id.ToString() + ":scope"), panel).Trap().AutoFocus().Restore().InitialFocus(query.Read(app).FocusHandle).OnState((s, _, _) => st.Scope = s));
            },
        });
        return Ui.Empty();
    }
}
