using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Input.Tests;

static class CachedGroupStyleTests
{
    enum Scenario { Hover, NestedHover, Active, Opacity, NestedOpacity, OpacityBeforeReplay }

    sealed class View(Func<IIntoElement> render) : IRender<View>
    {
        public IIntoElement Render(Window window, Context<View> cx) => render();
    }

    public static void Register(TestRegistry tests) => tests.Group("cached group styles", group =>
    {
        group.Test("hover background responds to an outer group after root notify", () => Compare(Scenario.Hover));
        group.Test("nested cached pane responds to an outer group after root notify", () => Compare(Scenario.NestedHover));
        group.Test("active background responds to pressing an outer group sibling", () => Compare(Scenario.Active));
        group.Test("outer group opacity fades a plain child of a cached view", () => Compare(Scenario.Opacity));
        group.Test("outer group opacity stays synced with a notified nested pane", () => Compare(Scenario.NestedOpacity));
        group.Test("outer group opacity stays synced when hovering before root notify", () => Compare(Scenario.OpacityBeforeReplay));
    });

    static void Compare(Scenario scenario)
    {
        var plain = Capture(cached: false, scenario);
        var cached = Capture(cached: true, scenario);
        Assert.False(plain[0].AsSpan().SequenceEqual(plain[1]), "entering the group should change the pixels");
        for (int index = 0; index < plain.Count; index++)
            Assert.True(plain[index].AsSpan().SequenceEqual(cached[index]), $"cached pixels differ at checkpoint {index}");
    }

    static List<byte[]> Capture(bool cached, Scenario scenario)
    {
        using var context = TestAppContext.New(new Size(300, 200));
        var outside = new Point(280, 185);
        var sibling = new Point(195, 30);
        var background = Rgba.FromRgb(0x2070a0);
        var hot = Rgba.FromRgb(0xf07518);
        int paneVersion = 0;
        var pane = context.New(() => new View(Pane));
        var parent = context.New(() => new View(Wrapper));
        var unrelated = context.New(() => new View(() => Ui.Div().Size(20).FlexNone()));
        var root = context.OpenWindow(() => new View(() => Ui.Div().SizeFull().Bg(Rgba.White)
            .Child(Ui.Div().Id("group").Group("toolbar").FlexRow()
                .Child(Embed(parent, 170, 150))
                .Child(Ui.Div().Size(60).FlexNone().Bg(Rgba.Black)))
            .Child(Embed(unrelated, 20, 20))));
        var window = root.Window;
        var snapshots = new List<byte[]>();

        IIntoElement Embed(Entity<View> view, float width, float height) => cached
            ? view.ToAnyView().Cached(style => style.W(width).H(height).FlexNone())
            : view.ToAnyView();

        Div Pane()
        {
            var div = Ui.Div().Id("pane").W(140).H(120).FlexNone().Bg(paneVersion == 0 ? Rgba.Black : background);
            return scenario == Scenario.NestedHover ? div.GroupHover("toolbar", style => style.Bg(hot)) : div;
        }

        Div Wrapper()
        {
            var wrapper = Ui.Div().Id("wrapper").W(160).H(140).FlexNone().Bg(background);
            if (scenario == Scenario.Hover) wrapper.GroupHover("toolbar", style => style.Bg(hot));
            if (scenario == Scenario.Active) wrapper.GroupActive("toolbar", style => style.Bg(hot));
            if (scenario is Scenario.Opacity or Scenario.NestedOpacity or Scenario.OpacityBeforeReplay)
                wrapper.GroupHover("toolbar", style => style.Opacity(0.4f));
            return Ui.Div().W(170).H(150).FlexNone().Child(wrapper.Child(scenario == Scenario.Opacity ? Pane() : Embed(pane, 140, 120)));
        }

        void Save() => snapshots.Add(context.Capture()!.Pixels);

        void Notify(Entity<View> view)
        {
            context.Update(view.Notify);
            context.RunUntilParked();
        }

        context.SimulateMouseMove(outside);
        Save();
        int replays = window.CachedViewReplays;
        if (scenario != Scenario.OpacityBeforeReplay) Notify(root.RootView);
        if (scenario == Scenario.Active) context.SimulateMouseDown(sibling);
        else context.SimulateMouseMove(sibling);
        Save();
        if (scenario == Scenario.OpacityBeforeReplay) context.SimulateMouseMove(sibling + new Point(1, 1));
        Notify(root.RootView);
        if (cached) Assert.True(window.CachedViewReplays > replays, "an unrelated cached view should still replay");
        Save();
        paneVersion++;
        Notify(pane);
        Notify(parent);
        Save();
        if (scenario == Scenario.Active) context.SimulateMouseUp(sibling);
        context.SimulateMouseMove(outside);
        Save();
        Notify(root.RootView);
        Save();
        return snapshots;
    }
}
