using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Headless;
using static Gpx.Ui;

namespace Gpx.HeadlessBench.Suites;

/// <summary>
/// Gpx.Kit widgets in a 1920x1400 window. The dense panel holds 476 widgets: 140 buttons, 60 checkboxes, 60 switches,
/// 40 text fields, 16 tab lists (80 tabs), 30 selects, 20 dropdown menus, 20 tooltips, 20 popovers, 30 cards and 40 badges.
/// Kit has no badge or list type, so the badges are pills built from theme tokens and the list rows are the DataGrid
/// (10,000 rows, 12 columns) and Tree (10 trees of 120 roots) widgets. The Kit clock follows the headless dispatcher.
/// </summary>
static class KitSuite
{
    static readonly Size WindowSize = new(1920, 1400);
    const int Max = 1200;
    static readonly string[] Labels = Sample.Labels("Item ", Max);
    // The first badge's label by tick. The lengths differ because the headless text system draws every glyph as the same
    // box at a fixed advance: two labels of one length make the same frame.
    static readonly string[] TickLabels = ["Item 1100", "Item 1100 +", "Item 1100 ++", "Item 1100 +++"];
    static readonly ElementId[] Ids = MakeIds();
    static readonly Action<ClickEvent, Window, App> NoClick = static (_, _, _) => { };
    static readonly Action<bool, Window, App> NoToggle = static (_, _, _) => { };
    static readonly Action<string, Window, App> NoChoice = static (_, _, _) => { };
    static readonly Action<Window, App> NoSelect = static (_, _) => { };
    static readonly Func<IIntoElement> PopoverBody = static () => Div().W(120).Child("Popover body");

