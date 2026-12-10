# Gpx API guide: how to do things

The examples illustrate common calls in the local development API. Some table entries abbreviate arguments with `...`. For complete programs, see the [examples](../examples). The [platform report](PLATFORMS.md) records which revisions and hosts ran the tests.

Reference docs, by topic:
- Styling methods and the parity matrix: [STYLING.md](STYLING.md)
- Input, focus, actions, keymap and text input: [API-INPUT.md](API-INPUT.md)
- Renderers (Metal, CoreGraphics, wgpu): [RENDERING.md](RENDERING.md), [WGPU.md](WGPU.md)
- Ready-made components (button, dialog, command palette, ...): [KIT.md](KIT.md)
- Build, test and the checks every change must pass: [DEV-LOOP.md](DEV-LOOP.md)

For backend coverage and limitations, see [platform status](PLATFORMS.md).

## To do X, write Y

`Counter`, `ActionsTodo`, `Canvas`, `KitGallery`, `StyleGallery` and `Workbench` in the Example column target `osx-arm64` by default and only run on macOS. Entries ending in `Tests.cs` are in `tests/`. You can read their source on
Linux. For runnable Linux examples, see [WorkbenchLinux](../examples/WorkbenchLinux), [KitGalleryLinux](../examples/KitGalleryLinux)
and the headless [Gpx.Testing.Sample](../examples/Gpx.Testing.Sample) and [CounterTests](../examples/CounterTests).

