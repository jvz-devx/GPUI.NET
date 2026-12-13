using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Examples;
using Gpx.Styling;
using static Gpx.Ui;

namespace KitGalleryExample;

public sealed record OpenPalette : IAction;

/// <summary>One card per component group; all values are owned here and passed into Kit components.</summary>
public sealed class GalleryView : IRender<GalleryView>
{
    [Preview("Buttons", Width = 420, Height = 200)]
    static IIntoElement Buttons(Window window, App app) =>
        Card(app.KitTheme(), "Publish changes", "Only the selected changes will be published.",
            Row(Kit.Button("Cancel").Outline(), Kit.Button("Publish").Primary()));

    [Preview("Busy", Width = 360, Height = 200, Theme = ThemeAppearance.Dark)]
    static IIntoElement BusyButtons(Window window, App app) =>
        Card(app.KitTheme(), "Publishing changes", "Keep this window open.",
            Row(Kit.Button("Publishing...").Disabled()));

    internal static WindowHandle<GalleryView> Open(App cx, Size? size = null, bool focus = true)
    {
        cx.BindKeys(new KeyBinding("secondary-k", new OpenPalette(), "KitGallery"));
        return cx.OpenWindow(new WindowOptions
        {
            Title = "Gpx Kit Gallery", Bounds = new Bounds(new Point(100, 70), size ?? new Size(1120, 820)),
            Focus = focus,
            BackgroundColor = Gpx.Styling.Theme.Light.Colors.Surface
        }, (window, app) => app.New<GalleryView>(c => new GalleryView(window, c)));
    }

    public static GalleryView? Current { get; private set; }

    /// <summary>Also the accessible name; the binding is read from the keymap.</summary>
    public static string PaletteButtonLabel(App cx) => KeyDisplay.ForAction(cx, new OpenPalette()) is { } k ? "Search commands  " + k : "Search commands";

    public const int RowCount = 10_000;
    static readonly string[] s_first = ["Ada", "Grace", "Alan", "Edsger", "Barbara", "Donald", "Margaret", "Ken", "Frances", "John"];
    static readonly string[] s_roles = ["Engineer", "Designer", "Researcher", "Manager", "Writer"];

    readonly Entity<TextInput> _name, _email, _notes;
    public bool Dark, Notifications = true, Terms, DialogOpen, PaletteOpen;
    public string Tab = "account", Plan = "pro";
    public string? Density = "comfortable";
    public double Volume = 40;
    public bool Busy;
    public bool Autosave = true;
    public double Quantity = 3;
    public DateOnly? Due;
    public string Status = "Ready.";
    public int DialogOpens;
    internal readonly ScrollHandle BodyScroll = new();
    public readonly DataGridState<int> Grid = new();
    public readonly TreeState<string> Files = new();
    public readonly ListBoxState<int> Names = new();
    static readonly Dictionary<string, string[]> s_tree = new()
    {
        ["src"] = ["Gpx.Kit", "Gpx.Components"], ["Gpx.Kit"] = ["Base", "Components", "Kit.cs"], ["Base"] = ["FocusScope.cs", "Overlay.cs"],
        ["Components"] = ["Button.cs", "DataGrid.cs", "Tree.cs"], ["Gpx.Components"] = ["TextInput.cs", "Grid.cs"], ["docs"] = ["KIT.md"],
    };
    static IReadOnlyList<string> TreeChildren(string node) => s_tree.TryGetValue(node, out var kids) ? kids : [];
    readonly string[] _names = new string[RowCount];
    readonly string[] _roles = new string[RowCount];
    readonly int[] _scores = new int[RowCount];
    List<int> _order;
    IGridRows<int> _rows;
    bool _sortedByScore;
    string _accent = "Neutral", _shape = "Soft";
    bool _compact, _motion = true;
    readonly KitAnchor _themeSwitch = new();
    ThemeReveal? _reveal;
    internal TimeSpan PulseDuration => _reveal is null ? TimeSpan.Zero : ThemeReveal.Duration;