    static ElementId[] MakeIds()
    {
        var ids = new ElementId[Max];
        for (int i = 0; i < Max; i++) ids[i] = new ElementId("w" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return ids;
    }

    public static IEnumerable<Scenario> Scenarios()
    {
        yield return new Scenario("kit", "dense-panel-full-frame", () =>
        {
            var host = Host.Open(Panel, quads: 400, glyphs: 2000);
            return host.Run(host.Stage.Refresh);
        });

        yield return new Scenario("kit", "dense-panel-paint", () =>
        {
            var host = Host.Open(Panel, quads: 400, glyphs: 2000);
            return host.Run(host.Stage.RefreshPaint);
        });

        yield return new Scenario("kit", "dense-panel-notify", () =>
        {
            var host = Host.Open(Panel, quads: 400, glyphs: 2000);
            return host.Run(host.Stage.NotifyRoot);
        });

        // Dark on odd steps, light on even: every widget resolves its tokens against the other theme and repaints.
        // The checksum is the dark frame.
        yield return new Scenario("kit", "dense-panel-theme-switch", () =>
        {
            var host = Host.Open(Panel, quads: 400, glyphs: 2000);
            var window = host.Stage.Window;
            int step = 0;
            Action<App> swap = app => { app.SetKitTheme((++step & 1) == 1 ? KitTheme.Dark : KitTheme.Light); window.Refresh(); };
            return host.Run(() => host.Stage.Update(swap), canonicalSteps: 1);
        });

        yield return new Scenario("kit", "data-grid-10k-rows-scroll", () =>
        {
            var state = new DataGridState<int>();
            var host = Host.Open(_ => Grid(state), quads: 20, glyphs: 1000);
            float position = 0; int direction = 1;
            Action<App> move = _ =>
            {
                if (position + direction * 37 is < 0 or > 200_000) direction = -direction;
                position += direction * 37;
                state.ScrollHandle.Offset = new Point(0, -position);
            };
            return host.Run(() => host.Stage.Update(move));
        });

        yield return new Scenario("kit", "trees-10x120-full-frame", () =>
        {
            var host = Host.Open(_ => Trees(), quads: 20, glyphs: 1000);
            return host.Run(host.Stage.Refresh);
        });
    }

    /// <summary>A Kit window: light theme, pinned clock, no caret blink, activated so focus-visible styling is live.</summary>
    sealed class Host
    {
        public required Stage Stage { get; init; }
        Func<TimeSpan>? _clock;
        TimeSpan? _blink;

        public static Host Open(Func<TestAppContext, Func<FnView, Window, Context<FnView>, IIntoElement>> build, int quads, int glyphs)
        {
            var clock = KitClock.Source;
            var blink = TextInput.DefaultBlinkInterval;
            var cx = TestAppContext.New(WindowSize, seed: Stage.Seed);
            try
            {
                TextInput.DefaultBlinkInterval = null;
                KitClock.Source = () => cx.Dispatcher.Now;
                cx.Update(app => app.SetKitTheme(KitTheme.Light));
                var stage = Stage.Open(cx, build(cx));
                cx.SimulateWindowActivation(true);
                cx.RunUntilParked();
                stage.Refresh();
                Expect.AtLeast(stage.Scene.Quads.Count, quads, "kit quads");
                Expect.AtLeast(stage.Scene.MonochromeSprites.Count, glyphs, "kit glyphs");
                return new Host { Stage = stage, _clock = clock, _blink = blink };
            }
            catch
            {
                KitClock.Source = clock;
                TextInput.DefaultBlinkInterval = blink;
                cx.Dispose();
                throw;
            }
        }

        public ScenarioRun Run(Action step, int canonicalSteps = 2) => Stage.Run(step, canonicalSteps, cleanup: () =>
        {
            KitClock.Source = _clock;
            TextInput.DefaultBlinkInterval = _blink;
        });
    }

    static Div Wrap() => Div().Id("panel").SizeFull().Flex().FlexRow().FlexWrap().ItemsStart().Gap(4).P(6).OverflowHidden();

    static Func<FnView, Window, Context<FnView>, IIntoElement> Panel(TestAppContext cx)
    {
        var inputs = cx.Update(app =>
        {
            var fields = new Entity<TextInput>[40];
            for (int i = 0; i < fields.Length; i++) fields[i] = TextInput.New(app, i % 3 == 0 ? "" : "value " + i.ToString(System.Globalization.CultureInfo.InvariantCulture), "Placeholder");
            return fields;
        });
        var items = new[]
        {
            Kit.MenuLabel("Section"), Kit.MenuItem("First").Shortcut("secondary-n").OnSelect(NoSelect), Kit.MenuItem("Second").OnSelect(NoSelect),
            Kit.MenuSeparator(), Kit.MenuItem("Delete").Destructive().OnSelect(NoSelect),
        };
        return (view, _, context) =>
        {
            var theme = context.KitTheme();
            var root = Wrap();
            for (int i = 1100; i < 1140; i++)
                root.Child(Div().Flex().ItemsCenter().H(20).Px(8).RoundedFull()
                    .Bg(i % 2 == 0 ? theme.Colors.Secondary : theme.Colors.Primary)
                    .TextColor(i % 2 == 0 ? theme.Colors.SecondaryForeground : theme.Colors.PrimaryForeground)
                    // The first badge's label grows with the tick, so a root notify changes the frame.
                    .TextSize(theme.Typography.Xs).FontWeight(theme.Typography.Medium).Child(i == 1100 ? TickLabels[view.Tick & 3] : Labels[i]));
            for (int i = 0; i < 140; i++)
                root.Child(Kit.Button(Labels[i]).Variant((ButtonVariant)(i % 6)).Size((KitSize)(i % 3)).Disabled(i % 10 == 9).OnClick(NoClick));
            for (int i = 200; i < 260; i++)
            {
                var box = Kit.Checkbox(Ids[i], i % 2 == 0).Label(Labels[i]).Disabled(i % 10 == 9).OnChange(NoToggle);
                if (i % 4 == 0) box.Description("More detail");
                root.Child(box);
            }
            for (int i = 300; i < 360; i++)
                root.Child(Kit.Switch(Ids[i], i % 2 == 0).Label(Labels[i]).Size(i % 3 == 0 ? KitSize.Small : KitSize.Medium).Disabled(i % 10 == 9).OnChange(NoToggle));
            for (int i = 0; i < inputs.Length; i++)
            {
                var field = Kit.TextField(inputs[i]).Label(Labels[400 + i]).Width(Length.Px(140)).Disabled(i % 10 == 9);
                if (i % 4 == 0) field.Description("Help text");
                if (i % 7 == 0) field.Error("Invalid");
                root.Child(field);
            }
            for (int i = 500; i < 516; i++)
                root.Child(Kit.Tabs(Ids[i], i % 2 == 0 ? "t1" : "t3").Tab("t0", "Zero").Tab("t1", "One").Tab("t2", "Two").Tab("t3", "Three").Tab("t4", "Four", disabled: true).OnChange(NoChoice));
            for (int i = 600; i < 630; i++)
                root.Child(Kit.Select(Ids[i], i % 3 == 0 ? null : "b").Option("a", "Alpha").Option("b", "Beta").Option("c", "Gamma", disabled: i % 5 == 0)
                    .Width(Length.Px(120)).Disabled(i % 10 == 9).OnChange(NoChoice));
            for (int i = 700; i < 720; i++) root.Child(Kit.DropdownMenu(Ids[i], Labels[i]).Disabled(i % 10 == 9).Items(items));
            for (int i = 800; i < 820; i++) root.Child(Kit.Tooltip(Ids[i], Kit.Button(Labels[i]).Ghost().Small(), "Tip for the control"));
            for (int i = 900; i < 920; i++) root.Child(Kit.Popover(Ids[i], Labels[i]).Content(PopoverBody));
            for (int i = 1000; i < 1030; i++)
                root.Child(KitStyle.PopoverSurface(Div(), theme).P(8).Flex().FlexCol().Gap(2).W(120)
                    .Child(KitStyle.Label(Labels[i]))
                    .Child(KitStyle.Muted(Div(), theme).Child("Muted detail")));
            return Kit.Root(root);
        };
    }

    static readonly string[] Cells = Sample.Labels("cell ", 200);
    static readonly Func<int, string>[] CellText = MakeCellText();
    static readonly Func<DataGridColumn<int>, DataGridColumn<int>> LeftColumn = static c => c.Width(150), RightColumn = static c => c.Width(150).RightAligned();

    static Func<int, string>[] MakeCellText()
    {
        var text = new Func<int, string>[12];
        for (int column = 0; column < text.Length; column++)
        {
            int c = column;
            text[column] = key => Cells[(key * 7 + c) % Cells.Length];
        }
        return text;
    }

    static Func<FnView, Window, Context<FnView>, IIntoElement> Grid(DataGridState<int> state)
    {
        var keys = new int[10_000];
        for (int i = 0; i < keys.Length; i++) keys[i] = i;
        var rows = GridRows.From(keys);
        return (_, _, _) =>
        {
            var grid = Kit.DataGrid("grid", state, rows).Height(Length.Px(1380)).AriaLabel("Bench grid");
            for (int column = 0; column < 12; column++) grid.Column(Labels[column], CellText[column], column % 3 == 2 ? RightColumn : LeftColumn);
            return Kit.Root(Div().Id("panel").SizeFull().P(6).Child(grid));
        };
    }

    static readonly string[] TreeRoots = Sample.Labels("node ", 120);
    static readonly string[] TreeKids = ["child a", "child b"];
    static readonly Func<string, IReadOnlyList<string>> TreeChildren = static node => node.EndsWith('0') ? TreeKids : [];
    static readonly Func<string, string> TreeLabel = static node => node;

    static Func<FnView, Window, Context<FnView>, IIntoElement> Trees()
    {
        var states = new TreeState<string>[10];
        for (int i = 0; i < states.Length; i++)
        {
            states[i] = new TreeState<string>();
            states[i].Expanded.Add("node 0");
            states[i].Select("node 3");
        }
        return (_, _, _) =>
        {
            var root = Div().Id("panel").SizeFull().Flex().FlexRow().Gap(4).P(6);
            for (int i = 0; i < states.Length; i++)
                root.Child(Div().W(186).Child(Kit.Tree(Ids[i], states[i], TreeRoots, TreeChildren, TreeLabel).Height(Length.Px(1380)).AriaLabel(Labels[i])));
            return Kit.Root(root);
        };
    }
}
