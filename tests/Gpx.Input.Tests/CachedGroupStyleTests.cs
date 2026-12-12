namespace Gpx.Input.Tests;

static class CachedGroupStyleTests
{
    enum Scenario { Hover, NestedHover, Active, Opacity, NestedOpacity, OpacityBeforeReplay }

    public static void Register(TestRegistry tests) => tests.Group("cached group styles", group =>
    {
        group.Test("hover background responds to an outer group after root notify", () => Compare(Scenario.Hover));
        group.Test("nested cached pane responds to an outer group after root notify", () => Compare(Scenario.NestedHover));
        group.Test("active background responds to pressing an outer group sibling", () => Compare(Scenario.Active));
        group.Test("outer group opacity fades a plain child of a cached view", () => Compare(Scenario.Opacity));
        group.Test("outer group opacity stays synced with a notified nested pane", () => Compare(Scenario.NestedOpacity));
        group.Test("outer group opacity stays synced when hovering before root notify", () => Compare(Scenario.OpacityBeforeReplay));
        group.Test("a group inside a cached view replays on root notify while hovered and pressed", InnerGroup);
        group.Test("a hover bound to an outer group of the same name keeps the cached view from replaying", ShadowedGroup);
        group.Test("a cached child bound to its cached parent's group replays only with the parent", ParentGroup);
        group.Test("a hover whose group appears after the cached view painted follows the new group", LateGroup);
    });

    static readonly Point Outside = new(280, 185);
    static readonly Rgba Background = Rgba.FromRgb(0x2070a0), Hot = Rgba.FromRgb(0xf07518), Pressed = Rgba.FromRgb(0x12aa48);

    // Pixels and the number of cached-view replays of the frames since the previous checkpoint.
    sealed class Checkpoints(TestAppContext context, WindowHandle<CachedTestView> root)
    {
        public readonly List<byte[]> Pixels = [];
        public readonly List<int> Replays = [];
        int _replays = root.Window.CachedViewReplays;

        public void Hover(Point point)
        {
            context.SimulateMouseMove(point);
            BeforeAndAfterNotify();
        }

        public void BeforeAndAfterNotify()
        {
            Save();
            NotifyRoot();
        }

        public void NotifyRoot()
        {
            Notify(context, root.RootView);
            Save();
        }

        public void Save()
        {
            context.RunUntilParked();
            Pixels.Add(context.Capture()!.Pixels);
            Replays.Add(root.Window.CachedViewReplays - _replays);
            _replays = root.Window.CachedViewReplays;
        }
    }

    static IIntoElement Embed(Entity<CachedTestView> view, float width, float height, bool cached) => cached
        ? view.ToAnyView().Cached(style => style.W(width).H(height).FlexNone())
        : view.ToAnyView();

    static void Notify(TestAppContext context, Entity<CachedTestView> view)
    {
        context.Update(view.Notify);
        context.RunUntilParked();
    }

    static void AssertSamePixels(List<byte[]> plain, List<byte[]> cached)
    {
        for (int index = 0; index < plain.Count; index++)
            Assert.True(plain[index].AsSpan().SequenceEqual(cached[index]), $"cached pixels differ at checkpoint {index}");
    }

    static void CompareGroups(Func<bool, Checkpoints> run, (int Before, int After, string Why)[] changes,
        params (int Checkpoint, int Replays)[] expected)
    {
        var plain = run(false);
        var cached = run(true);
        foreach (var (before, after, why) in changes)
            Assert.False(plain.Pixels[before].AsSpan().SequenceEqual(plain.Pixels[after]), why + " should change the pixels");
        AssertSamePixels(plain.Pixels, cached.Pixels);
        foreach (var (checkpoint, replays) in expected)
            Assert.Equal(replays, cached.Replays[checkpoint], $"cached view replays at checkpoint {checkpoint}");
    }

    static Checkpoints OpenRow(TestAppContext context, bool cached, Func<IIntoElement> content)
    {
        var unrelated = context.New(() => new CachedTestView(() => Ui.Div().Size(20).FlexNone()));
        var root = context.OpenWindow(() => new CachedTestView(() => Ui.Div().SizeFull().Bg(Rgba.White).FlexRow()
            .Child(content()).Child(Embed(unrelated, 20, 20, cached))));
        return new Checkpoints(context, root);
    }

