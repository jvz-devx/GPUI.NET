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
    sealed class Checkpoints(TestAppContext context, Window window)
    {
        public readonly List<byte[]> Pixels = [];
        public readonly List<int> Replays = [];
        int _replays = window.CachedViewReplays;

        public void BeforeAndAfterNotify(Entity<CachedTestView> root)
        {
            Save();
            Notify(context, root);
            Save();
        }

        public void Save()
        {
            context.RunUntilParked();
            Pixels.Add(context.Capture()!.Pixels);
            Replays.Add(window.CachedViewReplays - _replays);
            _replays = window.CachedViewReplays;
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

    static void AssertReplays(Checkpoints cached, params (int Checkpoint, int Replays)[] expected)
    {
        foreach (var (checkpoint, replays) in expected)
            Assert.Equal(replays, cached.Replays[checkpoint], $"cached view replays at checkpoint {checkpoint}");
    }

    static void InnerGroup()
    {
        var plain = InnerGroupSteps(cached: false);
        var cached = InnerGroupSteps(cached: true);
        Assert.False(plain.Pixels[0].AsSpan().SequenceEqual(plain.Pixels[2]), "hovering the group should change the pixels");
        Assert.False(plain.Pixels[2].AsSpan().SequenceEqual(plain.Pixels[4]), "pressing in the group should change the pixels");
        AssertSamePixels(plain.Pixels, cached.Pixels);
        // Every root notify replays both cached views: the group, its hover watch and its press listener are all inside the cell.
        AssertReplays(cached, (1, 2), (3, 2), (5, 2), (7, 2));
    }

    static Checkpoints InnerGroupSteps(bool cached)
    {
        using var context = TestAppContext.New(new Size(300, 200));
        var cell = context.New(() => new CachedTestView(() => Ui.Div().Id("cell").Group("cell").W(160).H(120).FlexCol().Bg(Background)
            .Child(Ui.Div().H(40).W(150).FlexNone().Bg(Rgba.Black).GroupHover("cell", style => style.Bg(Hot)))
            .Child(Ui.Div().Id("press").H(40).W(150).FlexNone().Bg(Rgba.Black).GroupActive("cell", style => style.Bg(Pressed)))));
        var unrelated = context.New(() => new CachedTestView(() => Ui.Div().Size(20).FlexNone()));
        var root = context.OpenWindow(() => new CachedTestView(() => Ui.Div().SizeFull().Bg(Rgba.White).FlexRow()
            .Child(Embed(cell, 160, 120, cached)).Child(Embed(unrelated, 20, 20, cached))));
        var steps = new Checkpoints(context, root.Window);
        var inside = new Point(20, 100);
        context.SimulateMouseMove(Outside);
        steps.BeforeAndAfterNotify(root.RootView);
        context.SimulateMouseMove(inside);
        steps.BeforeAndAfterNotify(root.RootView);
        context.SimulateMouseDown(inside);
        steps.BeforeAndAfterNotify(root.RootView);
        context.SimulateMouseUp(inside);
        context.SimulateMouseMove(Outside);
        steps.BeforeAndAfterNotify(root.RootView);
        return steps;
    }

    static void ShadowedGroup()
    {
        var plain = ShadowedGroupSteps(cached: false);
        var cached = ShadowedGroupSteps(cached: true);
        Assert.False(plain.Pixels[0].AsSpan().SequenceEqual(plain.Pixels[2]), "hovering the outer group should change the pixels");
        Assert.False(plain.Pixels[2].AsSpan().SequenceEqual(plain.Pixels[4]), "hovering the inner group should change the pixels");
        AssertSamePixels(plain.Pixels, cached.Pixels);
        // Only the unrelated view replays: the second row resolves "cell" to the group outside the cached view.
        AssertReplays(cached, (1, 1), (3, 1), (5, 1), (7, 1));
    }

    static Checkpoints ShadowedGroupSteps(bool cached)
    {
        using var context = TestAppContext.New(new Size(300, 200));
        var cell = context.New(() => new CachedTestView(() => Ui.Div().W(160).H(120).FlexCol().Bg(Background)
            .Child(Ui.Div().Id("inner").Group("cell").H(60).W(150).FlexNone().Bg(Rgba.Black)
                .Child(Ui.Div().H(20).W(140).Bg(Background).GroupHover("cell", style => style.Bg(Hot))))
            .Child(Ui.Div().H(40).W(150).FlexNone().Bg(Rgba.Black).GroupHover("cell", style => style.Bg(Pressed)))));
        var unrelated = context.New(() => new CachedTestView(() => Ui.Div().Size(20).FlexNone()));
        var root = context.OpenWindow(() => new CachedTestView(() => Ui.Div().SizeFull().Bg(Rgba.White).FlexRow()
            .Child(Ui.Div().Id("outer").Group("cell").FlexRow()
                .Child(Embed(cell, 160, 120, cached))
                .Child(Ui.Div().Size(60).FlexNone().Bg(Rgba.Black)))
            .Child(Embed(unrelated, 20, 20, cached))));
        var steps = new Checkpoints(context, root.Window);
        context.SimulateMouseMove(Outside);
        steps.BeforeAndAfterNotify(root.RootView);
        context.SimulateMouseMove(new Point(190, 30));
        steps.BeforeAndAfterNotify(root.RootView);
        context.SimulateMouseMove(new Point(20, 10));
        steps.BeforeAndAfterNotify(root.RootView);
        context.SimulateMouseMove(Outside);
        steps.BeforeAndAfterNotify(root.RootView);
        return steps;
    }

    static void ParentGroup()
    {
        var plain = ParentGroupSteps(cached: false);
        var cached = ParentGroupSteps(cached: true);
        Assert.False(plain.Pixels[2].AsSpan().SequenceEqual(plain.Pixels[3]), "hovering the parent's group should change the pixels");
        AssertSamePixels(plain.Pixels, cached.Pixels);
        // Root notifies replay the parent (with the child inside it) and the unrelated view. Notifying the parent paints a new
        // group hitbox, so the child, which hits, must paint again instead of replaying its hover watch on the old id.
        AssertReplays(cached, (1, 2), (2, 1), (4, 2), (5, 1), (7, 2));
    }

    static void LateGroup()
    {
        var plain = LateGroupSteps(cached: false);
        var cached = LateGroupSteps(cached: true);
        Assert.False(plain.Pixels[0].AsSpan().SequenceEqual(plain.Pixels[1]), "adding the hovered group should change the pixels");
        AssertSamePixels(plain.Pixels, cached.Pixels);
        // The view resolved no "late" group when it painted, so it must paint again rather than replay once the group exists.
        AssertReplays(cached, (1, 1), (2, 1), (3, 1));
    }

    static Checkpoints LateGroupSteps(bool cached)
    {
        using var context = TestAppContext.New(new Size(300, 200));
        int rootVersion = 0;
        var view = context.New(() => new CachedTestView(() => Ui.Div().W(160).H(120).Bg(Rgba.Black).GroupHover("late", style => style.Bg(Hot))));
        var unrelated = context.New(() => new CachedTestView(() => Ui.Div().Size(20).FlexNone()));
        var root = context.OpenWindow(() => new CachedTestView(() =>
        {
            var wrapper = Ui.Div().Id("wrapper").FlexRow().Child(Embed(view, 160, 120, cached)).Child(Ui.Div().Size(60).FlexNone().Bg(Background));
            if (rootVersion % 2 == 1) wrapper = wrapper.Group("late");
            return Ui.Div().SizeFull().Bg(Rgba.White).FlexRow().Child(wrapper).Child(Embed(unrelated, 20, 20, cached));
        }));
        var steps = new Checkpoints(context, root.Window);
        context.SimulateMouseMove(new Point(190, 30));
        steps.Save();
        for (int i = 0; i < 3; i++)
        {
            rootVersion++;
            Notify(context, root.RootView);
            steps.Save();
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
        var unrelated = context.New(() => new CachedTestView(() => Ui.Div().Size(20).FlexNone()));
        var root = context.OpenWindow(() => new CachedTestView(() => Ui.Div().SizeFull().Bg(Rgba.White).FlexRow()
            .Child(Embed(parent, 170, 120, cached)).Child(Embed(unrelated, 20, 20, cached))));
        var steps = new Checkpoints(context, root.Window);
        context.SimulateMouseMove(Outside);
        steps.BeforeAndAfterNotify(root.RootView);
        parentVersion++;
        Notify(context, parent);
        steps.Save();
        context.SimulateMouseMove(new Point(130, 100));
        steps.BeforeAndAfterNotify(root.RootView);
        parentVersion++;
        Notify(context, parent);
        steps.Save();
        context.SimulateMouseMove(Outside);
        steps.BeforeAndAfterNotify(root.RootView);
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
