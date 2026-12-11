namespace Gpx.Core.Tests;

static class CallbackCompileCases
{
    public static void SyncShapes(App app, Window window, Entity<Counter> entity, Context<Counter> context)
    {
        var weak = entity.Downgrade();
        entity.Update(app, (model, _) => { model.Count++; });
        entity.Update(app, static (model, _) => model.Count++);
        entity.Update(app, Increment);
        entity.Update(app, GetCount);
        Task work = entity.Update(app, (_, cx) => cx.Spawn((_, _) => Task.CompletedTask));
        weak.Update(app, Increment);
        weak.TryUpdate(app, Increment);
        weak.TryUpdate(app, (_, cx) => cx.Spawn(async (_, _) => await Task.Yield()));
#pragma warning disable GPX0001 // the task is dropped on purpose: this pins the Action overload binding (hazards/GPX0001)
        weak.TryUpdate(app, (_, _) => SaveAsync());
#pragma warning restore GPX0001
        context.Listener<ClickEvent>(Click);
        context.Listener<ClickEvent>((_, _, _, cx) => cx.Spawn(async (_, _) => await Task.Yield()));
        context.Listener<ClickEvent>((_, _, _, cx) => _ = cx.Spawn((_, _) => Task.CompletedTask));
#pragma warning disable GPX0001 // the task is dropped on purpose: these pin the Action overload binding (hazards/GPX0001)
        context.Listener<ClickEvent>((_, _, _, _) => SaveAsync());
        Ui.Div().OnClick((_, _, _) => SaveAsync()); // binds to the Action overload; the task is dropped (hazards/GPX0001)
#pragma warning restore GPX0001
        context.Listener<ClickEvent>((_, _, owner, _) => owner.Prompt(PromptLevel.Warning, "Save?", null, PromptButton.Ok("Save")));
        window.ListenerFor<Counter, ClickEvent>(entity, Click);
        window.ListenerFor<Counter, ClickEvent>(entity, (_, _, _, cx) => cx.Spawn((_, _) => Task.CompletedTask));
        window.HandlerFor(entity, (_, _, cx) => cx.Spawn(async (_, _) => await Task.Yield()));
        entity.Update(app, (Action<Counter, Context<Counter>>)((_, _) => throw new InvalidOperationException()));
    }

    static void Increment(Counter model, Context<Counter> context) => model.Count++;
    static int GetCount(Counter model, Context<Counter> context) => model.Count;
    static void Click(Counter model, ClickEvent click, Window window, Context<Counter> context) => model.Count++;
    static Task SaveAsync() => Task.CompletedTask;

#if GPX_NEGATIVE_CALLBACK_COMPILE_CASE
    public static void AsyncListenerMustFail(Context<Counter> context)
    {
        context.Listener<ClickEvent>(async (model, _, _, _) =>
        {
            model.Count++;
            await Task.Yield();
            throw new InvalidOperationException();
        });
    }
#endif
}
