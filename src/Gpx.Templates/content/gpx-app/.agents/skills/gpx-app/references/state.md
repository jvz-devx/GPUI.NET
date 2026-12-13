# State and redraws

Create an entity once with `app.New(() => new Score())`. Keep its `Entity<Score>` handle and pass that handle to
each interested view. Create a shared model outside the first window's builder if it must outlive that window.
For a child view, retain the handle and pass it to `.Child(...)`. A plain model isn't drawable.

Use `Read` for current values and `Update` for a synchronous mutation. The callback's context belongs to the entity
being updated. Notify that entity after a change. During render Gpx tracks entity
reads. Use `Observe` for a change that needs work outside render and `Subscribe` for a specific event and payload.

```csharp
using Gpx;

public sealed record Milestone(int Points);

public sealed class Score : IEventEmitter<Milestone>
{
    public int Points { get; private set; }

    public void Add(Context<Score> cx)
    {
        Points++;
        cx.Notify();
        if (Points % 10 == 0) cx.Emit<Score, Milestone>(new Milestone(Points));
    }
}

public sealed class Scoreboard : IRender<Scoreboard>
{
    readonly Entity<Score> score;
    string message = "";

    public Scoreboard(Entity<Score> score, Context<Scoreboard> cx)
    {
        this.score = score;
        cx.Subscribe<Score, Milestone>(score, (self, _, e, c) =>
        {
            self.message = $"Reached {e.Points}!";
            c.Notify();
        });
    }

    public void AwardPoint(Context<Scoreboard> cx) =>
        score.Update(cx, (model, c) => model.Add(c));

    public IIntoElement Render(Window window, Context<Scoreboard> cx) =>
        Ui.Div().Child($"{score.Read(cx).Points} points. {message}");
}
```

For example, to invalidate a dependent view that doesn't read the model directly, register
`cx.Observe(score, (_, _, c) => c.Notify())` in its constructor. Don't notify the observed model again in its
observer. Register once, never per frame. Keep the returned subscription if you need to dispose it early.

## Async work

Click, action and subscription callbacks must stay synchronous. Start async work with `Spawn`. The weak handle
lets the view close during the wait. Pass `cx.SpawnToken` to cancellable I/O and avoid capturing the view or
its context across the await. This timer also works with the virtual clock in tests.

```csharp
using Gpx;

public sealed class Reminder : IRender<Reminder>
{
    string status = "Waiting";

    public void Start(Context<Reminder> cx) => cx.Spawn(async (weak, app) =>
    {
        await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(2));
        weak.TryUpdate(app, (self, c) =>
        {
            self.status = "Ready";
            c.Notify();
        });
    });

    public IIntoElement Render(Window window, Context<Reminder> cx) => Ui.Div().Child(status);
}
```

## The UI updates only on resize

Gpx can replay an unchanged view. Check every exit after a write, including early returns in handlers and async
completions. GPX2001 warns about writes to rendered state without notification. It can't prove every path is safe.
Notify after the mutation, not inside `Render` (GPX2002). Emitting an event alone doesn't notify readers.
Read current selection in the handler, since several inputs can arrive between renders. Avoid refreshing the
whole window to hide a missing notification.