    public GalleryView(Window window, Context<GalleryView> cx)
    {
        Current = this;
        cx.OnRelease((self, _) => self.EndReveal());
        cx.SetKitThemeOverride(GalleryTheme);
        _name = TextInput.New(cx, "", "Ada Lovelace");
        _email = TextInput.New(cx, "", "ada@example.com");
        _notes = TextInput.NewMultiLine(cx, "", "Notes wrap at the field's width");
        for (int i = 0; i < RowCount; i++)
        {
            _names[i] = s_first[i % s_first.Length] + " " + (i + 1);
            _roles[i] = s_roles[(i * 7) % s_roles.Length];
            _scores[i] = (i * 7919) % 1000;
        }
        _order = Enumerable.Range(0, RowCount).ToList();
        _rows = GridRows.From(_order);
        Files.Expanded.Add("src");
        Files.Expanded.Add("Gpx.Kit");
    }

    public IGridRows<int> Rows => _rows;

    void SetStatus(string s, Window w) { Status = s; w.Refresh(); }

    void SetDark(bool dark, Window window, App app)
    {
        if (Dark == dark) return;
        // Capture the composite before retiring an interrupted reveal. Its last visible
        // frame becomes the starting point if the user switches back mid-transition.
        var previous = !app.ReduceMotion && app.KitTheme().MotionDuration > TimeSpan.Zero
            ? window.CaptureFrame() : null;
        EndReveal();
        if (previous is not null && _themeSwitch.Bounds is { } toggle)
        {
            var origin = !window.LastInputWasKeyboard && toggle.Contains(window.MousePosition)
                ? window.MousePosition : new Point(toggle.Left + 18, toggle.Center.Y);
            _reveal = new ThemeReveal(app, previous, origin, window.ScaleFactor);
        }
        Dark = dark;
        app.SetKitAppearance(dark ? ThemeAppearance.Dark : ThemeAppearance.Light);
        SetStatus(dark ? "Dark theme." : "Light theme.", window);
    }

    void EndReveal()
    {
        _reveal?.Dispose();
        _reveal = null;
    }

    // Equivalent to animating clip-path: circle() on the new view. The new UI is
    // already interactive; only the pixels outside the circle show the previous frame.
    sealed class ThemeReveal : IDisposable
    {
        internal static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(500);
        readonly RgbaImage _previous;
        readonly SurfaceSource _overlay;
        readonly Point _origin;
        readonly float _reach;
        readonly TimeSpan _start;

        internal ThemeReveal(App app, RgbaImage previous, Point origin, float scale)
        {
            _previous = previous;
            _origin = origin * scale;
            _reach = float.Hypot(Math.Max(_origin.X, previous.Width - _origin.X),
                                 Math.Max(_origin.Y, previous.Height - _origin.Y));
            _overlay = SurfaceSource.Create(app);
            _overlay.Resized += OnFirstPaint;
            _start = app.Now;
        }

        public void Dispose() => _overlay.Dispose();

        internal bool Finished(Window window, App app) =>
            app.Now - _start >= Duration || app.ReduceMotion ||
            MathF.Round(window.ViewportSize.Width * window.ScaleFactor) != _previous.Width ||
            MathF.Round(window.ViewportSize.Height * window.ScaleFactor) != _previous.Height;

        // CSS cubic-bezier(.4, 0, .2, 1): solve x(u) for time, then sample y(u).
        static float Ease(float time)
        {
            float lo = 0, hi = 1;
            for (int i = 0; i < 14; i++)
            {
                float u = (lo + hi) / 2;
                float x = u * (1.2f + u * (-1.8f + 1.6f * u));
                if (x < time) lo = u; else hi = u;
            }
            return lo * lo * (3 - 2 * lo);
        }

        void OnFirstPaint(SurfaceSource source, IntSize size) => Upload(0);