| To do this | Write this | Example |
|---|---|---|
| start an app and open a window | Choose `new LinuxPlatform()`, `new MacPlatform()` or `new WindowsPlatform()`, then call `Application.New(platform).Run(cx => cx.OpenWindow(new WindowOptions { ... }, (window, cx) => cx.New<MyView>(c => new MyView(window, c))))` | [WorkbenchLinux](../examples/WorkbenchLinux) on Linux; `Counter/Program.cs` on macOS |
| make a view | `class MyView : IRender<MyView> { public IIntoElement Render(Window window, Context<MyView> cx) => Ui.Div()...; }` | Counter/Counter.cs |
| compose views | Keep the `Entity<ChildView>` returned by `cx.New<ChildView>(...)`, then render it with `.Child(childEntity)`. `ChildView` must implement `IRender<ChildView>`; a model entity alone cannot be drawn. | [TextInput example](../examples/Gpx.Testing.Sample/SignUp.cs) |
| re-render after a state change | change the field, then `cx.Notify()` | Counter.Add |
| share a model between views/windows | `var store = cx.New<TodoStore>(c => new TodoStore());` once, pass the `Entity<TodoStore>` to each view | ActionsTodo/Program.cs |
| read a model | `store.Read(cx)` | everywhere |
| change a model | `store.Update(cx, (s, c) => s.Add(text, c))` | TodoListView.AddFromInput |
| re-render when another entity changes | `cx.Observe(store, (self, s, cx) => cx.Notify())` in the constructor | TodoListView |
| send typed events from a model | `class TodoStore : IEventEmitter<TodoEvent>` + `cx.Emit<TodoStore, TodoEvent>(new ItemAdded(...))`. Specify both type arguments so the event uses the declared `TodoEvent` type. | TodoStore.cs |
| listen for events | `cx.Subscribe<TodoStore, TodoEvent>(store, (self, s, e, cx) => ...)`. Specify both type arguments for an implicitly typed handler. | SummaryView |
| listen and get the window too | `cx.SubscribeIn<TextInput, TextInputSubmitted>(input, window, (self, input, e, w, cx) => ...)` | TodoListView |
| control a subscription's lifetime | the app retains the registration; keep the `Subscription` handle only if you need to call `Dispose()` early. `.Detach()` is a no-op | TodoListView |
| run code when an entity is released | `cx.OnRelease(...)` | SummaryView |
| a click handler that changes the view | `.Id("save").OnClick(cx.Listener<ClickEvent>((self, e, w, cx) => ...))` | Counter |
| do async work from a handler | Keep the handler synchronous and call `cx.Spawn(async (weak, app) => { var result = await LoadAsync(); weak.TryUpdate(app, (self, cx) => { self.Result = result; cx.Notify(); }); })` inside it. `TryUpdate` skips the result if the entity was released. Click, action, observer, subscriber and defer registration methods reject `async` lambdas, including click and change methods in Kit and Components. If a synchronous lambda always throws, cast it to the matching `Action<...>` delegate. `TextInput` takes its callbacks through `SetOnChange` and `SetOnSubmit`, which have the same compile-time check. | `Context<T>.Spawn` |
| cancel work at release or quit | Release cancels an entity's spawned tasks; quit cancels app-level tasks. Pending Gpx timers and background waits are cancelled so synchronous `finally` and `using` cleanup can run. Subsequent waits do not resume the cancelled scope. Capture `cx.SpawnToken` before starting an entity spawn and give it to cancellable APIs. Gpx drops continuations posted back to the stopped scope after cancellation; it cannot abort external work, force an unrelated await to unwind, or suppress a continuation that bypasses the UI context (`ConfigureAwait(false)`). | `Context<T>.SpawnToken`, `App.Spawn`, `BackgroundExecutor` |
| see callback and Spawn failures | `TestAppContext.RunUntilParked` and `AdvanceClock` throw and clear the first Spawn fault, preserving its original type and message even if the task was awaited. When a headless test deliberately handles or inspects a spawned task's failure, set `TestAppContext.FailOnSpawnFault = false` before spawning it. On real platforms (and with that test opt-out), awaited faults go to the caller; unobserved faults reach `CallbackDiagnostics.OnCallbackException` or stderr during garbage collection after the faulted task becomes unreachable. `TestAppContext.ReportUnobservedSpawnFaults()` forces a collection for tests of that hook. `FailFastOnCallbackException` terminates after a report. | `TestAppContext`, `CallbackDiagnostics` |
| wait on async work in headless tests | Use `await app.BackgroundExecutor.Timer(delay)` instead of `Task.Delay`, and `await app.BackgroundExecutor.Run(...)` instead of `Task.Run`. The virtual clock does not drive real-time awaits such as `Task.Delay` and `Task.Run`. `UiSession.Run` names the pending Spawn count when a headless assertion or action times out with unfinished work. | `TestAppContext.AdvanceClock`, `BackgroundExecutor` |
| run something later on the UI thread | `cx.Spawn(async app => { await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(2)); /* UI thread again */ })`. The timer follows the virtual clock in headless tests; cancelling the Spawn cancels the wait. Use `app.Defer(f)` for "after this update". | `BackgroundExecutor.Timer`, `App.Defer` |
| advance virtual time in a test | `AdvanceClock` now starts queued work at the current time, then runs timers and their continuations at each deadline before reaching the target. Chained timers can fire more than once in one advance. Frames are coalesced at the target; advance in smaller steps to inspect intermediate frames. | `TestAppContext.AdvanceClock` |
| hover / pressed styles | `.Hover(s => s.Bg(c)).Active(s => s.Bg(c2)).CursorPointer()` | Counter.Button |
| share one hover / pressed style across many elements | Build the `StyleRefinement` once (per theme) and pass it: `.Hover(hover).Active(pressed).FocusVisible(ring)`. The element keeps that instance, so nothing is copied or allocated per render; don't change it afterwards. `.Hover(StyleRefinement)` replaces an earlier hover refinement, while the `Func` overload edits a copy of it, so chained `Func` calls add up. `Focus` and `InFocus` have the same overload. `Interactivity`'s state styles are read-only from outside Gpx. | Gpx.Kit `Button` |
| define actions | `public sealed record Increment : IAction;` | Counter.cs |
| bind keys | `cx.BindKeys(new KeyBinding("up", new Increment(), "Counter"))` | Counter/Program.cs |
| format a shortcut for another OS | `KeyDisplay.Format("secondary-s", KeyDisplayOs.Windows)` in `Gpx.ComponentKit`. Omit the OS to use the host's conventions. | [Kit API](../api/Gpx.Kit.txt) |
| disable one lower-priority binding | `cx.BindKeys(new KeyBinding("tab", new Unbind("editor::Indent"), "Editor"))` uses the registered action name and the matching keystrokes. | [Keymap](API-INPUT.md) |
| handle an action | `.KeyContext("Counter").TrackFocus(focus).OnAction(cx.Listener<Increment>((self, a, w, cx) => ...))` | Counter |
| make something focusable / tabbable | `var focus = cx.FocusHandle().TabStop(true);` then `.TrackFocus(focus)` on its element | TodoListView |
| move focus | `window.Focus(handle)`; check with `handle.IsFocused(window)` | TodoListView |
| a text field | `var input = TextInput.New(cx, placeholder: "...")` (an `Entity<TextInput>`), render it as a child, subscribe to `TextInputChanged` / `TextInputSubmitted` | TodoListView |
| buttons, checkboxes, switches | `Kit.Button(label).OnClick(..)`, `Kit.Checkbox(id, value).OnChange(..)`, `Kit.Switch(id, value).OnChange(..)` from the `Gpx.Kit` package (`using Gpx.ComponentKit;`). Give same-label buttons in one view distinct ids with `.Id(..)`. | TodoListView, [Gpx.Kit](KIT.md) |
| a long list (10k+ rows) | `Ui.UniformList("rows", count, (range, w, cx) => range.Select(ix => Row(ix)))` | ElementTests.cs |
| a list whose rows have different heights (chat, log) | `var log = new ListState(count, ListAlignment.Bottom);` + `Ui.List(log, (ix, w, cx) => Message(ix))`; after adding items `log.Splice(at, 0, n)`; jump with `log.ScrollToRevealItem(ix)` | ListTests.cs |
| a tree | `Kit.Tree(id, treeState, roots, key => children, key => label).Height(..).OnActivate((key, w, app) => ..)` | KitGallery/GalleryView.cs |
| a big editable table | `Kit.DataGrid(id, gridState, GridRows.From(keys)).Column("Customer", key => names[key], col => col.Width(220).Editable((key, text, w, app) => ..))`: rows are row keys, columns turn a key into text | Workbench/WorkbenchView.cs |
| drag something inside the window | source: `.Id(..).OnDrag(value, (v, offset, w, app) => app.New<Preview>(_ => new Preview(v)))`; target: `.DragOver<T>(s => s.Bg(..)).OnDrop<T>((v, w, app) => ..)` (matched by the value's type). Give people who cannot drag a key binding too | DragPreviewTests.cs |
| animate a property once | `el.WithAnimation(("fill", run), new Animation(TimeSpan.FromMilliseconds(300)).WithEasing(Easing.EaseOutQuint()), (d, t) => d.W(Length.Px(400 * t)))`; a new id restarts it | AnimationTests.cs |
| animate while a flag is on | render `.WithAnimation(id, anim.Repeat(), ..)` only while the flag is set; frames stop when it is gone | AnimationTests.cs |
| move toward a target with a spring | `el.WithSpring("knob", new SpringAnimation(SpringConfig.Default).To(target), (d, x) => d.W(Length.Px(x)))` | AnimationTests.cs |
| show app-drawn pixels (video, chart) | `var src = SurfaceSource.Create(cx);` produce frames with `src.TryBeginFrame()` / `frame.Submit()` (any thread), render `Ui.Surface(src)` | Workbench/SurfacePanel.cs |
| draw lines, shapes, a chart | `Ui.Canvas((bounds, w, app) => state, (bounds, state, w, app) => w.PaintPath(new PathBuilder(p0).LineTo(p1).CurveTo(p2, ctrl).Close(), color))`; strokes: `PathBuilder.Stroke(points, new StrokeOptions { Width = 4, Join = LineJoin.Round })`; fills take a `Background` (a solid `Rgba`, or `Backgrounds.LinearGradient(angle, Backgrounds.LinearColorStop(from, 0), Backgrounds.LinearColorStop(to, 1))`) | Canvas/CanvasView.cs |
| show an image or icon | `Ui.Img(ImageSource.Path(..) / .Uri(..) / .Image(rgbaImage, key)).ObjectFit(..).Grayscale()`; `Ui.Svg().Source(key, bytes).Size(24).TextColor(..)` (tinted), `.WithTransformation(Transformation.Rotated(rad))` | Canvas/CanvasView.cs |
| draw a surface with your own shader | after the first paint (main thread): `var t = src.TryCreateNativeTarget(out var why);` cast to `WgpuSurfaceTarget` or `MetalSurfaceTarget`, render into its texture on its queue, then `src.PresentNative(t)`; acquire or recreate targets from `src.Resized` after size changes and from `src.NativeHostChanged` when the renderer changes or recovers at the same size. You bring the wgpu or Metal declarations yourself | Workbench/GpuSurfaceRenderer.cs, MetalShaderRenderer.cs |
| make an element visible to VoiceOver | `.Id("item-3").Role(AccessibilityRole.ListItem).AriaLabel("Item 3").AriaSelected(sel)` (see ACCESSIBILITY.md) | Gpx.Testing.Sample/SignUp.cs |
| scroll a list to an item | `var scroll = new UniformListScrollHandle();` + `.TrackScroll(scroll)` + `scroll.ScrollToItem(ix, ScrollStrategy.Nearest)` | ScrollThreadAffinityTests.cs |
| a scrollable div | `.Id("panel").OverflowYScroll()` | TodoListView |
| styled text runs | `new StyledText(text).WithHighlights([(start, end, new HighlightStyle(FontWeight: FontWeight.Bold))])` | ElementTests.cs |
| cut long text with "…" | `.TruncateText()` (end), add `.TextOverflow(TextOverflow.TruncateStart)` or `TruncateMiddle` for paths | TruncateTests.cs |
| show at most N lines | `.LineClamp(2)` | StyleGallery/Gallery.cs |
| make words in a sentence clickable | `Ui.InteractiveText(id, new StyledText(s).WithHighlights(..)).OnClick([(0, 13), (17, 30)], (rangeIndex, w, app) => ..)` | InteractiveTextTests.cs |
| paint something yourself | subclass `Element<TLayout, TPrepaint>` | Canvas/Sparkline.cs |
| open a second window | `cx.OpenWindow(options, (w, cx) => cx.New<Other>(...))`; it returns a `WindowHandle<Other>` | ActionsTodo/SummaryView.Open |
| enter or leave simple fullscreen on macOS | `window.ToggleSimpleFullscreen()` and `window.IsSimpleFullscreen`. Set `WindowOptions.AppOwnsTitlebarDrag` when the app handles titlebar drags itself. | [Mac window behavior](WINDOW-CHROME.md) |
| open a file with the system application | `cx.OpenWithSystem(path)` | [System services](../src/Gpx/App/App.Displays.cs) |
| observe display changes | `cx.ObserveDisplays((change, app) => ...)`; keep its `Subscription` only if you want to stop observing early. | [Core API](../api/Gpx.txt) |
| expose a custom password field to assistive clients | `.Id("pin").Role(AccessibilityRole.TextInput).AriaSecure()`. The input control must also mask its own rendering. | [Accessibility](ACCESSIBILITY.md) |
| close a window | `window.Close()`; veto with `window.OnShouldClose((w, app) => bool)` | ActionsTodo |
| change how fast a background window redraws | `new WindowOptions { InactiveFrameInterval = TimeSpan.FromMilliseconds(100) }` (`null` = no limit); same for `LowPowerFrameInterval` and `ThermalFrameInterval`. See [Frame rate limits](#frame-rate-limits) | tests/Gpx.Core.Tests/FrameThrottleTests.cs |
| react to Low Power Mode or heat | `cx.PowerMode`, `cx.ThermalState`; `cx.OnPowerModeChange(app => ..)`, `cx.OnThermalStateChange(app => ..)`. Keep the `Subscription` only if you want to stop observing early. | FrameThrottleTests.cs |
| draw your own tab bar for native window tabs | `cx.SystemWindowTabs.Tabs(window.Id)` (titles + handles in tab order), `.Observe(app => ..)` to re-render, `.SelectNextTab(window.Id)` to switch. See [Native window tabs](#native-window-tabs) | tests/Gpx.Core.Tests/WindowTabTests.cs |
| copy and paste with metadata, images or files | `cx.WriteToClipboard(ClipboardItem.FromStringWithMetadata(text, json))`, `cx.ReadFromClipboard()`; in async code prefer `await cx.ReadFromClipboardAsync()` | tests/Gpx.Core.Tests/SystemTests.cs |
| the Linux middle-click selection | `cx.WritePrimaryText(selected)` when the selection changes, `cx.ReadPrimaryText()` on middle click (null on macOS and Windows) | ExecutorThreadTests.cs |
| test without a window server | `TestAppContext.New(size)`, `OpenWindow`, `Draw`, `SimulateClick/SimulateKeystrokes/DispatchAction` | examples/CounterTests |

## Entities and views

GPUI:
```rust
struct Counter { count: i32 }
impl Render for Counter {
    fn render(&mut self, _w: &mut Window, cx: &mut Context<Self>) -> impl IntoElement {
        div().child(format!("{}", self.count))
            .child(div().id("inc").child("+").on_click(cx.listener(|this, _, _, cx| { this.count += 1; cx.notify(); })))
    }
}
let counter = cx.new(|_| Counter { count: 0 });
```

Gpx (`Counter.cs` for the [standalone test](#testing)). This version also handles an `Increment` action when the view has focus:
```csharp
using Gpx;

public sealed record Increment : IAction;

public sealed class Counter : IRender<Counter>
{
    public int Count { get; private set; }

    public IIntoElement Render(Window window, Context<Counter> cx) =>
        Ui.Div()
            .Id("counter").TabIndex(0).KeyContext("Counter")
            .OnAction(cx.Listener<Increment>((self, _, _, context) => self.Add(context)))
            .Child(Count.ToString())
            .Child(Ui.Div().Id("inc").Role(AccessibilityRole.Button).AriaLabel("+").TabIndex(0).Child("+")
                .OnClick(cx.Listener<ClickEvent>((self, _, _, context) => self.Add(context))));

    void Add(Context<Counter> cx)
    {
        Count++;
        cx.Notify();
    }
}
```

- `Context<T>` is an `App` plus the current entity: pass it wherever an `App` is wanted.
- `cx.Listener<TEvent>(...)` gives the handler `self` (the view) and a `Context<T>`, like GPUI's `cx.listener`.
- For a parameterless constructor, use `cx.New(() => new Counter())`. If the lambda takes the context, write the type argument: `cx.New<Counter>(context => ...)`.

## Shared state and events (multi-window)

```csharp
// A model: plain class + IEventEmitter for typed events (GPUI: impl EventEmitter<TodoEvent> for TodoStore).
public sealed class TodoStore : IEventEmitter<TodoEvent>
{
    public void Add(string title, Context<TodoStore> cx)
    {
        var item = new TodoItem(_nextId++, title, false);
        _items.Add(item);
        cx.Notify();                                          // observers re-render
        cx.Emit<TodoStore, TodoEvent>(new ItemAdded(item));  // subscribers get the event
    }
}

// In a view constructor (GPUI: cx.observe(&store, ...) and cx.subscribe(&store, ...)).
_subscriptions.Add(cx.Observe(store, (self, _, cx) => cx.Notify()));
_subscriptions.Add(cx.Subscribe<TodoStore, TodoEvent>(store, (self, s, e, cx) =>
{
    self._log.Insert(0, e is ItemAdded a ? $"added {a.Item.Title}" : e.ToString());   // _log: a List<string> field of the view
    cx.Notify();
}));
```

Each window gets its own view; all of them hold the same `Entity<TodoStore>`. Entities created inside the
`OpenWindow` callback are released when the window closes, and their subscriptions end with them. See
[examples/ActionsTodo](../examples/ActionsTodo): its self-test opens a second window with a button, edits the store from
there, closes it with cmd-w and checks the first window still updates.

## Actions, keys and focus

GPUI: `actions!(counter, [Increment]);`, `cx.bind_keys([KeyBinding::new("up", Increment, Some("Counter"))])`,
`.key_context("Counter").track_focus(&self.focus).on_action(cx.listener(Self::increment))`.

```csharp
public sealed record Increment : IAction;

cx.BindKeys(new KeyBinding("up", new Increment(), "Counter"));

// constructor
_focus = cx.FocusHandle();
window.Focus(_focus);

// render
Ui.Div().Id("counter").KeyContext("Counter").TrackFocus(_focus)
    .OnAction(cx.Listener<Increment>((self, _, _, cx) => self.Add(+1, cx)));
```

- Key dispatch starts at the focused element, or at the root when nothing is focused. A key context on the root applies in either case.
- Tab order follows the element tree. Tab and shift-tab move to the next/previous `TabStop(true)` handle when no binding handles them.
- Clicking a focusable control (for example a `Button`) focuses it. If Enter or Space should still reach your text field
  after a button click, focus the field again in the click handler (ActionsTodo does this after "Add").
- Keystroke syntax: `"cmd-shift-z"`, `"up"`, `"cmd-enter"`, `"space"`; sequences are space-separated in tests (`"b u y"`).

Details: [API-INPUT.md](API-INPUT.md).

## Styling

Styling is a fluent chain on `Ui.Div()` named after GPUI's Tailwind-like methods: `.Flex().FlexCol().Gap2().P4().Bg(color).RoundedMd()`.
Colors: `Colors.Rgb(0x1e1e2e)`. Lengths: `Length.Px(26)`, `Length.Fraction(0.5f)`, `Length.Rems(1)`.
The full list and what is missing is in [STYLING.md](STYLING.md); the gallery is [examples/StyleGallery](../examples/StyleGallery).

## Lists

```csharp
var scroll = new UniformListScrollHandle();
var rows = Ui.UniformList("rows", 10_000, (range, window, app) => range.Select(index =>
    (IIntoElement)Ui.Div().Id(("row", index)).WFull().H(Length.Px(26)).Child(index.ToString())))
    .TrackScroll(scroll)
    .Flex1().WFull();
var content = Ui.Div().Flex().Flex1().MinH0().Child(rows);
```

Keep `scroll` in view state to call `ScrollToItem` or read `VisibleRange`. Every row must have the same height. A flex parent with a constrained height needs `.MinH0()` to let the list shrink and scroll. A definite height on the parent also works.

## Custom elements

GPUI's `impl Element for Sparkline { request_layout, prepaint, paint }` becomes a subclass of `Element<TLayout, TPrepaint>`:

```csharp
sealed class Sparkline : Element<Sparkline.LayoutState, Sparkline.PrepaintState>
{
    public override (LayoutId, LayoutState) RequestLayout(GlobalElementId? id, Window window, App cx)
        => (window.RequestLayout(new Style { /* size */ }, [], cx), new LayoutState());

    public override PrepaintState Prepaint(GlobalElementId? id, Bounds bounds, ref LayoutState layout, Window window, App cx)
        => new PrepaintState(window.InsertHitbox(bounds, HitboxBehavior.Normal));

    public override void Paint(GlobalElementId? id, Bounds bounds, ref LayoutState layout, ref PrepaintState state, Window window, App cx)
    {
        bool hovered = state.Hitbox.IsHovered(window);
        window.PaintQuad(Ui.Fill(bounds, hovered ? hoverColor : color));
        window.OnMouseEvent<MouseMoveEvent>((e, phase, w, app) => { /* hit-test e.Position, call back into your view */ });
    }
}
```

The working version, with text shaping (`window.TextSystem.ShapeLine`) and a cursor style, is
[examples/Canvas/Sparkline.cs](../examples/Canvas/Sparkline.cs).

## Frame rate limits

GPUI limits how often a window redraws when nobody is looking closely, and Gpx does the same (GPUI `window.rs`):

- an **inactive** window redraws at most every `WindowOptions.InactiveFrameInterval` (default 33.333 ms, about 30 fps), unless input
  that changes it arrives at 60 events per second or more (then the limit is off until 1 s after that input stops);
- in **Low Power Mode** every window redraws at most every `LowPowerFrameInterval` (default 33.333 ms), input or not;
- at **serious or critical thermal pressure** at most every `ThermalFrameInterval` (default 16.667 ms).

The longest limit that applies wins; `null` turns one off. Redraws the OS needs at once (live resize, a window being uncovered) are
never delayed. A delayed frame is not lost: it is drawn at the next allowed time, or at once when the limit goes away (the window is
activated, Low Power Mode ends). `window.MinimumFrameInterval` shows the limit in force and `window.Diagnostics.ThrottledFrames` counts
delayed frames. Headless tests (`TestAppContext`) draw without limits, as GPUI's test mode does.

## Native window tabs

On macOS, windows with the same `WindowOptions.TabbingIdentifier` can be tabs of one window. `cx.SystemWindowTabs` (GPUI:
SystemWindowTabController) records which windows are tabs of which, in what order, which tab was active last, and whether the tab bar
shows. Gpx keeps it current when windows open, close, activate or change title, and when the user picks Merge All Windows, Move Tab to
New Window or Show/Hide Tab Bar in the Window menu. Show Next/Previous Tab is done by macOS itself; Gpx does not repeat it. An app that
draws its own tabs reads `Tabs(window.Id)`, re-renders from `Observe`, and moves with `SelectNextTab` / `SelectPreviousTab` or
`NextTabGroupWindow`. One difference from GPUI: every window is recorded, an untabbed one as a group of one.

## Testing

Create a standalone console project to test the `Counter` view above. Start in the GPUI.NET checkout with the pinned SDK on `PATH`:

```sh
GPX_SOURCE=$(pwd -P)
cd "$(mktemp -d)"
cp "$GPX_SOURCE/global.json" .
dotnet new console -n CounterActionCheck --no-restore
dotnet add CounterActionCheck reference "$GPX_SOURCE/src/Gpx.Platform.Headless/Gpx.Platform.Headless.csproj"
```

Save the C# view from [Entities and views](#entities-and-views) as `CounterActionCheck/Counter.cs`. Replace `CounterActionCheck/Program.cs` with this headless test. No Tab is needed because the `Counter` key context is on the root.

```csharp
using Gpx;
using Gpx.Headless;

using var cx = TestAppContext.New(new Size(360, 240));
cx.Update(app => app.BindKeys(new KeyBinding("up", new Increment(), "Counter")));
var window = cx.OpenWindow((_, app) => app.New(() => new Counter()));
cx.Draw();
cx.SimulateKeystrokes("up up");
int count = window.Read(cx.App).Count;
if (count != 2)
    throw new InvalidOperationException($"Expected two increments, got {count}.");
Console.WriteLine("PASS: pressing Up twice changed the count to 2");
```

```sh
dotnet build CounterActionCheck -warnaserror
dotnet run --project CounterActionCheck --no-build
```

GPUI's `#[gpui::test] fn t(cx: &mut TestAppContext)` maps to this.

Run [examples/CounterTests](../examples/CounterTests) in the repository instead of copying it. That project links example views and the repository's test runner.

From the checkout root on Linux, use the SDK pinned in `global.json` on `PATH`. The `./gx` shell wrapper is macOS-only.

| Command | What it does |
|---|---|
| `dotnet run --project examples/CounterTests` | Build and run the in-repository headless counter tests |
| `dotnet run --file scripts/gx.cs -- test --group portable` | Run all portable suites |

See the [Linux command table](DEV-LOOP.md#linux-commands) for build and diagnostics commands.

For a real macOS window with synthetic NSEvents and frame readback, see the [Counter self-test](../examples/Counter/CounterSelfTest.cs) and its [shared runner](../examples/Shared/SelfTestRunner.cs).

## Pitfalls (each one cost us a failing test)

1. **Give pressed and clickable elements a stable id.** `.Active(...)` remembers a press until release, so use
   `.Id("save").Active(...)`. `.OnClick` and `.OverflowYScroll()` without a tracked scroll handle also need an id.
   For repeated rows, use `.Id(("row", ix))`. Paint-only `.Hover(...)` works without an id.
2. **Read state inside the handler, not from the render closure.** Several keystrokes can arrive before the next render. A
   handler that captured `int sel = state.SelectedRow` at render time moves from a stale value. Write
   `state.Read(cx).SelectedRow` inside the handler.
3. **`cx.New<T>(...)` needs the type argument** when the lambda takes the context.
4. **Clicking a button moves focus to it** (as in GPUI). Refocus your text field if you want keys to keep going there.
5. **Tab order is tree order.** Put controls in the tree in the order Tab should visit them.
6. **Give list rows `.WFull()`** to fill the list width. Use `.MinH0()` on a constrained flex parent so the list can scroll instead of growing to fit its rows.
7. **A key that closes its own window**: in self-tests, send only the key-down (`SimulateKey(k, down: true)`); the key-up has no window left.
8. **A string is an element only as a child.** `Render(..) => "hi"` does not compile (CS0029: cannot convert string to IIntoElement).
   Write `Ui.Div().Child("hi")`.
9. **When the focused element disappears, dispatch starts at the root.** A key context on the vanished element no longer applies.
   Before hiding a panel that may hold focus, check `panelFocus.ContainsFocused(window)` and focus the view instead (Workbench does this for cmd-b).
10. **Your own key handlers can run several times before the next render.** A handler that uses rows or a selection captured at render
   time acts on stale data (Kit.Tree had this bug until 01:48). Look the data up inside the handler (pitfall 2).
11. **Accessibility roles need an element id.** Use `.Id("item-3").Role(AccessibilityRole.ListItem).AriaLabel("Item 3")` so the node appears in the accessibility tree.
12. **`OnMouseMove` fires while the mouse is over the element.** Use `OnAnyMouseMove` to clear a hover marker after the pointer leaves. See the Canvas example's `chart:hover-leaves` step.
13. **Give a grid the remaining height with `.Fill()`.** Use `Kit.Tabs(..).Fill()` and `Kit.DataGrid(..).Fill()`. Rows span the grid even
   when the columns do not. To focus a grid, call `DataGridState.FocusHandle.Focus(window)`.
14. **Kit controls follow `cx.SetTheme(..)`.** Kit reads `KitTheme`, which derives from `Gpx.Styling.Theme`. Adjust Kit's tokens
   with `cx.SetKitThemeOverride(..)`.
15. **Native surface targets expose handles, not drawing bindings.** `WgpuSurfaceTarget` and `MetalSurfaceTarget` give you the device,
   queue and texture; bring your own wgpu or Objective-C declarations (Workbench's `WebGpuBinding.cs`, `MetalShaderRenderer.cs`).
   Resize and window close release targets on the main thread and targets have no lease, so encode GPU frames on the main thread.
16. **`Window.OnNextFrame` runs before the next frame's tree is current.** Focus checks inside it still see the old tree; check the
   current tree before you change the UI.

## Renderers

`GPX_RENDERER` overrides `WindowOptions.Renderer`. Set it to `auto` to restore the platform default, or to `wgpu` to
explicitly request wgpu. The examples register a `WgpuRendererFactory` at startup. Auto may try that factory; an explicit
wgpu request tries it when it supports the surface and platform preflight passes. If wgpu cannot start, the window uses
the built-in renderer if it can do so safely. An explicit request that falls back writes the request, reason, and actual renderer
to stderr. CPU aliases select a CPU renderer directly, without a fallback message.
If a window cannot safely switch to its built-in renderer after failed startup, opening it fails with the startup error.
On macOS, `metal` requests built-in Metal and `cg` requests CoreGraphics. Read the actual renderer from
`window.RendererInfo` (`Window.CaptureFrame()` reads back the last presented frame). See [RENDERING.md](RENDERING.md) and [WGPU.md](WGPU.md).