    // Both views replay when the group's listeners are inside the cell. With a shadowed group the second row
    // resolves "cell" outside the cached view, so only the unrelated view replays.
    static void InnerGroup() => CompareGroups(cached => CellSteps(cached, shadowed: false),
        [(0, 2, "hovering the group"), (2, 4, "pressing in the group")], (1, 2), (3, 2), (5, 2), (7, 2));

    static void ShadowedGroup() => CompareGroups(cached => CellSteps(cached, shadowed: true),
        [(0, 2, "hovering the outer group"), (2, 4, "hovering the inner group")], (1, 1), (3, 1), (5, 1), (7, 1));

    static Checkpoints CellSteps(bool cached, bool shadowed)
    {
        using var context = TestAppContext.New(new Size(300, 200));
        IIntoElement Inner() => Ui.Div().Id("cell").Group("cell").W(160).H(120).FlexCol().Bg(Background)
            .Child(Ui.Div().H(40).W(150).FlexNone().Bg(Rgba.Black).GroupHover("cell", style => style.Bg(Hot)))
            .Child(Ui.Div().Id("press").H(40).W(150).FlexNone().Bg(Rgba.Black).GroupActive("cell", style => style.Bg(Pressed)));
        IIntoElement Shadowed() => Ui.Div().W(160).H(120).FlexCol().Bg(Background)
            .Child(Ui.Div().Id("inner").Group("cell").H(60).W(150).FlexNone().Bg(Rgba.Black)
                .Child(Ui.Div().H(20).W(140).Bg(Background).GroupHover("cell", style => style.Bg(Hot))))
            .Child(Ui.Div().H(40).W(150).FlexNone().Bg(Rgba.Black).GroupHover("cell", style => style.Bg(Pressed)));
        var cell = context.New(() => new CachedTestView(shadowed ? Shadowed : Inner));
        var steps = OpenRow(context, cached, () => shadowed
            ? Ui.Div().Id("outer").Group("cell").FlexRow().Child(Embed(cell, 160, 120, cached)).Child(Ui.Div().Size(60).FlexNone().Bg(Rgba.Black))
            : Embed(cell, 160, 120, cached));
        steps.Hover(Outside);
        if (shadowed)
        {
            steps.Hover(new Point(190, 30));
            steps.Hover(new Point(20, 10));
        }
        else
        {
            var inside = new Point(20, 100);
            steps.Hover(inside);
            context.SimulateMouseDown(inside);
            steps.BeforeAndAfterNotify();
            context.SimulateMouseUp(inside);
        }
        steps.Hover(Outside);
        return steps;
    }

    // Notifying the parent paints a new group hitbox. The child must repaint its hover watch on the new id.
    static void ParentGroup() => CompareGroups(ParentGroupSteps, [(2, 3, "hovering the parent's group")],
        (1, 2), (2, 1), (4, 2), (5, 1), (7, 2));

    // The view resolved no "late" group when it painted, so it must repaint once the group exists.
    static void LateGroup() => CompareGroups(LateGroupSteps, [(0, 1, "adding the hovered group")], (1, 1), (2, 1), (3, 1));

    static Checkpoints LateGroupSteps(bool cached)
    {
        using var context = TestAppContext.New(new Size(300, 200));
        int rootVersion = 0;
        var view = context.New(() => new CachedTestView(() => Ui.Div().W(160).H(120).Bg(Rgba.Black).GroupHover("late", style => style.Bg(Hot))));
        var steps = OpenRow(context, cached, () =>
        {
            var wrapper = Ui.Div().Id("wrapper").FlexRow().Child(Embed(view, 160, 120, cached)).Child(Ui.Div().Size(60).FlexNone().Bg(Background));
            return rootVersion % 2 == 1 ? wrapper.Group("late") : wrapper;
        });
        context.SimulateMouseMove(new Point(190, 30));
        steps.Save();
        for (int i = 0; i < 3; i++)
        {
            rootVersion++;
            steps.NotifyRoot();
        }
        return steps;
    }