        internal void Paint(Bounds bounds, bool _, Window window, App app)
        {
            if (_overlay.Size.Width > 0) Upload(_reach * Ease((float)((app.Now - _start) / Duration)));
            window.PaintSurface(bounds, Corners.Zero, _overlay);
        }

        void Upload(float radius)
        {
            if (_overlay.TryBeginFrame() is not { } frame) return;
            if (frame.Size.Width != _previous.Width || frame.Size.Height != _previous.Height)
            {
                frame.Cancel();
                return;
            }

            // One horizontal cut per row. Reuse the surface buffers and copy only
            // the parts of the old image that are still visible.
            int width = frame.Size.Width;
            var pixels = frame.Pixels;
            for (int y = 0; y < frame.Size.Height; y++)
            {
                var old = _previous.Pixels.AsSpan(y * width * 4, width * 4);
                var row = pixels.Slice(y * width * 4, width * 4);
                float dy = y + 0.5f - _origin.Y;
                float squared = radius * radius - dy * dy;
                if (squared <= 0) { old.CopyTo(row); continue; }
                float half = MathF.Sqrt(squared);
                int left = Math.Clamp((int)MathF.Round(_origin.X - half), 0, width) * 4;
                int right = Math.Clamp((int)MathF.Round(_origin.X + half), 0, width) * 4;
                old[..left].CopyTo(row);
                row[left..right].Clear();
                old[right..].CopyTo(row[right..]);
            }
            frame.Submit();
        }
    }

    KitTheme GalleryTheme(KitTheme source)
    {
        var t = KitTheme.Neutral(source);
        bool dark = t.Appearance == ThemeAppearance.Dark;
        var primary = _accent switch
        {
            "Blue" => Rgba.FromRgb(dark ? 0x93c5fdU : 0x1d4ed8U),
            "Rose" => Rgba.FromRgb(dark ? 0xfda4afU : 0xbe123cU),
            "Green" => Rgba.FromRgb(dark ? 0x86efacU : 0x15803dU),
            _ => t.Colors.Primary,
        };
        return t with
        {
            Colors = t.Colors with { Primary = primary, Ring = _accent == "Neutral" ? t.Colors.Ring : primary },
            Radius = _shape switch
            {
                "Square" => new KitRadius { Sm = 0, Md = 0, Lg = 0, Xl = 0 },
                "Round" => new KitRadius { Sm = 6, Md = 18, Lg = 18, Xl = 24 },
                _ => t.Radius,
            },
            Spacing = t.Spacing with { Md = Length.Px(_compact ? 9 : 12), Lg = Length.Px(_compact ? 16 : 24) },
            ControlHeight = Length.Px(_compact ? 30 : 36),
            MotionDuration = _motion ? t.MotionDuration : TimeSpan.Zero,
        };
    }

    Div Customize(KitTheme t)
    {
        void Apply(App app) => app.SetKitThemeOverride(GalleryTheme);
        Div Choices(string current, string[] options, Action<string> select) =>
            Row(options.Select(label => Kit.Button(label).Small().Variant(label == current ? ButtonVariant.Primary : ButtonVariant.Outline)
                .OnClick((_, _, app) => { select(label); Apply(app); })).ToArray());
        return Div().Flex().FlexCol().W(340).Gap(12)
            .Child(Div().FontWeight(t.Typography.Semibold).TextSize(t.Typography.Base).Child("Customize"))
            .Child(KitStyle.Muted(Div(), t).Child("Color"))
            .Child(Choices(_accent, ["Neutral", "Blue", "Rose", "Green"], v => _accent = v))
            .Child(KitStyle.Muted(Div(), t).Child("Radius"))
            .Child(Choices(_shape, ["Square", "Soft", "Round"], v => _shape = v))
            .Child(Row(Kit.Switch("compact", _compact).Label("Compact").OnChange((v, _, app) => { _compact = v; Apply(app); }),
                Kit.Switch("motion", _motion).Label("Motion").OnChange((v, _, app) => { _motion = v; Apply(app); })))
            .Child(Kit.Button("Reset to defaults").Outline().FullWidth().OnClick((_, _, app) =>
            {
                _accent = "Neutral"; _shape = "Soft"; _compact = false; _motion = true; Apply(app);
            }));
    }

