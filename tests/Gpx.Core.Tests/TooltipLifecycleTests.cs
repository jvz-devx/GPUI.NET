namespace Gpx.Core.Tests;

static class TooltipLifecycleTests
{
    static readonly Point OwnerPoint = new(10, 10);
    static readonly Point OutsidePoint = new(250, 150);
    static readonly TimeSpan ShowDelay = TimeSpan.FromMilliseconds(100);

    public static void Register(TestRegistry tests) => tests.Group("tooltip lifecycle", tests =>
    {
        tests.AppTest("hides and releases a shown tooltip when its owner is removed", new Size(400, 300), test =>
        {
            bool ownerVisible = true;
            var window = test.OpenWindow(() => new FnView((_, _, _) => ownerVisible ? Owner().Tooltip("tip") : Ui.Div())).Window;
            int baseline = test.App.EntityCount;
            test.SimulateMouseMove(OwnerPoint);
            test.AdvanceClock(ShowDelay);
            var tooltip = Assert.NotNull(window.ActiveTooltip).View.Entity;

            ownerVisible = false;
            test.RefreshAndDrain(window);
            Assert.Null(window.ActiveTooltip);
            Assert.True(tooltip.IsReleased);
            Assert.Equal(baseline, test.App.EntityCount);
            test.SimulateMouseMove(OutsidePoint);
            test.AdvanceClock(TimeSpan.FromSeconds(2));
            Assert.Null(window.ActiveTooltip);
        });

        tests.AppTest("cancels the tooltip timer when its owner is removed", new Size(400, 300), test =>
        {
            bool ownerVisible = true;
            int builds = 0;
            var window = test.OpenWindow(() => new FnView((_, _, _) => ownerVisible ? Owner().Tooltip((_, app) =>
            {
                builds++;
                return app.New(() => new TextTooltip("tip")).ToAnyView();
            }) : Ui.Div())).Window;
            test.SimulateMouseMove(OwnerPoint);
            test.AdvanceClock(TimeSpan.FromMilliseconds(50));
            ownerVisible = false;
            test.RefreshAndDrain(window);
            test.AdvanceClock(ShowDelay);
            Assert.Equal(0, builds);
            Assert.Null(window.ActiveTooltip);
        });

        tests.AppTest("releases a text tooltip when the window closes", new Size(400, 300), test =>
        {
            int baseline = test.App.EntityCount;
            var window = test.OpenWindow(() => new FnView((_, _, _) => Owner().Tooltip("tip"))).Window;
            test.SimulateMouseMove(OwnerPoint);
            test.AdvanceClock(ShowDelay);
            var tooltip = Assert.NotNull(window.ActiveTooltip).View.Entity;
            window.Close();
            Assert.Null(window.ActiveTooltip);
            Assert.True(tooltip.IsReleased);
            Assert.Equal(baseline, test.App.EntityCount);
        });

        tests.AppTest("keeps a caller owned tooltip reusable after hide", new Size(400, 300), test =>
        {
            var shared = test.New(() => new TextTooltip("shared"));
            var window = test.OpenWindow(() => new FnView((_, _, _) => Owner().Tooltip((_, _) => shared.ToAnyView()))).Window;
            test.SimulateMouseMove(OwnerPoint);
            test.AdvanceClock(ShowDelay);
            Assert.Equal(shared.Id, Assert.NotNull(window.ActiveTooltip).View.EntityId);
            test.SimulateMouseMove(OutsidePoint);
            Assert.Null(window.ActiveTooltip);
            Assert.False(shared.IsReleased);
            test.SimulateMouseMove(OwnerPoint);
            test.AdvanceClock(ShowDelay);
            Assert.Equal(shared.Id, Assert.NotNull(window.ActiveTooltip).View.EntityId);
            window.Close();
            Assert.False(shared.IsReleased);
        });

        tests.AppTest("keeps a tooltip owner that is replayed from the view cache", new Size(400, 300), test =>
        {
            var owner = test.New(() => new FnView((_, _, _) => Owner().Tooltip("tip")));
            var cached = owner.ToAnyView().Cached(style => style.W(60).H(30));
            var handle = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Child(cached)));
            test.SimulateMouseMove(OwnerPoint);
            handle.RootView.Notify(test.App);
            test.RunUntilParked();
            test.AdvanceClock(ShowDelay);
            var tooltip = Assert.NotNull(handle.Window.ActiveTooltip);
            handle.RootView.Notify(test.App);
            test.RunUntilParked();
            Assert.Equal(tooltip.View.EntityId, Assert.NotNull(handle.Window.ActiveTooltip).View.EntityId);
        });
    });

    static Div Owner() => Ui.Div().Id("owner").W(60).H(30).TooltipShowDelay(ShowDelay);
}