    static Checkpoints ParentGroupSteps(bool cached)
    {
        using var context = TestAppContext.New(new Size(300, 200));
        int parentVersion = 0;
        var child = context.New(() => new CachedTestView(() => Ui.Div().W(100).H(60).Bg(Rgba.Black).GroupHover("cell", style => style.Bg(Hot))));
        var parent = context.New(() => new CachedTestView(() => Ui.Div().Id("box").Group("cell").W(170).H(120).FlexRow()
            .Bg(parentVersion == 0 ? Background : Pressed)
            .Child(Embed(child, 100, 60, cached))
            .Child(Ui.Div().Size(40).FlexNone().Bg(Rgba.Black))));
        var steps = OpenRow(context, cached, () => Embed(parent, 170, 120, cached));
        foreach (var point in new[] { Outside, new Point(130, 100) })
        {
            steps.Hover(point);
            parentVersion++;
            Notify(context, parent);
            steps.Save();
        }
        steps.Hover(Outside);
        return steps;
    }

    static void Compare(Scenario scenario)
    {
        var plain = Capture(cached: false, scenario);
        var cached = Capture(cached: true, scenario);
        Assert.False(plain[0].AsSpan().SequenceEqual(plain[1]), "entering the group should change the pixels");
        AssertSamePixels(plain, cached);
    }

    static List<byte[]> Capture(bool cached, Scenario scenario)
    {
        using var context = TestAppContext.New(new Size(300, 200));
        var sibling = new Point(195, 30);
        int paneVersion = 0;
        var pane = context.New(() => new CachedTestView(Pane));
        var parent = context.New(() => new CachedTestView(Wrapper));
        var unrelated = context.New(() => new CachedTestView(() => Ui.Div().Size(20).FlexNone()));
        var root = context.OpenWindow(() => new CachedTestView(() => Ui.Div().SizeFull().Bg(Rgba.White)
            .Child(Ui.Div().Id("group").Group("toolbar").FlexRow()
                .Child(Embed(parent, 170, 150, cached))
                .Child(Ui.Div().Size(60).FlexNone().Bg(Rgba.Black)))
            .Child(Embed(unrelated, 20, 20, cached))));
        var window = root.Window;
        var snapshots = new List<byte[]>();

        Div Pane()
        {
            var div = Ui.Div().Id("pane").W(140).H(120).FlexNone().Bg(paneVersion == 0 ? Rgba.Black : Background);
            return scenario == Scenario.NestedHover ? div.GroupHover("toolbar", style => style.Bg(Hot)) : div;
        }

        Div Wrapper()
        {
            var wrapper = Ui.Div().Id("wrapper").W(160).H(140).FlexNone().Bg(Background);
            if (scenario == Scenario.Hover) wrapper.GroupHover("toolbar", style => style.Bg(Hot));
            if (scenario == Scenario.Active) wrapper.GroupActive("toolbar", style => style.Bg(Hot));
            if (scenario is Scenario.Opacity or Scenario.NestedOpacity or Scenario.OpacityBeforeReplay)
                wrapper.GroupHover("toolbar", style => style.Opacity(0.4f));
            return Ui.Div().W(170).H(150).FlexNone().Child(wrapper.Child(scenario == Scenario.Opacity ? Pane() : Embed(pane, 140, 120, cached)));
        }

        void Save() => snapshots.Add(context.Capture()!.Pixels);

        context.SimulateMouseMove(Outside);
        Save();
        int replays = window.CachedViewReplays;
        if (scenario != Scenario.OpacityBeforeReplay) Notify(context, root.RootView);
        if (scenario == Scenario.Active) context.SimulateMouseDown(sibling);
        else context.SimulateMouseMove(sibling);
        Save();
        if (scenario == Scenario.OpacityBeforeReplay) context.SimulateMouseMove(sibling + new Point(1, 1));
        Notify(context, root.RootView);
        if (cached) Assert.True(window.CachedViewReplays > replays, "an unrelated cached view should still replay");
        Save();
        paneVersion++;
        Notify(context, pane);
        Notify(context, parent);
        Save();
        if (scenario == Scenario.Active) context.SimulateMouseUp(sibling);
        context.SimulateMouseMove(Outside);
        Save();
        Notify(context, root.RootView);
        Save();
        return snapshots;
    }
}