    static Div Card(KitTheme t, string title, string description, params IIntoElement[] content)
    {
        var c = t.Colors;
        var card = Div().Flex().FlexCol().Gap(16).P(t.Spacing.Lg).Rounded(t.Radius.Xl).Border(1).BorderColor(c.Border).Bg(c.Card).TextColor(c.CardForeground)
            .Shadow(new BoxShadow(Rgba.Black.WithAlpha(0.06f), new Point(0, 1), 3))
            .Child(Div().Flex().FlexCol().Gap(4)
                .Child(Div().TextSize(t.Typography.Base).FontWeight(t.Typography.Semibold).Child(title))
                .Child(Div().TextColor(c.MutedForeground).Child(description)));
        foreach (var e in content) card.Child(e);
        return card;
    }

    static Div Row(params IIntoElement[] items)
    {
        var d = Div().Flex().FlexRow().FlexWrap().ItemsCenter().Gap(8);
        foreach (var i in items) d.Child(i);
        return d;
    }

    public IIntoElement Render(Window window, Context<GalleryView> cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;

        var header = Div().Flex().FlexRow().ItemsCenter().JustifyBetween().Px(Length.Rems(1.5f)).H(Length.Rems(3.5f)).BorderB(1).BorderColor(c.Border).Bg(c.Background)
            .Child(Div().Flex().FlexRow().ItemsCenter().Gap(10)
                .Child(Div().TextSize(t.Typography.Lg).FontWeight(t.Typography.Semibold).Child("Gpx Kit"))
                .Child(Div().TextColor(c.MutedForeground).Child("Components")))
            .Child(Div().Flex().FlexRow().ItemsCenter().Gap(16)
                .Child(Kit.Popover("customize", "Customize").Variant(ButtonVariant.Outline).Content(() => Customize(t)))
                .Child(Kit.Button(PaletteButtonLabel(cx)).Outline().Small().Id("palette-button").OnClick((_, w, _) => { PaletteOpen = true; w.Refresh(); }))
                .Child(Probe.Wrap("dark-switch", Kit.Switch("dark", Dark).Label("Dark").OnChange(SetDark).AnchoredBy(_themeSwitch))));

        var buttons = Card(t, "Buttons", "Choose a style and size for each action.",
            Row(Probe.Wrap("btn-primary", Kit.Button("Primary").OnClick((_, w, _) => SetStatus("Primary clicked.", w))),
                Kit.Button("Secondary").Secondary(), Kit.Button("Outline").Outline(), Kit.Button("Ghost").Ghost(),
                Probe.Wrap("btn-destructive", Kit.Button("Delete").Destructive())),
            Row(Kit.Button("Small").Small(), Kit.Button("Medium"), Kit.Button("Large").Large(), Kit.Button("Disabled").Disabled(), Kit.Button("Link").Link()));

        var form = Card(t, "Profile", "Manage your account details and preferences.",
            Kit.TextField(_name).Label("Name").Description("Shown on your profile."),
            Kit.TextField(_email).Label("Email").Error(_email.Read(cx).Text is { Length: > 0 } e && !e.Contains('@') ? "Enter a valid email address." : null),
            Row(Kit.Checkbox("terms", Terms).Label("Accept terms").Description("Required to continue.").OnChange((v, w, _) => { Terms = v; w.Refresh(); })),
            Row(Kit.Switch("notify", Notifications).Label("Notifications").OnChange((v, w, _) => { Notifications = v; w.Refresh(); }),
                Kit.Select("plan", Plan).AriaLabel("Plan").Option("free", "Free").Option("pro", "Pro").Option("team", "Team").Option("ent", "Enterprise", disabled: true)
                    .Width(Length.Rems(10)).OnChange((v, w, _) => { Plan = v; SetStatus("Plan: " + v, w); })));

        var tabs = Card(t, "Tabs", "Arrow keys move and select; one tab stop.",
            Kit.Tabs("tabs", Tab).AriaLabel("Account settings").Tab("account", "Account").Tab("password", "Password").Tab("team", "Team").Tab("billing", "Billing", disabled: true)
                .OnChange((v, w, _) => { Tab = v; w.Refresh(); })
                .Content(v => Div().P(12).TextColor(c.MutedForeground).Child(v switch
                {
                    "account" => "Make changes to your account here.",
                    "password" => "Change your password here.",
                    _ => "Invite people to your team.",
                })));

        var tree = Card(t, "Tree", "Virtualized. Up/Down, Right expands, Left collapses, letters jump.",
            Kit.Tree("files", Files, ["src", "docs", "README.md"], TreeChildren, n => n).AriaLabel("Files").Height(Length.Rems(10))
                .OnActivate((n, w, _) => SetStatus("Opened " + n, w)));

        var choices = Card(t, "Choices and ranges", "RadioGroup, Slider (arrows, Page Up/Down, Home/End, drag), NumericUpDown, DatePicker and ProgressBar.",
            Kit.RadioGroup("density", Density).AriaLabel("Density")
                .Option("compact", "Compact", "More rows on screen.").Option("comfortable", "Comfortable").Option("spacious", "Spacious", disabled: true)
                .OnChange((v, w, _) => { Density = v; SetStatus("Density: " + v, w); }),
            Kit.Slider("volume", Volume).AriaLabel("Volume").Step(5).ValueText(v => v + " %").OnChange((v, w, _) => { Volume = v; SetStatus("Volume: " + v, w); }),
            Kit.NumericUpDown("quantity", Quantity).Range(1, 99).AriaLabel("Quantity")
                .OnChange((v, w, _) => { Quantity = v; SetStatus("Quantity: " + v, w); }),
            Kit.DatePicker("due", Due).AriaLabel("Due date")
                .OnChange((d, w, _) => { Due = d; SetStatus("Due: " + d.ToString("O"), w); }),
            Kit.ProgressBar("progress", Volume).AriaLabel("Progress"),
            Row(Kit.Switch("busy", Busy).Label("Indeterminate").OnChange((v, w, _) => { Busy = v; w.Refresh(); })),
            Busy ? Kit.ProgressBar("sync", null).AriaLabel("Syncing") : (IIntoElement)Div());

        var sections = Card(t, "Expander", "Click, Enter or Space on a header shows or hides its content.",
            Kit.Expander("general", "General").Description("Name and language").DefaultOpen()
                .Content(() => Kit.Checkbox("autosave", Autosave).Label("Save automatically").OnChange((v, w, _) => { Autosave = v; w.Refresh(); })),
            Kit.Expander("advanced", "Advanced").Content(() => Div().Flex().FlexCol().Gap(6)
                    .Child(Div().TextColor(c.MutedForeground).Child("Built only while the section is open. The notes field soft-wraps."))
                    .Child(Kit.TextArea(_notes).AriaLabel("Notes").Height(Length.Rems(6))))
                .OnOpenChange((v, w, _) => SetStatus(v ? "Advanced opened" : "Advanced closed", w)));

        var overlays = Card(t, "Overlays", "Preview dialogs, menus and notifications.",
            Row(Probe.Wrap("open-dialog", Kit.Button("Open dialog").Outline().Id("open-dialog").OnClick((_, w, _) => { DialogOpen = true; DialogOpens++; w.Refresh(); })),
                Probe.Wrap("file-menu", Kit.DropdownMenu("file-menu", "File").Variant(ButtonVariant.Outline).Items(
                    Kit.MenuLabel("File"),
                    Kit.MenuItem("New file").Shortcut("secondary-n").OnSelect((w, _) => SetStatus("Menu: New file", w)),
                    Kit.MenuItem("Open…").Shortcut("secondary-o").OnSelect((w, _) => SetStatus("Menu: Open", w)),
                    Kit.MenuSeparator(),
                    Kit.MenuItem("Delete").Destructive().OnSelect((w, _) => SetStatus("Menu: Delete", w)))),
                Kit.Popover("popover", "Popover").Variant(ButtonVariant.Outline).Content(() => Div().Flex().FlexCol().Gap(6).W(Length.Rems(14))
                    .Child(Div().FontWeight(t.Typography.Medium).Child("Dimensions"))
                    .Child(Div().TextColor(c.MutedForeground).Child("Set the dimensions for the layer."))),
                Kit.Tooltip("tip", Kit.Button("Hover me").Ghost(), "This is a tooltip")),
            Row(
                Kit.Button("Show toast").Secondary().OnClick((_, _, app) => app.ShowToast("Saved", "Your changes were saved."))),
            Kit.ContextMenu("ctx", Div().H(Length.Rems(4)).Flex().ItemsCenter().JustifyCenter().Rounded(t.Radius.Md).Border(1).BorderColor(c.Border)
                    .TextColor(c.MutedForeground).Child("Right-click here"))
                .AriaLabel("Context menu area")
                .Items(Kit.MenuItem("Back").OnSelect((w, _) => SetStatus("Context: Back", w)), Kit.MenuItem("Reload").OnSelect((w, _) => SetStatus("Context: Reload", w))));

        var grid = Card(t, "People", $"{RowCount:N0} rows. Select a row and press Enter to edit.",
            Row(Probe.Wrap("sort", Kit.Button(_sortedByScore ? "Original order" : "Sort by score").Small().Outline().Id("sort").OnClick((_, w, _) =>
            {
                _sortedByScore = !_sortedByScore;
                _order = _sortedByScore ? Enumerable.Range(0, RowCount).OrderByDescending(i => _scores[i]).ToList() : Enumerable.Range(0, RowCount).ToList();
                _rows = GridRows.From(_order);
                SetStatus(_sortedByScore ? "Sorted by score (selection kept)." : "Original order.", w);
            }))),
            Probe.Wrap("grid", Kit.DataGrid("people", Grid, _rows).AriaLabel("People").Height(Length.Rems(18))
                .Column("#", k => (k + 1).ToString(), col => col.Width(64).RightAligned())
                .Column("Name", k => _names[k], col => col.Width(170).Editable((k, text, w, _) => { _names[k] = text; SetStatus("Renamed row " + (k + 1), w); }))
                .Column("Role", k => _roles[k], col => col.Width(120))
                .Column("Score", k => _scores[k].ToString(), col => col.Width(80).RightAligned())));

        var listBox = Card(t, "ListBox", $"{RowCount:N0} items, virtualized, multiple selection: Shift extends, Ctrl/Cmd toggles, Ctrl/Cmd+A selects all.",
            Kit.ListBox("names", Names, _order, k => _names[k]).AriaLabel("Names").SelectionMode(ListBoxSelectionMode.Multiple).Height(Length.Rems(12))
                .OnSelectionChange((sel, w, _) => SetStatus(sel.Count + " selected", w))
                .OnActivate((k, w, _) => SetStatus("Opened " + _names[k], w)));

        Div PaneText(string text) => Div().P(Length.Rems(0.75f)).TextColor(c.MutedForeground).TextSize(t.Typography.Sm).Child(text);
        var splitter = Card(t, "Splitter", "Drag a handle, or Tab to it and use the arrow keys, Home and End. The right pane holds a stacked splitter.",
            Div().H(Length.Rems(12)).Border(1).BorderColor(c.Border).Rounded(t.Radius.Md).OverflowHidden().Child(
                Kit.Splitter("split-main", PaneText("Sidebar (at least 96 px)"),
                        Kit.Splitter("split-side", PaneText("Editor"), PaneText("Terminal")).Vertical().DefaultSplit(0.6).MinSizes(40, 40)
                            .AriaLabel("Resize terminal"))
                    .DefaultSplit(0.3).MinSizes(96, 160).AriaLabel("Resize sidebar")
                    .OnSplitChange((v, w, _) => SetStatus($"Sidebar: {v:P0}", w))));

        var body = Div().Id("scroll").Flex1().OverflowYScroll().TrackScroll(BodyScroll).P(Length.Rems(1.5f))
            .Child(Div().Flex().FlexRow().ItemsStart().Gap(Length.Rems(1.5f))
                .Child(Div().Flex1().Flex().FlexCol().Gap(Length.Rems(1.5f)).Child(buttons).Child(form).Child(tabs).Child(tree).Child(choices).Child(sections))
                .Child(Div().Flex1().Flex().FlexCol().Gap(Length.Rems(1.5f)).Child(overlays).Child(grid).Child(listBox).Child(splitter)));

        var footer = Div().Flex().FlexRow().ItemsCenter().Px(Length.Rems(1.5f)).H(Length.Rems(2)).BorderT(1).BorderColor(c.Border).Bg(c.Background)
            .TextSize(t.Typography.Xs).TextColor(c.MutedForeground).Child(Status);

        var dialog = Kit.Dialog("dialog", DialogOpen).Title("Edit profile").Description("Make changes to your profile. Click save when you're done.")
            .Footer(Kit.Button("Cancel").Outline().Id("dialog-cancel").OnClick((_, w, _) => { DialogOpen = false; SetStatus("Dialog cancelled.", w); }),
                    Kit.Button("Save changes").Id("dialog-save").OnClick((_, w, _) => { DialogOpen = false; SetStatus("Profile saved.", w); }))
            .OnOpenChange((v, w, _) => { DialogOpen = v; SetStatus(v ? "Dialog open." : "Dialog dismissed.", w); });

        var palette = Kit.CommandPalette("palette", PaletteOpen)
            .Commands(
                Kit.Command("Open dialog").Group("Actions").OnRun((w, _) => { DialogOpen = true; DialogOpens++; w.Refresh(); }),
                Kit.Command("Show toast").Group("Actions").Keywords("notify message").OnRun((w, app) => { app.ShowToast("Hello from the palette"); SetStatus("Toast from palette.", w); }),
                Kit.Command("Toggle dark theme").Group("Appearance").Keywords("theme light").OnRun((w, app) => SetDark(!Dark, w, app)),
                Kit.Command("Sort grid by score").Group("Data").OnRun((w, _) =>
                {
                    _sortedByScore = true;
                    _order = Enumerable.Range(0, RowCount).OrderByDescending(i => _scores[i]).ToList();
                    _rows = GridRows.From(_order);
                    SetStatus("Sorted by score (selection kept).", w);
                }))
            .OnOpenChange((v, w, _) => { PaletteOpen = v; w.Refresh(); });

        var gallery = Div().Id("gallery").KeyContext("KitGallery").Size(Length.Full).Flex().FlexCol()
            .OnAction<OpenPalette>((_, w, _) => { PaletteOpen = true; w.Refresh(); })
            .Child(header).Child(body).Child(footer).Child(dialog).Child(palette);
        if (_reveal is { } reveal)
        {
            if (reveal.Finished(window, cx) || t.MotionDuration <= TimeSpan.Zero) EndReveal();
            else
            {
                window.RequestAnimationFrame();
                gallery.Child(Canvas(static (_, _, _) => false, reveal.Paint).Absolute().Left(0).Top(0).SizeFull());
            }
        }
        return Probe.Wrap("root", Kit.Root(gallery));
    }
}
