namespace Gpx.Core.Tests;

static class PromptOwnershipTests
{
    sealed class PromptView(FocusHandle focus) : IRender<PromptView>, IEventEmitter<PromptResponse>
    {
        public IIntoElement Render(Window window, Context<PromptView> cx) => Ui.Div().TrackFocus(focus);
    }

    public static void Register(TestRegistry tests) => tests.Group("prompt ownership", tests =>
    {
        tests.AppTest("answering five prompts releases each fallback view", test =>
        {
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            test.RunUntilParked();
            int baseline = test.App.EntityCount;
            for (int index = 0; index < 5; index++)
            {
                var answer = window.Prompt(PromptLevel.Info, "Continue?", null, PromptButton.Ok("OK"), PromptButton.Cancel("Cancel"));
                test.RunUntilParked();
                Assert.Equal(baseline + 1, test.App.EntityCount);
                test.SimulateKeystrokes("enter", window);
                test.RunUntilParked();
                Assert.True(answer.IsCompletedSuccessfully);
                Assert.Equal(0, answer.Result);
                Assert.Equal(baseline, test.App.EntityCount);
            }
        });

        tests.AppTest("replacement and close release their fallback views", test =>
        {
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var survivor = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            test.RunUntilParked();
            int baseline = test.App.EntityCount;
            var first = window.Prompt(PromptLevel.Info, "First", null, PromptButton.Ok("OK"));
            test.RunUntilParked();
            var second = window.Prompt(PromptLevel.Info, "Second", null, PromptButton.Ok("OK"));
            test.RunUntilParked();
            Assert.True(first.IsCanceled);
            var countAfterReplacement = test.App.EntityCount;
            window.Close();
            test.RunUntilParked();
            Assert.True(second.IsCanceled);
            Assert.False(survivor.IsClosed);
            Assert.Equal(baseline - 1, test.App.EntityCount);
            Assert.Equal(baseline + 1, countAfterReplacement);
        });

        tests.AppTest("answering and closing leave a caller-owned prompt view alive", test =>
        {
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            test.OpenWindow(() => new FnView((_, _, _) => Ui.Div()));
            var focus = test.App.FocusHandle();
            var view = test.New(() => new PromptView(focus));
            test.App.SetPromptBuilder((_, _, _, _, handle, win, app) => handle.WithView(view, focus, win, app));

            var answer = window.Prompt(PromptLevel.Info, "Continue?", null, PromptButton.Ok("OK"));
            test.RunUntilParked();
            view.Update(test.App, (_, cx) => cx.Emit(new PromptResponse(0)));
            Assert.True(answer.IsCompletedSuccessfully);
            Assert.False(view.IsReleased);

            var open = window.Prompt(PromptLevel.Info, "Again?", null, PromptButton.Ok("OK"));
            test.RunUntilParked();
            window.Close();
            Assert.True(open.IsCanceled);
            view.Update(test.App, (_, cx) => cx.Notify());
            Assert.False(view.IsReleased);
        });
    });
}
