# Gpx API guide: how to do things

Common calls in the local development API; `...` abbreviates arguments. Complete programs are in the
[examples](../examples). Reference docs: [STYLING.md](STYLING.md) (styling methods, parity matrix),
[API-INPUT.md](API-INPUT.md) (input, focus, actions, keymap, text input), [RENDERING.md](RENDERING.md) and
[WGPU.md](WGPU.md) (renderers), [KIT.md](KIT.md) (ready-made components), [DEV-LOOP.md](DEV-LOOP.md) (build, test and
the checks every change must pass). Backend coverage and limitations: [platform status](PLATFORMS.md).

## To do X, write Y

Use [the example runner](GETTING-STARTED.md#run-examples-from-a-clone) on Linux, Windows or macOS.
It chooses the right host for each example. Entries ending in `Tests.cs` are in `tests/`.

| To do this | Write this | Example |
|---|---|---|
| start an app and open a window | Choose `new LinuxPlatform()`, `new MacPlatform()` or `new WindowsPlatform()`, then `Application.New(platform).Run(cx => cx.OpenWindow(new WindowOptions { ... }, (window, cx) => cx.New<MyView>(c => new MyView(window, c))))` | [WorkbenchLinux](../examples/WorkbenchLinux) on Linux; `Counter/Program.cs` on macOS |
| make a view | `class MyView : IRender<MyView> { public IIntoElement Render(Window window, Context<MyView> cx) => Ui.Div()...; }` | Counter/Counter.cs |
| preview a view | `[Preview] static IIntoElement Sample() => Kit.Button("Save");` then [`gx preview`](DEV-LOOP.md#live-previews) | [KitGallery](../examples/KitGallery/GalleryView.cs) |
| compose views | Keep the `Entity<ChildView>` from `cx.New<ChildView>(...)` and render it with `.Child(childEntity)`. `ChildView` must implement `IRender<ChildView>`; a model entity alone cannot be drawn. | [TextInput example](../examples/Gpx.Testing.Sample/SignUp.cs) |
| redraw readers of a value | keep a [`State<T>`](#simple-state), read `.Value` in `Render`, assign it in a handler | [NotesSettings](../examples/Notes/NotesSettings.cs) |
| redraw after changing a plain field, or run observers | change the field, then `cx.Notify()` | Counter.Add |
| share a model between views/windows | `var store = cx.New<TodoStore>(c => new TodoStore());` once, pass the `Entity<TodoStore>` to each view | ActionsTodo/Program.cs |
| read a model | `store.Read(cx)` | everywhere |
| change a model | `store.Update(cx, (s, c) => s.Add(text, c))` | TodoListView.AddFromInput |
| re-render when another entity changes | `cx.Observe(store, (self, s, cx) => cx.Notify())` in the constructor | TodoListView |
| send typed events from a model | `class TodoStore : IEventEmitter<TodoEvent>` + `cx.Emit<TodoStore, TodoEvent>(new ItemAdded(...))`. Give both type arguments so the event has the declared `TodoEvent` type. | TodoStore.cs |
| listen for events | `cx.Subscribe<TodoStore, TodoEvent>(store, (self, s, e, cx) => ...)`. Give both type arguments for an implicitly typed handler. | SummaryView |
| listen and get the window too | `cx.SubscribeIn<TextInput, TextInputSubmitted>(input, window, (self, input, e, w, cx) => ...)` | TodoListView |
| control a subscription's lifetime | the app retains the registration; keep the `Subscription` only to `Dispose()` it early. `.Detach()` is a no-op | TodoListView |
| run code when an entity is released | `cx.OnRelease(...)` | SummaryView |
| a click handler that changes the view | `.Id("save").OnClick(cx.Listener<ClickEvent>((self, e, w, cx) => ...))` | Counter |
| do async work from a handler | Keep the handler synchronous and call `cx.Spawn(async (weak, app) => { var result = await LoadAsync(); weak.TryUpdate(app, (self, cx) => { self.Result = result; cx.Notify(); }); })`. `TryUpdate` skips a released entity. Click, action, observer, subscriber and defer registrations (also Kit and Components click and change methods, and `TextInput.SetOnChange` / `SetOnSubmit`) reject `async` lambdas at compile time. Cast a synchronous lambda that always throws to the matching `Action<...>`. | `Context<T>.Spawn` |
| cancel work at release or quit | Release cancels an entity's spawned tasks; quit cancels app-level tasks. Pending Gpx timers and background waits are cancelled so synchronous `finally` and `using` cleanup runs, and later waits do not resume the scope. Capture `cx.SpawnToken` before an entity spawn and pass it to cancellable APIs. Gpx drops continuations posted to the stopped scope; it cannot abort external work, unwind an unrelated await, or stop a continuation that bypasses the UI context (`ConfigureAwait(false)`). | `Context<T>.SpawnToken`, `App.Spawn`, `BackgroundExecutor` |
| see callback and Spawn failures | `TestAppContext.RunUntilParked` and `AdvanceClock` throw and clear the first Spawn fault with its original type and message, even if the task was awaited. A headless test that handles a spawned failure itself sets `TestAppContext.FailOnSpawnFault = false` before spawning. On real platforms (and with that opt-out), awaited faults go to the caller; unobserved faults reach `CallbackDiagnostics.OnCallbackException`, or stderr when the faulted task is collected. `TestAppContext.ReportUnobservedSpawnFaults()` forces a collection for tests of that hook. `FailFastOnCallbackException` terminates after a report. | `TestAppContext`, `CallbackDiagnostics` |
| wait on async work in headless tests | `await app.BackgroundExecutor.Timer(delay)` instead of `Task.Delay`, `await app.BackgroundExecutor.Run(...)` instead of `Task.Run`; the virtual clock does not drive real-time awaits. `UiSession.Run` names the pending Spawn count when an action or assertion times out. | `TestAppContext.AdvanceClock`, `BackgroundExecutor` |
| run something later on the UI thread | `cx.Spawn(async app => { await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(2)); /* UI thread again */ })`. The timer follows the virtual clock in headless tests; cancelling the Spawn cancels the wait. `app.Defer(f)` runs "after this update". | `BackgroundExecutor.Timer`, `App.Defer` |
| advance virtual time in a test | `AdvanceClock` starts queued work at the current time, then runs timers and continuations at each deadline up to the target, so chained timers can fire more than once. Frames coalesce at the target; advance in smaller steps to see intermediate frames. | `TestAppContext.AdvanceClock` |
| hover / pressed styles | `.Hover(s => s.Bg(c)).Active(s => s.Bg(c2)).CursorPointer()` | Counter.Button |
| share one hover / pressed style across many elements | Build the `StyleRefinement` once per theme and pass it: `.Hover(hover).Active(pressed).FocusVisible(ring)`. The element keeps that instance (no per-render copy), so don't change it afterwards. `.Hover(StyleRefinement)` replaces an earlier hover refinement; the `Func` overload edits a copy, so chained `Func` calls add up. `Focus` and `InFocus` work the same. | Gpx.Kit `Button` |
| define actions | `public sealed record Increment : IAction;` | Counter.cs |
| bind keys | `cx.BindKeys(new KeyBinding("up", new Increment(), "Counter"))` | Counter/Program.cs |
| format a shortcut for another OS | `KeyDisplay.Format("secondary-s", KeyDisplayOs.Windows)` in `Gpx.ComponentKit`; omit the OS for the host's | [Kit API](../api/Gpx.Kit.txt) |
| disable one lower-priority binding | `cx.BindKeys(new KeyBinding("tab", new Unbind("editor::Indent"), "Editor"))` with the registered action name and matching keystrokes | [Keymap](API-INPUT.md) |
| handle an action | `.KeyContext("Counter").TrackFocus(focus).OnAction(cx.Listener<Increment>((self, a, w, cx) => ...))` | Counter |
| make something focusable / tabbable | `var focus = cx.FocusHandle().TabStop(true);` then `.TrackFocus(focus)` on its element | TodoListView |
| move focus | `window.Focus(handle)`; check with `handle.IsFocused(window)` | TodoListView |
| a text field | `var input = TextInput.New(cx, placeholder: "...")` (an `Entity<TextInput>`), render it as a child, subscribe to `TextInputChanged` / `TextInputSubmitted` | TodoListView |
| buttons, checkboxes, switches | `Kit.Button(label).OnClick(..)`, `Kit.Checkbox(id, value).OnChange(..)`, `Kit.Switch(id, value).OnChange(..)` (`using Gpx.ComponentKit;`). Give same-label buttons in one view distinct `.Id(..)`s. | TodoListView, [Gpx.Kit](KIT.md) |
| a long list (10k+ rows) | `Ui.UniformList("rows", count, (range, w, cx) => range.Select(ix => Row(ix)))` | ElementTests.cs |
| a list whose rows have different heights (chat, log) | `var log = new ListState(count, ListAlignment.Bottom);` + `Ui.List(log, (ix, w, cx) => Message(ix))`; after adding items `log.Splice(at, 0, n)`; jump with `log.ScrollToRevealItem(ix)` | ListTests.cs |
| a tree | `Kit.Tree(id, treeState, roots, key => children, key => label).Height(..).OnActivate((key, w, app) => ..)` | KitGallery/GalleryView.cs |
| a form or a sidebar layout | `Ui.Div().Grid().GridCols("Auto, *")` puts labels beside fields; `.GridCols("200, *")` a 200 px sidebar beside flexible content; `.GridRows("Auto, *, Auto")` header, body, footer. Tracks: `Auto`, `200`/`200px`, `*`/`2*`/`1fr`, `minmax(a, b)`, `min-content`, `max-content`, `25%`; or `GridTrack.Px(200)`, `GridTrack.Fr(2)` | StyleGallery/Gallery.cs |
| a big editable table | `Kit.DataGrid(id, gridState, GridRows.From(keys)).Column("Customer", key => names[key], col => col.Width(220).Editable((key, text, w, app) => ..))`: rows are row keys, columns turn a key into text | Workbench/WorkbenchView.cs |
| drag something inside the window | source: `.Id(..).OnDrag(value, (v, offset, w, app) => app.New<Preview>(_ => new Preview(v)))`; target: `.DragOver<T>(s => s.Bg(..)).OnDrop<T>((v, w, app) => ..)` (matched by the value's type). Add a key binding for people who cannot drag | DragPreviewTests.cs |
| animate a property once | `el.WithAnimation(("fill", run), new Animation(TimeSpan.FromMilliseconds(300)).WithEasing(Easing.EaseOutQuint()), (d, t) => d.W(Length.Px(400 * t)))`; a new id restarts it | AnimationTests.cs |
| animate while a flag is on | render `.WithAnimation(id, anim.Repeat(), ..)` only while the flag is set; frames stop when it is gone | AnimationTests.cs |
| move toward a target with a spring | `el.WithSpring("knob", new SpringAnimation(SpringConfig.Default).To(target), (d, x) => d.W(Length.Px(x)))` | AnimationTests.cs |
| show app-drawn pixels (video, chart) | `var src = SurfaceSource.Create(cx);` produce frames with `src.TryBeginFrame()` / `frame.Submit()` (any thread), render `Ui.Surface(src)` | Workbench/SurfacePanel.cs |
| draw lines, shapes, a chart | `Ui.Canvas((bounds, w, app) => state, (bounds, state, w, app) => w.PaintPath(new PathBuilder(p0).LineTo(p1).CurveTo(p2, ctrl).Close(), color))`; strokes: `PathBuilder.Stroke(points, new StrokeOptions { Width = 4, Join = LineJoin.Round })`; fills take a `Background` (a solid `Rgba`, or `Backgrounds.LinearGradient(angle, Backgrounds.LinearColorStop(from, 0), Backgrounds.LinearColorStop(to, 1))`) | Canvas/CanvasView.cs |
| show an image or icon | `Ui.Img(ImageSource.Path(..) / .Uri(..) / .Image(rgbaImage, key)).ObjectFit(..).Grayscale()`; `Ui.Svg().Source(key, bytes).Size(24).TextColor(..)` (tinted), `.WithTransformation(Transformation.Rotated(rad))` | Canvas/CanvasView.cs |
| manage image memory | `app.DecodedImageCacheBudget` for decoded pixels (8 MiB), `app.ImageTileCacheBudget` for [renderer tiles](PERFORMANCE.md#image-tile-cache) (64 MiB). Call `app.ClearImageTileCache()` after closing a gallery, or `app.DropImage(source)` to reload one image. | |
| draw a surface with your own shader | after the first paint (main thread): `var t = src.TryCreateNativeTarget(out var why);` cast to `WgpuSurfaceTarget` or `MetalSurfaceTarget`, render into its texture on its queue, then `src.PresentNative(t)`. Re-acquire targets after `src.Resized` and after `src.NativeHostChanged` (renderer changed or recovered at the same size). Bring your own wgpu or Metal declarations | Workbench/GpuSurfaceRenderer.cs, MetalShaderRenderer.cs |
| make an element visible to VoiceOver | `.Id("item-3").Role(AccessibilityRole.ListItem).AriaLabel("Item 3").AriaSelected(sel)` (see ACCESSIBILITY.md) | Gpx.Testing.Sample/SignUp.cs |
| scroll a list to an item | `var scroll = new UniformListScrollHandle();` + `.TrackScroll(scroll)` + `scroll.ScrollToItem(ix, ScrollStrategy.Nearest)` | ScrollThreadAffinityTests.cs |
| a scrollable div | `.Id("panel").OverflowYScroll()` | TodoListView |
| keep a rectangle (a caret) in view in a scrolling div | from an element's prepaint: `window.RequestAutoscroll(bounds)`; `TextInput` does this for its caret | AutoscrollTests.cs |
| styled text runs | `new StyledText(text).WithHighlights([(start, end, new HighlightStyle(FontWeight: FontWeight.Bold))])` | ElementTests.cs |
| cut long text with "…" | `.TruncateText()` (end), add `.TextOverflow(TextOverflow.TruncateStart)` or `TruncateMiddle` for paths | TruncateTests.cs |
| show at most N lines | `.LineClamp(2)` | StyleGallery/Gallery.cs |
| make words in a sentence clickable | `Ui.InteractiveText(id, new StyledText(s).WithHighlights(..)).OnClick([(0, 13), (17, 30)], (rangeIndex, w, app) => ..)` | InteractiveTextTests.cs |
| paint something yourself | subclass `Element<TLayout, TPrepaint>` | Canvas/Sparkline.cs |
| open a second window | `cx.OpenWindow(options, (w, cx) => cx.New<Other>(...))`; it returns a `WindowHandle<Other>` | ActionsTodo/SummaryView.Open |
| enter or leave simple fullscreen on macOS | `window.ToggleSimpleFullscreen()`, `window.IsSimpleFullscreen`. Set `WindowOptions.AppOwnsTitlebarDrag` when the app handles titlebar drags. | [Mac window behavior](WINDOW-CHROME.md) |
| open a file with the system application | `cx.OpenWithSystem(path)` | [System services](../src/Gpx/App/App.Displays.cs) |
| observe display changes | `cx.ObserveDisplays((change, app) => ...)`; keep the `Subscription` only to stop early | [Core API](../api/Gpx.txt) |
| expose a custom password field to assistive clients | `.Id("pin").Role(AccessibilityRole.TextInput).AriaSecure()`; the control must also mask its own rendering | [Accessibility](ACCESSIBILITY.md) |
| close a window | `window.Close()`; veto with `window.OnShouldClose((w, app) => bool)` | ActionsTodo |
| change how fast a background window redraws | `new WindowOptions { InactiveFrameInterval = TimeSpan.FromMilliseconds(100) }` (`null` = no limit); same for `LowPowerFrameInterval` and `ThermalFrameInterval`. See [Frame rate limits](#frame-rate-limits) | tests/Gpx.Core.Tests/FrameThrottleTests.cs |
| react to Low Power Mode or heat | `cx.PowerMode`, `cx.ThermalState`; `cx.OnPowerModeChange(app => ..)`, `cx.OnThermalStateChange(app => ..)`; keep the `Subscription` only to stop early | FrameThrottleTests.cs |
| draw your own tab bar for native window tabs | `cx.SystemWindowTabs.Tabs(window.Id)` (titles + handles in tab order), `cx.ObserveSystemWindowTabs(app => ..)` to re-render (it stops when the view is released), `.SelectNextTab(window.Id)` to switch. See [Native window tabs](#native-window-tabs) | tests/Gpx.Core.Tests/WindowTabTests.cs |
| copy and paste with metadata, images or files | `cx.WriteToClipboard(ClipboardItem.FromStringWithMetadata(text, json))`, `cx.ReadFromClipboard()`; in async code prefer `await cx.ReadFromClipboardAsync()` | tests/Gpx.Core.Tests/SystemTests.cs |
| the Linux middle-click selection | `cx.WritePrimaryText(selected)` when the selection changes, `cx.ReadPrimaryText()` on middle click (null on macOS and Windows) | ExecutorThreadTests.cs |
| test without a window server | `TestAppContext.New(size)`, `OpenWindow`, `Draw`, `SimulateClick/SimulateKeystrokes/DispatchAction` | examples/CounterTests |

## Simple state

Use `State<T>` for a value that should redraw its readers. Keep the cell on a view or a shared model.
For example, the button below reads the count through a normal C# property:

```csharp
using Gpx;

public sealed class Tally : IRender<Tally>
{
    readonly State<int> count = new(0, "Count");
    string Label => $"Count: {count.Value}";

    public IIntoElement Render(Window window, Context<Tally> cx) =>
        Ui.Div().Id("add").Role(AccessibilityRole.Button).AriaLabel("Add one")
            .Child(Label)
            .OnClick(cx.Listener<ClickEvent>((self, _, _, _) => self.count.Value++));
}
```

Gpx tracks reads during drawing. A different value schedules a frame for each window that read it.
Views that didn't read it can reuse their trees. If a render stops reading the count, that view stops
depending on it. Equal assignments do nothing (`EqualityComparer<T>.Default`). Several writes in one
update share a frame. The optional name appears in the inspector as `StateChanged`, without the value.

Create, read and write the cell on the UI thread. The first draw binds it to one app. Assigning during
drawing throws, even for an equal value. From `Spawn`, await the background work and assign inside
`weak.TryUpdate` on the UI thread. See [Save As in Notes](../examples/Notes/NotesView.cs).

Use `cx.Notify()` for plain fields, changes inside mutable objects, or to run `Observe` callbacks.
Assigning `.Value` doesn't notify the owning entity or emit an event. Keep `Entity<T>` for lifetime
and shared updates, and use `Emit` and `Subscribe` for events with a payload. [Notes](../examples/Notes)
uses cells for shared settings and observes the store to rerun a search after an edit.

For collections, assign a new snapshot, for example `items.Value = [.. items.Value, next];` for a
`State<string[]>`. This allocates an array and copies every existing entry, O(n) per append. Edits to
items in place don't change the array reference. For large or frequently edited lists, mutate a model
in `Update` and notify it. [Inbox](../examples/Inbox/InboxView.cs) replaces filtered rows and notifies
after an in-place star change.

## Entities and views

GPUI's `impl Render for Counter { fn render(...) -> impl IntoElement }` plus `cx.new(|_| Counter { count: 0 })` becomes
an `IRender<T>` class created with `cx.New`. This `Counter.cs` (used by the [standalone test](#testing)) also handles an
`Increment` action when the view has focus:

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

- `Context<T>` is an `App` plus the current entity; pass it wherever an `App` is wanted.
- `cx.Listener<TEvent>(...)` gives the handler `self` (the view) and a `Context<T>`, like GPUI's `cx.listener`.
- Parameterless constructor: `cx.New(() => new Counter())`. If the lambda takes the context, give the type argument:
  `cx.New<Counter>(context => ...)`.
- A child view renders again when a `State<T>` it read changes, when it or an entity it read notified or
  animated, when its inherited text style or a global changed, or when the window refreshed (`window.Refresh()`; focus,
  resize, activation and appearance changes refresh it too). Otherwise its last element tree is laid out again, and when
  every box lands where it was, the hitboxes, listeners and scene primitives it registered last time are replayed. The
  parent of a notified view does not render again. `GPX_VIEW_REUSE=0` renders every view on every frame, as GPUI does.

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

Each window gets its own view; all hold the same `Entity<TodoStore>`. Entities created in the `OpenWindow` callback are
released when the window closes, ending their subscriptions. [examples/ActionsTodo](../examples/ActionsTodo)'s self-test
opens a second window, edits the store from there, closes it with cmd-w and checks the first window still updates.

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

- Key dispatch starts at the focused element, or at the root when nothing is focused. A root key context applies either way.
- Tab order follows the element tree. Tab and shift-tab move between `TabStop(true)` handles when no binding handles them.
- Clicking a focusable control (such as a `Button`) focuses it. To keep Enter or Space going to a text field, refocus it
  in the click handler (ActionsTodo does this after "Add").
- Keystroke syntax: `"cmd-shift-z"`, `"up"`, `"cmd-enter"`, `"space"`; sequences are space-separated in tests (`"b u y"`).

Details: [API-INPUT.md](API-INPUT.md).

## Styling

A fluent chain on `Ui.Div()` named after GPUI's Tailwind-like methods: `.Flex().FlexCol().Gap2().P4().Bg(color).RoundedMd()`.
Colors: `Colors.Rgb(0x1e1e2e)`. Lengths: `Length.Px(26)`, `Length.Fraction(0.5f)`, `Length.Rems(1)`. The full list and
the gaps: [STYLING.md](STYLING.md); gallery: [examples/StyleGallery](../examples/StyleGallery).

## Lists

```csharp
var scroll = new UniformListScrollHandle();
var rows = Ui.UniformList("rows", 10_000, (range, window, app) => range.Select(index =>
    (IIntoElement)Ui.Div().Id(("row", index)).WFull().H(Length.Px(26)).Child(index.ToString())))
    .TrackScroll(scroll)
    .Flex1().WFull();
var content = Ui.Div().Flex().Flex1().MinH0().Child(rows);
```

Keep `scroll` in view state to call `ScrollToItem` or read `VisibleRange`. Every row must have the same height. A flex
parent with a constrained height needs `.MinH0()` (or a definite height) so the list can shrink and scroll.

For rows of different heights, keep a `ListState` and use `Ui.List(state, (index, window, app) => Row(index))`.
Call `state.Splice(start, removed, inserted)` when the collection changes, `Reset(count)` to replace it, and
`ScrollToRevealItem(index)` to bring a row into view. The scrollbar uses measured heights and their mean for unseen
rows. Dragging to the end aligns the last row with the bottom even if its height was unknown.

Both lists (and any `Div` with `.OverflowScroll()` / `.OverflowYScroll()` / `.OverflowXScroll()`) show an overlay
scrollbar only while content overflows. Behavior follows the platform's `App.ScrollbarSettings` (updated live via
`App.ObserveScrollbarSettings` when system settings change):

- **Auto-hide vs always-visible** (macOS "Show scroll bars", Windows "Always show scrollbars" / `DynamicScrollbars`,
  Linux `org.gnome.desktop.interface` `overlay-scrolling` / GTK `settings.ini` / `GTK_OVERLAY_SCROLLING`): in auto-hide
  mode an idle scrollbar paints nothing and inserts no hit strip, so controls at the right or bottom edge stay clickable.
  Scrolling reveals the bar for 1.2 s (paused while hovered or dragged). In always-visible mode the bar stays painted.
- **Hit area**: while visible and unhovered, the thin 6 px thumb takes presses only over a tight 10 px edge strip,
  leaving the 10–14 px band to content; hovering or dragging widens the thumb to 10 px and the strip to 14 px. When
  content does not overflow, no strip is inserted. Use `.ScrollbarHidden()` to hide the bar completely.
- **Track click**: clicking the track outside the thumb pages one viewport or jumps to the clicked spot according to the
  platform setting (macOS `AppleScrollerPagingBehavior`, GTK `gtk-primary-button-warps-slider`, Windows defaults to page).
  Holding Alt/Option inverts that mode.
- **Keyboard**: focused scroll containers handle `PageDown`, `PageUp`, `Home`, and `End` when no focused child consumes them.

`Ui.List` keeps a visible row while the list element and the data its builder read stay the same. Read each row's
model inside the callback so notifying that model rebuilds only its row. If you change data outside an entity, call
`state.RemeasureItems(new ItemRange(index, index + 1))` to rebuild that row, or `state.Remeasure()` for all rows.
Keep side effects out of the callback. A new list element, such as one returned when the owning view renders again,
starts with no kept rows.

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

Like GPUI (`window.rs`), Gpx limits redraws when nobody is looking closely:

- an **inactive** window redraws at most every `WindowOptions.InactiveFrameInterval` (default 33.333 ms, about 30 fps),
  unless input that changes it arrives at 60 events per second or more (then the limit is off until 1 s after it stops);
- in **Low Power Mode** every window redraws at most every `LowPowerFrameInterval` (default 33.333 ms), input or not;
- at **serious or critical thermal pressure**, at most every `ThermalFrameInterval` (default 16.667 ms).

The longest applicable limit wins; `null` turns one off. Redraws the OS needs at once (live resize, uncovering) are
never delayed. A delayed frame is drawn at the next allowed time, or at once when the limit goes away (activation, Low
Power Mode ends). `window.MinimumFrameInterval` shows the limit in force and `window.Diagnostics.ThrottledFrames` counts
delayed frames. Headless tests (`TestAppContext`) draw without limits, like GPUI's test mode.

## Native window tabs

On macOS, windows with the same `WindowOptions.TabbingIdentifier` can be tabs of one window. `cx.SystemWindowTabs` (GPUI:
SystemWindowTabController) tracks which windows are tabs of which, their order, the last active tab and whether the tab
bar shows. It updates when windows open, close, activate or change title, and on Merge All Windows, Move Tab to New
Window and Show/Hide Tab Bar. macOS handles Show Next/Previous Tab itself. An app that draws its own tabs reads
`Tabs(window.Id)`, re-renders from `cx.ObserveSystemWindowTabs`, and moves with `SelectNextTab` / `SelectPreviousTab` or
`NextTabGroupWindow`. Unlike GPUI, every window is recorded; an untabbed one is a group of one.

## Testing

A standalone console test for the `Counter` view above (GPUI's `#[gpui::test] fn t(cx: &mut TestAppContext)`). Start in
the checkout with the pinned SDK on `PATH`:

```sh
GPX_SOURCE=$(pwd -P)
cd "$(mktemp -d)"
cp "$GPX_SOURCE/global.json" .
dotnet new console -n CounterActionCheck --no-restore
dotnet add CounterActionCheck reference "$GPX_SOURCE/src/Gpx.Platform.Headless/Gpx.Platform.Headless.csproj"
```

Save the C# view from [Entities and views](#entities-and-views) as `CounterActionCheck/Counter.cs` and replace
`CounterActionCheck/Program.cs` with this. No Tab is needed because the `Counter` key context is on the root.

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

In the repository, run [examples/CounterTests](../examples/CounterTests) (`dotnet run --project examples/CounterTests`)
instead of copying it; it links example views and the repository's test runner. Other commands are in the
[Linux command table](DEV-LOOP.md#linux-commands). For a real macOS window with synthetic NSEvents and frame readback,
see the [Counter self-test](../examples/Counter/CounterSelfTest.cs) and its
[shared runner](../examples/Shared/SelfTestRunner.cs).

## Pitfalls

1. **Give pressed and clickable elements a stable id.** `.Active(...)` remembers a press until release, so use
   `.Id("save").Active(...)`. `.OnClick` and `.OverflowYScroll()` without a tracked scroll handle also need an id. For
   repeated rows use `.Id(("row", ix))`. Paint-only `.Hover(...)` works without one.
2. **Read state inside the handler, not from the render closure.** Several keystrokes can arrive before the next
   render, so a handler that captured `int sel = state.SelectedRow` (or rows) at render time acts on stale data. Write
   `state.Read(cx).SelectedRow` inside the handler.
3. **Focus, tab order, `cx.New<T>` type arguments and list sizing**: see the bullets under
   [Entities and views](#entities-and-views), [Actions, keys and focus](#actions-keys-and-focus) and [Lists](#lists).
   List rows need `.WFull()` to fill the list width.
4. **A key that closes its own window**: in self-tests send only the key-down (`SimulateKey(k, down: true)`); the key-up
   has no window left.
5. **A string is an element only as a child.** `Render(..) => "hi"` fails with CS0029 (cannot convert string to
   IIntoElement). Write `Ui.Div().Child("hi")`.
6. **When the focused element disappears, dispatch starts at the root**, and its key context no longer applies. Before
   hiding a panel that may hold focus, check `panelFocus.ContainsFocused(window)` and focus the view instead (Workbench
   does this for cmd-b).
7. **Accessibility roles need an element id.** `.Id("item-3").Role(AccessibilityRole.ListItem).AriaLabel("Item 3")`.
8. **`OnMouseMove` fires only while the mouse is over the element.** Use `OnAnyMouseMove` to clear a hover marker after
   the pointer leaves (Canvas example step `chart:hover-leaves`).
9. **Give a grid the remaining height with `.Fill()`**: `Kit.Tabs(..).Fill()` and `Kit.DataGrid(..).Fill()`. Rows span
   the grid even when the columns do not. Focus a grid with `DataGridState.FocusHandle.Focus(window)`.
10. **Kit controls follow `cx.SetTheme(..)`.** Kit reads `KitTheme`, derived from `Gpx.Styling.Theme`; adjust its tokens
   with `cx.SetKitThemeOverride(..)`.
11. **Native surface targets expose handles, not drawing bindings.** `WgpuSurfaceTarget` and `MetalSurfaceTarget` give
   the device, queue and texture; bring your own wgpu or Objective-C declarations (Workbench's `WebGpuBinding.cs`,
   `MetalShaderRenderer.cs`). Resize and close release targets on the main thread and targets have no lease, so encode
   GPU frames on the main thread.
12. **`Window.OnNextFrame` runs before the next frame's tree is current.** Focus checks inside it see the old tree; check
   the current tree before changing the UI.
13. **Notify after changing plain fields.** [`State<T>.Value`](#simple-state) tracks assignments. After a change to
   untracked data, even in an `OnNextFrame` callback, a view can keep showing the old value. Call `cx.Notify()`,
   observe the entity that holds it (`cx.Observe`), or call `window.Refresh()`. Untracked data read only while a canvas paints
   needs `window.RefreshPaint()`. [GPX2001](ANALYZERS.md#gpx2001) warns when a handler or context method has a path
   that changes rendered view or model state without notifying. The code fix adds the call when it can run on every path.
   To catch missed changes at runtime, run a Debug build with [`GPX_CHECK_VIEW_REUSE=1`](PERFORMANCE.md#stale-views).
   Reproduce the problem with the inspector closed, then look for **stale view** in its frame section.

## Renderers

`GPX_RENDERER` overrides `WindowOptions.Renderer`: `auto` restores the platform default, `wgpu` requests wgpu. The
examples register a `WgpuRendererFactory` at startup. Auto may try it; an explicit wgpu request tries it when it
supports the surface and the platform preflight passes. If wgpu cannot start, the window falls back to the built-in
renderer when that is safe, and an explicit request that falls back prints the request, reason and actual renderer to
stderr. If a safe switch is impossible, opening the window fails with the startup error. CPU aliases select a CPU
renderer directly, without a fallback message. On macOS, `metal` requests built-in Metal and `cg` CoreGraphics. Read
the actual renderer from `window.RendererInfo`; `Window.CaptureFrame()` reads back the last presented frame. See
[RENDERING.md](RENDERING.md) and [WGPU.md](WGPU.md).
