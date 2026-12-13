# Analyzers

The `Gpx` package includes Roslyn analyzers that report Gpx mistakes while you type and when you build. You don't need to
install or configure anything: a project that references `Gpx`, or any package that depends on it, runs them. Each rule has
an ID of the form `GPXnnnn`, a severity, and a section on this page that explains the problem and the fix. The
diagnostic's help link opens that section.

The analyzers only add earlier failures. Every runtime check stays in place, and so does every `[Obsolete(error: true)]`
guard overload. A build that turns the analyzers off still gets the guards' compile errors and the runtime exceptions.

Related: [API guide](API-GUIDE.md) for the callback and `Spawn` patterns the rules enforce, and [Packaging](PACKAGING.md) for how
the analyzer DLLs ship.

## Repository checks

The separate [architecture analyzer](../tools/Gpx.Architecture.Analyzers/ArchitectureAnalyzer.cs)
runs on framework projects in this checkout. Applications and copied Kit components do not need it.
It is a private build dependency, not one of the analyzers in the Gpx package.

| ID | Severity | What fails or needs review |
| --- | --- | --- |
| GPA001 | Error | A forbidden Gpx assembly reference, even if no type is used. Core references no Gpx layer. Platform backends and the renderer depend only on core. Desktop combines the native implementations. Kit can depend on Components. Testing may use Headless, and Testing.Mac may use Testing and Mac. |
| GPA002 | Error | An owner exposes a writable field, setter, writable ref, array or common mutable collection. A readonly list field still permits edits. Window has hand-written facade setters for checked or delegated changes. The owner list is explicit in `IsOwner`; add new owners there. This is not deep immutability. |
| GPA003 | Error | Direct blocking calls such as `Task.Wait()`, `task.Result`, `Thread.Sleep` and awaiter `GetResult()` in owners or named frame methods. The rule does not follow calls into helpers, lambdas or local functions. |
| GPA004 | Warning | Explicit array and collection construction or LINQ materialization inside a frame loop. This does not detect every allocation. Keep running allocation benchmarks. |
| GPA005 | Warning | A subsystem constructor takes more than six distinct non-special reference types. |
| GPA006 | Warning | A subsystem method has over 30 conditional, loop, switch arm, switch case or catch operations. This is a review signal, not a limit on file size. |
| GPA007 | Error | Reflection on `System.Type` with constant non-public binding flags. The two debug-only hot reload probes inspect metadata intentionally. SDK trimming and AOT analysis remain enabled for cases the rule cannot infer. |
| GPA008 | Error | An app unit (`AppAssets`, `AppSystemEvents`, `AppLifecycle`, `AppSubscriptions`, `AppGlobals`, `AppWindows`) references another app unit: a member, a field or local of its type, or a new instance. Units talk only to `AppCore`, the hub that wires them; add the operation to `AppCore` and forward it there. |

CI promotes warnings to errors. The [architecture tests](../tests/Gpx.Analyzers.Tests/ArchitectureTests.cs)
check the evaluated project graph, cycles and build settings, and compile positive and negative examples.
Run `./gx test --suite Gpx.Analyzers.Tests --filter architecture/` from the checkout.
See [the API change workflow](VERSIONING.md#workflow-for-a-public-api-change-now) for the separate review gate.

## Rules

| ID | Severity | Title |
| --- | --- | --- |
| [GPX0001](#gpx0001) | Error | Async lambda, method group or discarded task passed to a synchronous Gpx callback |
| [GPX0101](#gpx0101) | Error | Invalid constant keystroke text |
| [GPX0102](#gpx0102) | Error | Invalid constant key context or context predicate |
| [GPX0103](#gpx0103) | Error | Constant argument that the API always rejects |
| [GPX2001](#gpx2001) | Warning | A path changes rendered view or model state without a notify |
| [GPX2002](#gpx2002) | Warning | Render notifies the view it is rendering |
| [GPX2003](#gpx2003) | Error | Observer re-triggers the source it observes |
| [GPX5001](#gpx5001) | Warning | App-wide registration from an entity outlives the entity |
| [GPX5002](#gpx5002) | Warning | `SurfaceSource.Create(App)` is never disposed |
| [GPX5003](#gpx5003) | Error or Warning | Window used after `Close` |
| [GPX3001](#gpx3001) | Error | Main-thread Gpx API used off the main thread |
| [GPX3002](#gpx3002) | Warning | Main-thread Gpx API after `ConfigureAwait(false)` |
| [GPX3003](#gpx3003) | Error | Blocking wait on a `Spawn` or `Timer` task on the main thread |
| [GPX4001](#gpx4001) | Warning | `Spawn` body uses leased state or a context captured from outside |
| [GPX4002](#gpx4002) | Warning | Throwing `WeakEntity` access after an await |
| [GPX4003](#gpx4003) | Warning | Captured entity, window or handle used after an await |
| [GPX4004](#gpx4004) | Info | `Task.Delay` or `Task.Run` awaited in a `Spawn` body |
| [GPX8001](#gpx8001) | Error | Action listener for an abstract or interface action type |
| [GPX8002](#gpx8002) | Warning | Action class compared by reference |
| [GPX8003](#gpx8003) | Warning | Two action types share an action name |
| [GPX8004](#gpx8004) | Warning | Global read but never set |
| [GPX1001](#gpx1001) | Error | Entity read or updated while it is already leased |
| [GPX1002](#gpx1002) | Error | Entity used as an element when its type cannot render |
| [GPX1005](#gpx1005) | Error | Element state borrowed again inside its own callback |
| [GPX1006](#gpx1006) | Error/Warning | Entity read or updated after it was released |
| [GPX1003](#gpx1003) | Warning | Entity created on every render |
| [GPX1004](#gpx1004) | Warning | Context<T> stored beyond its callback |
| [GPX6001](#gpx6001) | Error | Paint call outside the paint phase |
| [GPX6003](#gpx6003) | Error | `DeferDraw` outside the prepaint phase |
| [GPX6004](#gpx6004) | Error | `UseState` or `UseKeyedState` outside rendering |
| [GPX6005](#gpx6005) | Error | Frame-scoped input registration outside a frame |
| [GPX6006](#gpx6006) | Error | Element keeps state between frames but has no id |
| [GPX6007](#gpx6007) | Warning | Lasting registration made on every render |
| [GPX7001](#gpx7001) | Warning | Render-scoped state requested with the same key on every iteration |
| [GPX7002](#gpx7002) | Warning | Handle that keeps state between frames created on every render |
| [GPX6008](#gpx6008) | Warning | Kit overlay in an app that never calls `Kit.Root` |
| [GPX6009](#gpx6009) | Warning | Two Kit buttons with the same label and no id in one Render |
| [GPX7003](#gpx7003) | Warning | Cached view reads a global it doesn't observe |
| [GPX7004](#gpx7004) | Warning | Two `UseState` calls of one type on one line share one entity |

## Suppressing a diagnostic

Fix the code if you can. Every rule documents a fix, and most offer it as a code fix (light bulb, or `dotnet format analyzers`).
When the diagnostic is wrong for your code:

- For one place, wrap the code in `#pragma warning disable GPX0001` and `#pragma warning restore GPX0001`, with a comment saying why.
- For a file or folder, add `dotnet_diagnostic.GPX0001.severity = none` to `.editorconfig`. Use `warning` instead to keep the
  diagnostic but stop it failing the build.
- To turn off every GPX rule, set `<RunAnalyzers>false</RunAnalyzers>` (this turns off all analyzers), or remove the
  analyzers from the package reference with `<PackageReference Include="Gpx" Version="..." ExcludeAssets="analyzers" />`.
- Inside this repository, `-p:GpxAnalyzers=false` builds the examples and tests without them.

A false positive is a bug in the rule. Please report it with the smallest code that triggers it.

<a id="gpx0001"></a>
## GPX0001: async callback bound to a synchronous callback parameter

**Severity:** Error. **Category:** `Gpx.Async`. **Code fix:** yes, when an `App` or `Context<T>` is in reach.

Gpx calls listeners, observers, `Update` and `Read` callbacks synchronously. An async lambda for such a callback returns at
its first `await`. Gpx never awaits the rest. That code then runs on a later turn, after the entity lease, the event
dispatch or the update has ended, so it can see state that has since changed. When the delegate returns `void`, any exception
it throws is unobserved.

Most of these calls already fail with CS0619, because Gpx has an `[Obsolete(error: true)]` guard overload that takes the
async shape. GPX0001 covers the shapes that get past those guards:

- an `async void` method group, as in `OnClick(Clicked)`;
- an explicit cast, as in `OnClick((Action<ClickEvent, Window, App>)(async (e, w, app) => ...))`;
- explicit type arguments, as in `entity.Update<Task>(cx, async ...)` or `GridActions.Wire<int>(..., async () => ...)`;
- a generic result inferred as a task, as in `entity.Read(cx, async (s, app) => { ...; return 1; })`;
- callback parameters that have no guard, such as `new Subscription(async () => ...)`;
- a lambda that is not async but returns a task from its expression body, as in `OnClick((e, w, app) => SaveAsync())`. The
  lambda binds to the `Action` overload, so the task is dropped and its fault is lost. A `ValueTask` there binds to the guard
  overload and gets CS0619 instead. `SaveAsync().ConfigureAwait(false)` drops the same task (the configured awaitable is not
  task-like, so even a `ValueTask` then binds to `Action`) and is reported too. Calls into Gpx itself, such as `app.Spawn(...)` or
  `window.Prompt(...)`, are not reported,
  because Gpx tracks those tasks. An explicit discard (`_ = SaveAsync()`) is not reported either. A method group that returns a
  task cannot bind to a `void` callback at all; the compiler reports CS0407.

The rule checks arguments for delegate parameters of public methods and constructors in `Gpx`, `Gpx.Components` and `Gpx.Kit`
whose delegate returns `void` or a type that is not task-like. That includes a type parameter like the `R` of `Update<R>`.

```csharp
// GPX0001: the cast picks the synchronous OnClick, which does not await the lambda.
Ui.Div().OnClick((Action<ClickEvent, Window, App>)(async (e, w, app) => await SaveAsync()));

// GPX0001: Update<Task> runs the lambda inside the lease and ignores the task.
_ = entity.Update<Task>(app, async (state, cx) => await state.LoadAsync());
```

Fix: keep the callback synchronous and start the async work with `Spawn`. Apply the result in a separate synchronous update:

```csharp
Ui.Div().OnClick((e, w, app) => app.Spawn(async _ => await SaveAsync()));

entity.Update(app, (state, cx) => cx.Spawn(async (weak, later) =>
{
    var data = await LoadAsync();
    weak.Update(later, (s, scx) => { s.Data = data; scx.Notify(); });
}));
```

### The code fix

The fix is titled "Run the code after the first await in `receiver.Spawn`". It keeps everything that ran inside the callback
there, and moves only the code that already ran after the callback returned. For a lambda that drops a task, it awaits the task
in `Spawn` so its fault is reported: `(e, w, app) => SaveAsync()` becomes
`(e, w, app) => { var pending = SaveAsync(); app.Spawn(async _ => await pending); }`.

```csharp
// Before: GPX0001.
counter.Update(app, (Action<Counter, Context<Counter>>)(async (state, cx) =>
{
    state.Count++;
    cx.Notify();
    await state.SaveAsync();
    Log("saved");
}));

// After the fix.
counter.Update(app, (Action<Counter, Context<Counter>>)((state, cx) =>
{
    state.Count++;
    cx.Notify();
    var pending = state.SaveAsync();
    cx.Spawn(async (_, _) =>
    {
        await pending;
        Log("saved");
    });
}));
```

- The statements before the first `await` and the awaited expression still run inside the callback, under its lease.
- The receiver is the callback's last `App` or `Context<T>` parameter, renamed if it is a discard. Without one, the fix uses an
  `App` or `Context<T>` local or parameter in scope.
- The callback returns the `Spawn` task when its delegate returns `Task`, or when the call's value is used and a synchronous
  `Update<R>` overload can take it.
- It also fixes CS0619 on the guard overloads, when a synchronous overload with the same parameter exists.

The fix is offered only when all of these hold:

- The first `await` is a plain statement of the body: `await E;`, `x = await E;` or `var x = await E;`. Alternatively, the whole
  expression body is `await E`.
- `E` is a `Task`, a `ValueTask` (awaited once, as before), `Task.Yield()`, or one of their `ConfigureAwait` forms.
- The moved code does not use the callback's `Context<T>`, its `Window`, the entity state, or a local computed from them. Code
  like that needs `weak.Update(later, ...)`, as in the example above. Write it by hand.
- The body has no `goto`, and the code that moves captures no `ref` or ref-struct variables.

Otherwise you get the diagnostic and no fix. The fix also offers nothing for method groups, anonymous methods, callbacks with no
`App` in reach, or callbacks whose delegate returns something other than `void` or `Task`.

The original code is the bug GPX0001 reports, so the fix can't preserve its behavior exactly. Three differences remain, each pinned
by a before-and-after test that runs on a headless app (`GPX0001/fix/runtime/difference 1` to `3`):

1. If the awaited task has already completed, the rest of the body used to run inside the callback. It now runs after the
   callback returns.
2. If the entity is released before the rest runs, the rest is cancelled with the entity's `Spawn` scope. It used to run anyway,
   against the released entity.
3. An exception thrown before the first `await` used to be posted to the dispatcher, because an async `void` lambda never throws
   to its caller. It now propagates out of the call that runs the callback, such as `Update`.

### GPX0001 and the guard overloads

A call that binds to an `[Obsolete(error: true)]` guard gets CS0619 only, never GPX0001 as well. The analyzer skips calls that
already bind to such an overload. Each async callback therefore gets exactly one error: CS0619 from the guard, or GPX0001 when
the call gets past the guard. The guards stay in Gpx, because a consumer can turn analyzers off.

### What GPX0001 does not see

The rule follows an async function only to the argument it is passed as. It does not report:

- your own wrapper methods: `ClickTarget(async (e, w, app) => ...)`, where `ClickTarget` passes the delegate on to `OnClick`;
- a delegate stored in a local, field or property first, then passed;
- CLR events such as `window.AccessibilityTreeChanged += async (w, tree) => ...`;
- a task dropped inside a `void` method or local function that is passed as a method group, such as
  `void Clicked(ClickEvent e, Window w, App app) => SaveAsync();` with `OnClick(Clicked)`;
- a task dropped in a block body, as in `(e, w, app) => { SaveAsync(); }`.

<a id="gpx0101"></a>
## GPX0101: invalid constant keystroke text

**Severity:** Error. **Category:** `Gpx.Keymap`. **Code fix:** for a single misspelled modifier.

`Keystroke.Parse` and the `KeyBinding` constructors throw `FormatException` when the text does not parse: an unknown or
repeated modifier, a missing key, an unknown key name, `secondary` combined with `ctrl` or `cmd`, or a binding with no keystrokes.
Bindings are usually built at startup, so the app fails before its first window. GPX0101 reports constant text that fails, using
the same parser source file (`src/Gpx/Keymap/KeymapSyntax.cs`) that Gpx runs.

```csharp
cx.BindKeys(new KeyBinding("cmd-shfit-z", new Redo()));   // GPX0101: unknown or repeated modifier 'shfit'
var k = Keystroke.Parse("ctrl-");                          // GPX0101: missing key
new KeyBinding("secondary-ctrl-k", new Find());            // GPX0101: 'secondary' cannot be combined with 'ctrl' or 'cmd'
```

Fix: write modifiers and the key separated by `-`, and the keystrokes of a sequence separated by spaces: `"cmd-shift-z"`,
`"cmd-k left"`. When one modifier is misspelled and exactly one modifier name is within two edits of it, the code fix corrects the
string literal (`"cmd-shfit-z"` becomes `"cmd-shift-z"`). Other errors have no fix, because the intended keystroke is your choice.

The rule checks string constants: literals, `const` fields and folded concatenations, including each branch of `?:`. It does not see
text built at run time, a string passed through a local variable, keymap JSON (`LoadKeymap`), test-driver keystrokes
(`SimulateKeystrokes`, `Press`) or display-only shortcut text (`Kit.MenuItem(...).Shortcut(...)`, `PlatformMenuItem.KeyEquivalent`).

<a id="gpx0102"></a>
## GPX0102: invalid constant key context or context predicate

**Severity:** Error. **Category:** `Gpx.Keymap`. **Code fix:** no.

A key context (`.KeyContext("Editor mode=full")`, `KeyContext.Parse`, `new KeyContext(...)`, or a string converted to
`KeyContext`) is a list of identifiers and `key=value` pairs. A binding's context predicate (`new KeyBinding(keys, action,
"Editor && !ReadOnly")`, `KeyBindingContextPredicate.Parse`) combines identifiers with `!`, `==`, `!=`, `&&`, `||`, `>` and
parentheses. Both parsers throw `FormatException` on other text. `.KeyContext("...")` parses during every render, so a bad
constant there throws while the window lays out.

```csharp
new KeyBinding("up", new Inc(), "Counter &&");   // GPX0102: unexpected end of context predicate
Ui.Div().KeyContext("Editor && mode");           // GPX0102: a key context has no operators
```

Fix: correct the text. A blank binding context means a global binding and is valid; `"mode ="` is a valid key context (an empty
value). There is no code fix. The rule checks string constants the same way as GPX0101, with the same parser source file. Predicates
longer than 1,024 characters are not checked.

<a id="gpx0103"></a>
## GPX0103: constant argument that the API always rejects

**Severity:** Error. **Category:** `Gpx.Arguments`. **Code fix:** no.

Some Gpx calls check an argument and throw when it is out of range. When that argument is a constant the call throws on every run,
so GPX0103 reports it at compile time. The runtime checks stay.

| Call | Reported constant | Runtime exception |
| --- | --- | --- |
| `ImageSource.Uri(...)` | text or `new Uri(text)` that does not start with `http:` or `https:`, or a `UriKind.Relative` URI | `ArgumentException`, `UriFormatException` or `InvalidOperationException` |
| `App.OpenUrl(...)` | text with no `:` that does not start with `/` or `\` | `ArgumentException` |
| `App.OpenWithSystem(...)` | `""` or `null` | `ArgumentException` |
| `new Animation(...)` | a negative `TimeSpan` built from constants (`TimeSpan.FromMilliseconds(-200)`, `-TimeSpan.FromSeconds(1)`, `new TimeSpan(...)`) | `ArgumentOutOfRangeException` |
| `WithAnimations(id, ..., animator)` | `[]`, an empty array, `Array.Empty<Animation>()` or `null` | `ArgumentException` |
| `SurfaceSource.Create(cx, ...)` | `maxFramesInFlight` below 1 | `ArgumentOutOfRangeException` |

```csharp
Ui.Img(ImageSource.Uri(new Uri("file:///logo.png")));             // GPX0103: use ImageSource.Path
new Animation(TimeSpan.FromMilliseconds(-200));                    // GPX0103: negative duration
```

Fix: pass a value the call accepts. The message names the fix for each call. There is no code fix, because the right value is
your choice.

`App.OpenUrl` accepts a rooted path such as `/tmp/x` on Linux and macOS and rejects it on Windows, so the rule reports only text
that is relative on every OS. A `TimeSpan` less than one tick below zero rounds to zero and is not reported. Values computed at
run time are not checked.

<a id="gpx2001"></a>
## GPX2001: rendered state changed without a notify

**Severity:** Warning. **Category:** `Gpx.Notify`. **Code fix:** yes, when the body returns void and has no explicit `return`,
`throw`, `break` or `goto`.

Assignments to [`State<T>.Value`](API-GUIDE.md#simple-state) redraw readers and don't need a notify.
They don't cover writes to plain fields in the same handler. GPX2001 can't detect in-place edits behind `.Value`.
A click listener that changes a field `Render` reads and returns can leave the old frame on screen. The test
`GPX2001/evidence` clicks a headless window: without a notify the view does not render again, with one it does.

The rule starts at each view type `T : IRender<T>`:

1. It collects the fields and auto-properties of `T` that `Render` reads through `this`, directly or in a method or property
   getter of `T` that `Render` calls, following helper chains. It also tracks model members read through
   `store.Read(cx).Value`, a local holding that result, or `store.Read(cx, (s, _) => s.Value)`. Reads inside
   `Render`'s listeners, observers and `Spawn` bodies don't count.
2. It finds writes to those members through `this` or the callback's state parameter: assignment, compound assignment, `++`,
   `--`, `??=`, an element store (`list[i] = x`), or a mutating call on a BCL collection (`Add`, `Remove`, `Clear`, ...). Writes
   count in a `Context<T>.Listener`, `Entity<T>.Update`, `Observe` or `Subscribe` callback, or any other callback the timing table
   lists as leased, that takes `T` and `Context<T>`. They also count directly in an instance method of `T` that takes
   `Context<T>`, and through `this` in a raw element listener or other deferred callback inside `T`, such as
   `.OnClick((e, w, app) => Count++)`. For models, the rule matches reads to writes in the same compilation,
   in methods taking the model's context and callbacks in views or types with their own context methods.
3. It reports the first write in each body with a normal path through that write that misses the notification.
   A return before the write is fine. A return between the write and `cx.Notify()` isn't. A helper that notifies
   the same context, `cx.Entity.Notify(cx)`, `cx.Notify(cx.EntityId)`, `window.Refresh()`, `RequestAnimationFrame()`
   and `App.RefreshWindows()` count. Passing the context to an unrelated call, `Emit` alone and `RefreshPaint` don't.

```csharp
public IIntoElement Render(Window window, Context<Counter> cx) =>
    Ui.Div().Child(Count.ToString())
        .OnClick(cx.Listener<ClickEvent>((self, e, w, c) => self.Count++)); // GPX2001
```

Fix: notify after the change. In a raw element listener, call `w.Refresh()`, or register it with `cx.Listener` and notify its
context. The code fix appends the call on the body's `Context<T>` parameter, turns an expression body into a block, and names a
discarded context parameter (a lone `_` is a real parameter and is used as is):

```csharp
        .OnClick(cx.Listener<ClickEvent>((self, e, w, c) => { self.Count++; c.Notify(); }));
```

The code fix is not offered for raw listeners, when the callback returns a value (`Update<R>`, where a block would change the
overload), or when an early `return` or `throw` could skip the appended call.

Not reported:

- writes in `Render` itself, in the helpers it calls, and in constructors;
- writes in `ObserveSelf` and `Observe(cx.Entity, ...)` callbacks. They run because `T` just notified, so the window is already
  dirty, and a notify there would loop (GPX2003);
- writes in a private method of `T` when every call to it sits in a body that notifies `T` or refreshes. Calling it and passing
  the context on doesn't count. Only one level of callers is checked;
- writes in object initializers (`new T(c) { Title = x }` in a `New` builder): the entity is being created.

Known gaps:

- writes to `T` from code in another type, such as `view.Update(app, (v, c) => v.Count++)` in `Main`;
- changes through another object, such as `Model.SetText(...)` where `Model` is a field Render reads. Only stores into `T`'s own
  members and calls on BCL collections count;
- writes through a local alias of the state, and reads and writes in separate compilations.

The rule checks normal control flow, including `finally`, not exception paths. It can miss a notification inside a
helper in another type or more than eight calls deep, or when two branches depend on the same condition.

<a id="gpx2002"></a>
## GPX2002: Render notifies the view it is rendering

**Severity:** Warning. **Category:** `Gpx.Notify`. **Code fix:** yes: delete the call (with Fix All), or, for an animation when
Render's `Window` parameter has a name, replace it with `window.RequestAnimationFrame()` (one site at a time).

A notify made while a window draws (render, layout, prepaint or paint) of an entity that window showed on its last frame, and
that no other window shows, does not request a frame and does not run the entity's observers. It only invalidates the entity's views for the next full frame, and
that frame comes only when something else asks for one. This matches GPUI. So a `cx.Notify()` in `Render` announces nothing: the
change it was meant to show appears only when something else redraws the window, and observers of the view never hear about it.
An entity the window has not shown yet (the view's first frame, or a model first read during this frame) and an entity another
window also shows take the normal path: observers run after the frame and the window draws one extra frame. Nothing loops and
nothing throws.

The rule reports `cx.Notify()`, `cx.Entity.Notify(cx)` and `cx.Notify(cx.EntityId)` (or `cx.Notify(cx.Entity.Id)`) on Render's own
`Context<T>` parameter, when the call is a statement that runs every time Render runs: not inside `if`, `switch`, `?:`, `??`, `?.`,
`&&`/`||`, a loop or a `catch`, and not after an earlier `return` or `throw`.

```csharp
public IIntoElement Render(Window window, Context<Ticker> cx)
{
    Ticks++;
    cx.Notify(); // GPX2002
    return Ui.Div().Child(Ticks.ToString());
}
```

Fix: notify from the event or update that changed the state, and delete the call in Render. For an animation, request the next
frame instead:

```csharp
public IIntoElement Render(Window window, Context<Ticker> cx)
{
    Ticks++;
    window.RequestAnimationFrame();
    return Ui.Div().Child(Ticks.ToString());
}
```

The first code fix deletes the call, which keeps what the window shows, since the call only invalidated the view for a frame
nothing requested. It is offered when the call is a statement of a block with no comment before it, and Fix All applies it
everywhere. One case changes: for an entity on its first frame or also shown in another window, the deleted notify took the
normal path, so the other window now waits for its own next redraw to show the change.

The second fix replaces the call with `RequestAnimationFrame`, which draws the view again on every frame. Use it only when the view
animates. It changes more than the frame request, which is why its title names the trade-off and it has no Fix All:

- it runs no observers of the entity;
- it marks only this window's current view, so a second window showing the same entity is not redrawn;
- it does not bump the entity's notify revision (`NotifyRevision`), which a notify does.

Not reported:

- calls inside lambdas and local functions in Render, such as a `cx.Listener(...)` body. They run later, after an event;
- conditional notifies, such as `if (changed) cx.Notify();`.

Blind spots: a notify through a helper method that Render calls, through a local copy of the context (`var c = cx; c.Notify();`)
or of its entity (`var me = cx.Entity; me.Notify(cx);`), or a conditional notify whose condition is true on every frame. A
notify Render defers (`cx.Defer(a => cx.Entity.Notify(a))`) is not reported either, and it is worse: deferred work runs after the
draw, so it takes the normal path, runs observers and draws the window again on every frame.

<a id="gpx2003"></a>
## GPX2003: observer re-triggers the source it observes

**Severity:** Error. **Category:** `Gpx.Notify`. **Code fix:** no.

Gpx delivers notifications, events and global changes from one loop that runs until nothing is queued. Delivery takes the
entry off the queue before it calls the observers. An observer that notifies the entity it observes queues the same delivery
again, so the loop never empties on its own. The first time the observer runs, the loop runs 10,000 chained steps inside the
update that started it. Then the effect-depth guard throws `InvalidOperationException` ("Effects kept triggering more effects
past 10000 steps ... Fix: notify, emit or set only when the state actually changed"). The failing callback is skipped for the
rest of that flush, and the error is rethrown when the flush ends. The analyzer test suite reproduces both halves headless
(`GPX2003/evidence/...`): a callback that stops after 1000 runs makes every run inside one update, and an unconditional one
makes the update throw after the guard's 10,000 steps.

The rule reports these calls when they run every time the callback runs (not inside `if`, `?:`, `??`, `&&`/`||`, a loop or a
`catch`, and not after an earlier `return`):

- In `cx.ObserveSelf`: `c.Notify()`, `cx.Notify()`, `c.Entity.Notify(c)` or `c.Notify(c.EntityId)`.
- In `cx.Observe(e, ...)`, `cx.ObserveIn(e, ...)` and `app.Observe(e, ...)`: a notify of the observed entity, through the
  callback's entity parameter or through `e` itself.
- In `cx.SubscribeSelf<E>`, and `cx.Subscribe<T, E>(cx.Entity, ...)`: `c.Emit(...)` of an event that is always an `E`.
- In `app.ObserveGlobal<G>`: `SetGlobal<G>` or `UpdateGlobal<G>` of the same `G`. Both notify `G`'s observers every time.
- In `app.ObserveTheme` and `app.ObserveGlobal<ActiveTheme>`: `ToggleTheme()`.

```csharp
cx.ObserveSelf((self, c) => c.Notify());                                       // GPX2003
cx.Observe(store, (self, s, c) => s.Notify(c));                                // GPX2003
cx.SubscribeSelf<Ping>((self, e, c) => c.Emit(e));                             // GPX2003
app.ObserveGlobal<Settings>(a => a.UpdateGlobal<Settings>((g, _) => g.Seen++)); // GPX2003
```

Fix: re-trigger only when something changed, or notify something other than the source. Notifying the observer itself is the
normal pattern and is not reported:

```csharp
cx.Observe(store, (self, s, c) => c.Notify());           // re-render this view when the store changes
cx.ObserveSelf((self, c) => { if (self.Dirty) { self.Dirty = false; c.Notify(); } });
```

There is no code fix, because the right condition depends on the code.

Not reported, because they stop on their own: `SetTheme(theme)` in a theme observer (setting the active theme again does
nothing) and `RemoveGlobal<G>()` in an observer of `G` (it notifies only when it removed something). A one-shot observer is
not reported either: when the registration's `Subscription` is assigned to a variable or field that the callback disposes
(`once = cx.ObserveSelf((s, c) => { once!.Dispose(); c.Notify(); });`), the disposed entry is not delivered again, so the
callback runs once.

Blind spots: two observers that notify each other (A notifies B, B notifies A; the runtime guard catches it); a re-trigger
through a helper method, a local copy of the context or entity, or a nested callback; a callback stored in a variable before it
is registered; a condition that is always true.

<a id="gpx5001"></a>
## GPX5001: app-wide registration from an entity outlives the entity

**Severity:** Warning. **Category:** `Gpx.Lifetime`. **Code fix:** yes, for a dropped `Subscription` on the root `App` or from
`SystemWindowTabs.Observe` when the member has its own `Context<T>` parameter.

Most registrations end when the entity that made them is released: `cx.Observe`, `cx.Subscribe`, element listeners. So do the
app-level subscriptions `ObserveGlobal`, `ObserveTheme`, `ObserveNew`, `ObserveAppearance`, `ObserveKeyboardLayout`,
`OnThermalStateChange`, `OnPowerModeChange` and `ObserveSystemWindowTabs` when they are called on a `Context<T>`: the context
passes its entity as the owner, and releasing the entity cancels them, also after `.Detach()` and also through a cast to `App`.
The analyzer test suite checks this for each of the eight headless (the two `GPX5001/evidence: ...` tests). Three kinds of
registration have no owner:

- the same eight subscriptions called on the root `App` (the `App` a callback or `Update` hands you, or one stored in a field):
  only `Dispose()` ends them;
- `SystemWindowTabs.Observe` (`SystemWindowTabController.Observe`), on any receiver, also `cx.SystemWindowTabs.Observe`: the
  controller cannot see which entity reached it, so only `Dispose()` ends it. Its owned form is `cx.ObserveSystemWindowTabs`;
- `OnAction` and `AddGlobalActionListener`, on any receiver, are permanent. Nothing removes them.

Registered from an entity with a callback that uses the entity, they keep calling into it after it is released. Code such as
`cx.Notify()` on a released entity throws, and the entity's fields are never collected.

The rule reports such a call when all three of these hold:

- it is made from an entity: an action listener on a `Context<T>`, `SystemWindowTabs.Observe` on a controller read from a
  `Context<T>`, or any of these calls in an instance member of a type that implements `IRender<T>` or takes its own `Context<T>`;
- its callback uses `this` (a field, a method, an instance method group) or a `Context<T>` captured from outside the callback;
- it is an action listener, or it is a subscription on the root `App` or from `SystemWindowTabs.Observe` whose result is
  dropped: a statement of its own, `_ = ...`, or `.Detach()`.

```csharp
public Panel(Context<Panel> cx, App app)
{
    app.ObserveGlobal<Settings>(a => Reload());     // GPX5001: the root App does not end it when Panel is released
    cx.ObserveGlobal<Settings>(a => Reload());      // not reported: ends when Panel is released
    cx.SystemWindowTabs.Observe(a => Reload());     // GPX5001: the tab controller has no owner on any receiver
    cx.OnAction<Save>((save, a) => Save());         // GPX5001: a permanent global listener
}
```

Fix: register the subscription through the entity's context. For actions, use an element-level listener, which lives only as
long as the element is rendered:

```csharp
public Panel(Context<Panel> cx, App app)
{
    cx.ObserveGlobal<Settings>(a => Reload());
    cx.ObserveSystemWindowTabs(a => Reload());
}

// in Render:
Ui.Div().OnAction(cx.Listener<Save>((self, save, window, c) => self.Save()));
```

The code fix makes the first change: it replaces the receiver with the member's own `Context<T>` parameter, escaping a keyword
name (`@event`); for `SystemWindowTabs.Observe(f)` it writes `cx.ObserveSystemWindowTabs(f)`. It offers nothing for actions,
for a static-call form, for a member without its own context parameter (or with only a discard), and inside a lambda or local
function, where a parameter named like the context can belong to another entity (`other.Update(app, (o, cx) => ...)`).

Not reported: subscriptions on a `Context<T>`, a `Subscription` stored in a field, a local or a collection (the owner can dispose
it), callbacks that use only their own parameters, and registrations in static or app-level code such as `Program.cs`.

False report: the rule sees only the receiver's static type. An `App` parameter or field that holds the entity's own context at
run time (a caller passed `cx` as an `App`) makes an owned subscription, but it is still reported. Register through the
`Context<T>` itself to make the ownership visible.

Blind spots: a root-`App` `Subscription` that is stored but never disposed; registrations made through helper methods; callbacks
that reach the entity through a captured local other than a `Context<T>`, such as `var view = this;`.

<a id="gpx5002"></a>
## GPX5002: `SurfaceSource.Create(App)` is never disposed

**Severity:** Warning. **Category:** `Gpx.Lifetime`. **Code fix:** yes, when a `Context<T>` for the containing type is in reach.

`SurfaceSource.Create` has two overloads. `Create(cx)` with an entity's `Context<T>` disposes the source when the entity is
released. `Create(app)` with a plain `App` leaves disposal to you: until you call `Dispose()`, the source keeps its renderer
resources.

The rule reports `Create(App)` when its result:

- is discarded (`SurfaceSource.Create(app);` or `_ = SurfaceSource.Create(app);`), or
- is stored in a local, a private field or a private auto-property that is never disposed and never handed on. Each use of it
  only assigns it or calls a member other than `Dispose` on it.

Passing the source to a method, returning it, storing it elsewhere, `using` it or calling `?.Dispose()` counts as handing it
on, and the rule stays silent. A `Dispose()` through any instance of the type counts (`p._source!.Dispose()` in a static helper).
Fields and properties are checked across the whole type, including the other parts of a partial class. Locals are checked across
the member. A field or property that code outside the type can reach (protected, internal or public), a property with a body,
and a member of a type with nested types are not reported: a base, derived or nested class, or the backing field, can dispose
it out of the rule's sight.

```csharp
sealed class Panel
{
    SurfaceSource? _source;
    public Panel(Context<Panel> cx, App app) => _source = SurfaceSource.Create(app); // GPX5002: never disposed
}
```

Fix: inside an entity, pass its context so the source is disposed with the entity. Otherwise dispose it yourself:

```csharp
public Panel(Context<Panel> cx, App app) => _source = SurfaceSource.Create(cx);
```

The code fix makes that change. It removes a cast such as `SurfaceSource.Create((App)cx)`, or passes the member's
`Context<T>` parameter for its own type (escaping a keyword name). It offers nothing when neither exists, inside a lambda or local
function (a parameter named like the context can belong to another entity), and for a different entity's context cast to `App`.

Blind spots (missed reports): a source in a non-private field, in a property with a body, or in a field of a type that has
nested types (a nested type can dispose it). A `Dispose()` on any path counts, so a source disposed only under an `if` is not
reported. A source added to a collection counts as handed on.

<a id="gpx5003"></a>
## GPX5003: window used after `Close`

**Severity:** Error when the window is in a local or by-value parameter and every path reaches the call; Warning otherwise.
**Category:** `Gpx.Lifetime`. **Code fix:** no.

`Window.Close()` releases the window's views. After it, these calls throw:

- `Window.Focus` throws `ObjectDisposedException`;
- `Window.ReplaceRoot`, `AnyWindowHandle.Update` and `WindowHandle<V>.Update` throw `InvalidOperationException`;
- `WindowHandle<V>.Read` throws `EntityReleasedException`.

The analyzer test suite checks each of these headless (`GPX5003/evidence: ...`).

The rule follows the control flow of one method, lambda or local function from a `Close()` call to those calls. It handles
three cases:

- the same window local, parameter, field or auto-property: `w.Close(); w.Focus(h);`;
- the same handle: `h.Window.Close(); h.Update(...)`;
- a copy in a local (`var w2 = w; w.Close(); w2.Focus(h);`, either way round and through chains of copies) when neither the
  copy nor the original is a field and neither is written after its declaration.

A computed property (`Window Current => _open[^1];`) is not followed: each read can return another window. A path ends without
a report when:

- it returns or throws first;
- it writes the variable: an assignment, a deconstruction, a `ref` or `out` argument (`Reopen(app, out w)`), or a pattern
  that declares it (`while (Next() is { } w)`);
- it checks `h.IsOpen` or `w.IsClosed`;
- for a variable that other code can write (below), it makes any call or creates an object.

Severity: an Error needs proof that the call throws on every path, so it is limited to variables that only the function that
closes the window can write: a local or by-value parameter that no other method, lambda or local function writes and no `ref`
local aliases. When the `Close()` is in a lambda that captured the variable, nothing may write it at all, since two runs of an
async lambda share it across an `await`. Everything else can
change between the `Close()` and the use without a visible write: a field or auto-property can be reassigned by a method the
code calls, and even by `Close()` itself: called outside an update (the outermost call on the UI thread), it runs the release
callbacks of the window's entities before it returns. The `GPX5003/evidence` test shows such a callback reassigning a field, after
which `Focus` succeeds; inside an update the callbacks wait for the update to end. So for fields, auto-properties,
`ref` parameters and locals written from another function, the report is a Warning, and any call or object creation ends the path. A use
reached on only some paths is also a Warning.

```csharp
void Finish(Window window, FocusHandle next)
{
    window.Close();
    window.Focus(next); // GPX5003 (Error): Focus throws on a closed window
}
```

Fix: do the work before closing the window, or check `IsOpen` before using its handle. There is no code fix, because moving the
call can change what it does.

Blind spots:

- a close in a helper method, or by the user or the platform;
- a use through a copy that is reassigned or copied from a field, or through a different handle to the same window;
- `w?.Close()`;
- a use inside a lambda that runs later, such as `app.Defer(a => w.Focus(h))` after the `Close()`;
- a field use after an intervening call, even one that cannot reassign it.

<a id="gpx3001"></a>
## GPX3001: main-thread API used off the main thread

**Severity:** Error. **Category:** `Gpx.Threading`. **Code fix:** no.

Entities, windows, `App` and `Context<T>` belong to the app's main thread. Their members check the thread and throw
`InvalidOperationException` ("... not the main (UI) thread. Fix: ...") when called from anywhere else; a few, such as
`App.Global<G>`, don't check and race instead. GPX3001 reports these members in code that runs off the main thread: the body of
a lambda, anonymous method or method group passed to `BackgroundExecutor.Run`, `Task.Run`, `TaskFactory.StartNew`,
`Task.ContinueWith(..., TaskScheduler.Default)` (without `ExecuteSynchronously`), `ThreadPool.QueueUserWorkItem`,
`new Thread(...)`, `Parallel.*` or `new System.Threading.Timer(...)`, also when the lambda is
kept first in a local that is never written again (`Action work = () => ...; Task.Run(work);`), and the body of a handler added to
the `Elapsed` event of a `System.Timers.Timer`, which runs on the thread pool unless the timer has a `SynchronizingObject`.

```csharp
cx.Spawn(async (weak, app) =>
{
    // GPX3001: Read runs on a background thread and throws.
    var rows = await app.BackgroundExecutor.Run(() => store.Read(app).Rows.ToArray());
});
```

Fix: take a snapshot on the main thread, compute off it, then apply the result after the await:

```csharp
cx.Spawn(async (weak, app) =>
{
    var input = store.Read(app).Rows.ToArray();
    var sorted = await app.BackgroundExecutor.Run(() => input.Order().ToArray());
    weak.TryUpdate(app, (s, c) => { s.Sorted = sorted; c.Notify(); });
});
```

The rule reports:

- members of `App`, `Context<T>`, `Window`, `Entity<T>`, `WeakEntity<T>`, window handles, `ListState`, `ScrollHandle`,
  `UniformListScrollHandle` and `TextSystem`;
- any other Gpx method called with an `App`, `Context<T>` or `Window` argument, such as `FocusHandle.Focus(window)` or
  `SurfaceSource.Create(app)`;
- `Subscription.Dispose` and `Detach`, unless the subscription was created in the same off-thread code.

These members are safe on any thread and are not reported: `App.IsMainThread`, `App.Now`, `App.BackgroundExecutor`,
`Context<T>.EntityId`, `Entity`, `WeakEntity`, entity `Id`, `IsReleased`, `EntityType`, `Entity<T>.Downgrade`,
`WeakEntity<T>.Id` and `Upgrade`, `AnyWindowHandle.Id`, `IsOpen` and `Window`, `Window.Id` and `IsClosed`, and `ToString`,
`Equals` and `GetHashCode`. Value types such as `Size` and `Rgba`, element builders such as `Ui.Div()`, and the producer side of
`SurfaceSource` (`TryBeginFrame`, `SurfaceFrame.Submit`) are not main-thread types. The suite's runtime tests call a sample of the
reported members from `BackgroundExecutor.Run` on a seeded headless app: entity, weak entity and window handle `Update`, `Read`,
`Notify`, `App.New`, `Spawn`, `Defer`, `RefreshWindows`, `FocusHandle` and `Window.Refresh` all throw. `App.ActiveWindow` and
`Window.Bounds` return without a check; they are reported because they read state the main thread writes without a lock, and
their message says the read races rather than throws. Either way the code is wrong every time it runs, which is why the rule is
an Error for both.

What GPX3001 does not see:

- calls inside a helper method, a nested lambda or a local function (a nested lambda may be posted back to the main thread);
- a method group whose method is declared in another file. A method used as several off-thread method groups is reported
  once, for the first of them in its own file, whatever order the files are analysed in;
- continuations: `ContinueWith` on the current or another scheduler, or with `ExecuteSynchronously` (it may run inline on the
  main thread), and code after `ConfigureAwait(false)` (that is GPX3002);
- threads started behind your own APIs;
- an `Elapsed` handler on a timer the code did not create or keep in a field of its own type (a parameter), since a
  `SynchronizingObject` may be set elsewhere; any mention of `SynchronizingObject` in the method (for a local timer) or the type
  (for a field) also keeps the rule silent.

Suppress (see [Suppressing a diagnostic](#suppressing-a-diagnostic)) only in code that a test runs off the main thread on purpose, to check the runtime guard.

<a id="gpx3002"></a>
## GPX3002: main-thread API after `ConfigureAwait(false)`

**Severity:** Warning. **Category:** `Gpx.Threading`. **Code fix:** yes, inside a `Spawn` body.

Inside `Spawn`, every await resumes on the main thread. `ConfigureAwait(false)` gives that up for the rest of the method: the
continuation runs on a thread-pool thread, and the thread check throws for every main-thread API after it. It works only when the
awaited task had already finished, which is why this is a warning. GPX3002 reports main-thread members (the GPX3001 set) that
the control-flow graph reaches after an `await ... ConfigureAwait(false)` (or `ConfigureAwait(options)` without
`ContinueOnCapturedContext`) in the same async method, lambda or local function. Loops, `catch` and `finally` count.

```csharp
cx.Spawn(async (weak, app) =>
{
    var text = await http.GetStringAsync(url).ConfigureAwait(false);
    weak.TryUpdate(app, (s, c) => s.Text = text);   // GPX3002
});
```

Fix: remove `ConfigureAwait(false)`. The code fix does this inside `Spawn` bodies, for every `ConfigureAwait(false)` that reaches
the reported call. In other async methods it offers no fix, because the method may not have started on the main thread. Lambdas
passed to an off-thread API are left to GPX3001.

A configured awaitable kept in a local and awaited once counts too (`var t = x.ConfigureAwait(false); await t;`). The fix drops
the call from the initializer when the local is declared with `var`; an explicitly typed `ConfiguredTaskAwaitable` local gets no
fix, because it would no longer compile. A local that is reassigned or awaited more than once is not followed.

An `await foreach` over `items.ConfigureAwait(false)` (also after `WithCancellation`) counts as well: its body and what follows
the loop run after a configured `MoveNextAsync`, and the fix drops the call from the loop's collection.

Not covered: `await using` with `ConfigureAwait(false)`, and library code that switches threads internally.

Suppress only where the awaited task is known to have finished already.

<a id="gpx3003"></a>
## GPX3003: blocking wait on a `Spawn` or `Timer` task on the main thread

**Severity:** Error. **Category:** `Gpx.Threading`. **Code fix:** no.

`Spawn` starts its body on a later turn of the main thread's dispatcher, and `BackgroundExecutor.Timer` completes from that
dispatcher. Blocking the main thread on either task deadlocks: the thread that would finish the task is the one waiting for it.
A timed wait such as `Wait(TimeSpan)` always times out, because the body never starts while the thread waits. There is no runtime
guard (a hook on every main-thread wait can't tell a Spawn task from a lock, and would replace the CLR's STA wait pumping on
Windows), so this rule is the only check.

```csharp
Ui.Div().OnClick((e, w, app) => app.Spawn(async a => await SaveAsync(a)).Wait());   // GPX3003: never returns
```

Fix: don't block. Let the task run, and move the code that needs its result into the `Spawn` body.

Waits: `.Wait(...)` (every overload), `.Result`, `.GetAwaiter().GetResult()` (also after `ConfigureAwait`), `Task.WaitAll` and
`Task.WaitAny`. Tasks: a `Spawn(...)` or `Timer(...)` call, directly or through a local that the same function declares with it and
never reassigns, also wrapped in `Task.WhenAll(...)` or `task.WaitAsync(...)`, which finish only after it. `Task.WhenAny(...)` is not
followed: it can finish with another task. The rule reports:

- a wait on a `Spawn` task, directly or through a local with no call, `new` or await between the declaration (or a
  `task = ...Spawn(...);` assignment in the same block, also to a captured local) and the wait, anywhere except off-thread code
  (`Spawn` checks the thread, so this code runs on the main thread);
- a wait on any `Spawn` or `Timer` task inside a known main-thread callback: a lambda passed to a Gpx callback parameter (`Spawn`
  bodies included), or `Render`, `RequestLayout`, `Prepaint` or `Paint`.

Test bodies that pump the dispatcher (`RunUntilParked`) between the `Spawn` and the read of `.Result` stay clean, and so do waits
under an `IsCompleted` or `Status` check, or under a comparison with the winner of `await Task.WhenAny(...)` (`if (winner == t)`).
A local that the function awaits on every path from its declaration to the wait has finished, so the wait is not reported:
`await t;`, `await t.ConfigureAwait(...)`, `await t.WaitAsync(...)` and `await Task.WhenAll(..., t, ...)` all count. The
control-flow graph decides, so an await in one branch, in a loop body that may run no times, or of another task does not count, and
`await Task.WhenAny(t, other)` alone does not either. Exception paths count as paths: after `try { ...; await t; } catch { }`, the
wait is reported, even when the `try` holds only the await.

```csharp
var t1 = a.Spawn(async b => await LoadAsync(b));
var t2 = a.Spawn(async b => await LoadAsync(b));
await Task.WhenAll(t1, t2);
Use(t1.Result, t2.Result);   // fine: both finished
```

Not covered: waits inside helper methods, tasks kept in fields, and `Task.WhenAll` given a list built elsewhere (`Task.WhenAll(tasks)`).

Suppress only where another thread is known to pump the dispatcher during the wait.

<a id="gpx4001"></a>
## GPX4001: `Spawn` body uses leased state or a captured context

**Severity:** Warning. **Category:** `Gpx.Async`. **Code fix:** no.

A `Spawn` body starts on a later dispatcher turn, outside the update or listener that started it. The `Context<T>` and the state
that callback received are only valid during the callback. A captured context still works at run time, but it skips the borrow
rules, and its `Notify` does nothing once the entity is released. GPX4001 reports, in the direct statements of a `Spawn` body:

- a `Context<T>` parameter of an enclosing method or callback, or a `Context<T>` local declared outside the body (`var c = cx;`);
- a write (assignment, compound assignment, `++`, `--`, deconstruction such as `(A, B) = (1, 2)`, or a `ref` or `out` argument such
  as `Interlocked.Increment(ref Hits)`) through the state parameter of an enclosing callback that also takes a
  `Context<T>` of that state type (`Update`, `Listener`, observers);
- a write to a field or property of `this` when `this` is the entity: the `Spawn` is called on a `Context<ThisType>`, or the type
  implements `IRender<ThisType>`.

```csharp
void Load(Context<Doc> cx) => cx.Spawn(async (weak, app) =>
{
    var text = await app.BackgroundExecutor.Run(ReadFile);
    this.Text = text;   // GPX4001
    cx.Notify();        // GPX4001
});
```

Fix: go through the `WeakEntity` that `Spawn` passes in: `weak.TryUpdate(app, (self, c) => { self.Text = text; c.Notify(); })`.
There is no code fix. Moving statements into `TryUpdate` changes when they run and whether they run at all, and statements on
both sides of an await can't move.

Reads are not reported. Nor are method calls on captured state (`state.Reset()`), state reached through a helper object, or
statements in lambdas nested in the body, which `weak.TryUpdate` leases again.

Suppress where the write is deliberate and the entity is known to outlive the `Spawn`, for example a root view.

<a id="gpx4002"></a>
## GPX4002: throwing `WeakEntity` access after an await

**Severity:** Warning. **Category:** `Gpx.Async`. **Code fix:** yes, for the void `Update`.

After an await in a `Spawn` body the entity may be gone. `WeakEntity<T>.Update` and `Read` then throw
`EntityReleasedException`. `TryUpdate` returns false. GPX4002 reports `Update` and `Read` that the control-flow graph reaches after
an await in the body, unless they sit under a check of `weak.Upgrade()` made after that await.

```csharp
var weak = entity.Downgrade();
app.Spawn(async app =>
{
    await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
    weak.Update(app, (s, c) => s.Ticks++);      // GPX4002
    weak.TryUpdate(app, (s, c) => s.Ticks++);   // fine
});
```

The weak handle that `cx.Spawn(async (weak, app) => ...)` passes in is an exception. Releasing the entity cancels that
Spawn's scope in the same call, and a cancelled scope drops the continuation, so code after the await never runs once the
entity is gone. GPX4002 (and the `weak.Upgrade()!` part of GPX4003) skip that handle, except inside a `catch` or `finally`
block, which runs while the cancelled await unwinds, or when the body reassigns it or awaits with `ConfigureAwait(false)`
(also in an `await foreach`).
Any other weak handle, such as one captured from outside, is still reported, even in `cx.Spawn`.

Lambdas the body creates after an await are followed too, whether they run inline (`items.ForEach(...)`), later (`app.Defer(...)`,
a listener) or are stored: they can only run after they exist, so after the await. A local function of the body runs where it is
called (or turned into a delegate), so one called after an await is followed too; a check inside it, or before every such call,
guards it. Off-thread work is GPX3001's, and a nested
`Spawn` body is analysed on its own. Not covered: the `cx.Spawn` handle inside a nested lambda is skipped like the handle itself,
even in a deferred callback that runs outside the Spawn's scope.

The code fix turns a void `Update(app, f)` statement into `TryUpdate(app, f)`. `Update<R>` and `Read` have no `Try` form, so they
get no fix: check `weak.Upgrade() is { } entity` first. Named async methods called from `Spawn` are not analysed.

Suppress where the entity is known to outlive the `Spawn`, for example the window's root view, or in a test that checks the exception.

<a id="gpx4003"></a>
## GPX4003: captured entity, window or handle used after an await

**Severity:** Warning. **Category:** `Gpx.Async`. **Code fix:** yes, for windows and window handles.

A captured `Entity<T>`, window handle or `Window` keeps nothing alive. After an await in a `Spawn` body:

- `Entity<T>.Read` and `Update` throw `EntityReleasedException` if the entity was released;
- window handle `Read` and `Update` throw `InvalidOperationException` if the window closed;
- `Window.Focus`, `Window.ReplaceRoot` and `FocusHandle.Focus(window)` throw if the window closed.

GPX4003 reports these on a captured local, parameter, field or property (also through a body local copied from one and never
assigned again, `var e = counter;`), unless the use sits under an `IsReleased`, `IsOpen` or
`IsClosed` check of the same value made after the last await (`if (h.IsOpen) ...`, or `if (w.IsClosed) return;` before it). It
also reports calls on `weak.Upgrade()!` after an await, and a body local taken from `weak.Upgrade()` before an await
(`var e = w.Upgrade(); if (e is null) return; await ...; e.Update(...)`, or `if (w.Upgrade() is { } e) { await ...; ... }`) and
used after it with no new `Upgrade()` in between. Upgrading after the await (`if (w.Upgrade() is { } e) e.Update(...)`) is the fix.
Lambdas created after the await are followed as in GPX4002.

```csharp
app.Spawn(async a =>
{
    await a.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
    window.Focus(handle);   // GPX4003
});
```

The code fix wraps a window statement in `if (!window.IsClosed) ...` and a handle statement in `if (handle.IsOpen) ...`. Entities get
no fix: capture `entity.Downgrade()` instead and use `TryUpdate`. Fields and properties read through the `TryUpdate` callback's
own parameter (`weak.TryUpdate(a, (view, c) => view.Store.Read(c))`), or any other lambda parameter declared in the body, are
not captures and are not reported. Methods that don't throw on a closed window (`Refresh`) and
`Entity<T>.Notify` are not reported. Named async methods called from `Spawn` are not analysed.

A captured handle to the entity that owns a `cx.Spawn` (the entity of the receiving `Context<T>`) is not reported outside `catch`
and `finally` blocks, under the same conditions as that Spawn's weak handle in GPX4002: releasing the entity cancels the scope, so
the body never resumes without it.

Suppress where the entity or window is known to outlive the `Spawn`, or in a test that checks the exception.

<a id="gpx4004"></a>
## GPX4004: `Task.Delay` or `Task.Run` awaited in a `Spawn` body

**Severity:** Info. **Category:** `Gpx.Async`. **Code fix:** yes.

`BackgroundExecutor.Timer` follows the headless virtual clock, and `Timer` and `BackgroundExecutor.Run` stop with the `Spawn`'s
scope when the entity is released or the app quits. `Task.Delay` and `Task.Run` do neither, so headless tests can't advance them
with `AdvanceClock`, and a released entity's `Spawn` keeps waiting.

```csharp
cx.Spawn(async (weak, app) =>
{
    await Task.Delay(500);                                   // GPX4004
    await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(500));   // fine
});
```

The code fix rewrites `Task.Delay(x)` to `app.BackgroundExecutor.Timer(x)` (an `int` becomes `TimeSpan.FromMilliseconds(x)`) and
`Task.Run(f)` to `app.BackgroundExecutor.Run(f)`, using the body's `App` parameter (a discard is renamed to `app`). Overloads with a
`CancellationToken` get no fix.

A wait that paces a repeating tick is not reported: an await inside a loop of the body, or a body that calls the method that
started the `Spawn` again (caret blink, frame pacing). Real time is the point there, and a virtual-clock timer that always
reschedules would keep a headless run from going idle. Waits inside named async methods called from `Spawn` are not reported.

Suppress, or set `dotnet_diagnostic.GPX4004.severity = none`, where real time is intended.

<a id="gpx8001"></a>
## GPX8001: action listener for an abstract or interface action type

**Severity:** Error. **Category:** `Gpx.Actions`. **Code fix:** no.

Gpx finds action listeners by the exact runtime type of the dispatched action (`action.GetType()`). A listener registered for an
interface or an abstract base type matches no action, so it never runs, and Gpx reports nothing at run time.

```csharp
public interface IEditAction : IAction;
public sealed record Cut : IEditAction;

Ui.Div().OnAction<IEditAction>((a, w, app) => Edit(a));          // GPX8001: never runs for Cut
app.AddGlobalActionListener(typeof(IEditAction), (a, phase, app) => { });  // GPX8001
```

Fix: register one listener per concrete action type, and share the handler between them:

```csharp
Ui.Div().OnAction<Cut>((a, w, app) => Edit(a)).OnAction<Copy>((a, w, app) => Edit(a));
```

The rule checks the action type argument of `OnAction` and `CaptureAction` on elements, `Window.OnAction`, `App.OnAction`, and a
`typeof(...)` argument to `OnActionListener` and `AddGlobalActionListener`. It skips type parameters (`OnAction<A>` inside your own
generic helper) and `Type` values that are not `typeof`. There is no code fix, because the concrete types to listen for are your
choice.

<a id="gpx8002"></a>
## GPX8002: action class compared by reference

**Severity:** Warning. **Category:** `Gpx.Actions`. **Code fix:** yes, for a sealed class with no state.

Keymap lookups compare actions with `Equals`. `App.KeyEquivalentFor` and `Keymap.BindingsForAction` take a new action instance
(a menu item's, for example) and look for a binding whose action equals it. A plain class compares by reference, so a new
instance never equals the bound one: the lookup finds nothing and the menu shows no shortcut. Gpx reports nothing at run time.

```csharp
public sealed class Save : IAction { }                       // GPX8002

app.BindKeys(new KeyBinding("ctrl-s", new Save()));
app.KeyEquivalentFor(new Save());                            // null
```

Fix: declare the action as a record, which compares by value:

```csharp
public sealed record Save : IAction;
```

The code fix turns a sealed class into a record when that keeps its meaning: the class derives from `object`, has one
declaration, and has no primary constructor, instance fields, auto-properties, field-like events, operators or members a record
generates itself.
Otherwise, override `Equals(object)` and `GetHashCode`. Implementing `IEquatable<T>` alone does not help, because the lookup
calls `Equals(object)` through `IAction`. The rule skips records, structs, abstract classes and classes that override
`Equals(object)` or inherit an override. It does not check that an override is correct.

<a id="gpx8003"></a>
## GPX8003: two action types share an action name

**Severity:** Warning. **Category:** `Gpx.Actions`. **Code fix:** no.

Action names key the `ActionRegistry`, which keymap files and menus use to build actions. The default `IAction.Name` is the
last segment of the namespace and the type name, so `App.Ui.Editor.Copy` and `App.Ui.Terminal.Copy` are both `Ui::Copy`.
Registering both in one registry throws `ArgumentException`, and an `Unbind` entry for that name removes the bindings of both.
The rule finds the clash at compile time.

```csharp
namespace App.Ui;

public static class Editor { public sealed record Copy : IAction; }     // GPX8003
public static class Terminal { public sealed record Copy : IAction; }   // GPX8003

registry.Register(new Editor.Copy());
registry.Register(new Terminal.Copy());                                  // throws ArgumentException
```

Fix: give one of the types its own name:

```csharp
public static class Terminal
{
    public sealed record Copy : IAction { public string Name => "terminal::Copy"; }
}
```

The rule compares the names of concrete action types in the assembly: the default name, or the constant a `Name` implementation
returns (here, in an explicit `IAction.Name`, or in a base class). It also compares constant names passed to
`ActionRegistry.Register<A>(name, ...)`, and the default names of public Gpx, Gpx.Components and Gpx.Kit actions. A factory
declared with an interface, such as `Register<IAction>("app::Edit", () => new Copy())`, counts as the one concrete type its lambda
returns; a method group, or a lambda that returns different types, is not checked. It reports each type declaration and each
registration that shares a name with a different type. A `Name` computed at run time, a name built from a non-constant string,
and action types in other assemblies are not checked. A generic action type has one default name
for all its type arguments (``Ui::Close`1``), so registering two constructed types of it also throws. The rule does not report that.

<a id="gpx8004"></a>
## GPX8004: global read but never set

**Severity:** Warning. **Category:** `Gpx.Globals`. **Code fix:** for `Global<G>()` when `G` has a parameterless constructor.

`App.Global<G>()` and `App.UpdateGlobal<G>` throw `InvalidOperationException` when no global of type `G` is set. Globals are keyed
by the exact type argument, so `SetGlobal<Base>(new Derived())` sets `Base`, not `Derived`. When `G` is internal to your assembly,
only your assembly can set it, so the rule can tell at compile time that nothing does.

```csharp
internal sealed class Prefs { public int Size { get; set; } = 12; }

int size = app.Global<Prefs>().Size;               // GPX8004: throws, nothing calls SetGlobal<Prefs>
app.UpdateGlobal<Prefs>((p, _) => p.Size++);       // GPX8004
```

Fix: set the global at start-up with `app.SetGlobal(new Prefs())`, or create it on first read:

```csharp
int size = app.GlobalOrDefault(() => new Prefs()).Size;
```

The code fix makes that change for `Global<G>()` when `G` is a class with a parameterless constructor the calling code can use.
`UpdateGlobal` has no fix, because where to set the global is your choice.

The rule considers types declared in the assembly that no other assembly can name: internal or narrower, or, when the assembly
has `InternalsVisibleTo`, types nested in a private type. It reports every `Global<G>` and `UpdateGlobal<G>` call when no
`SetGlobal<G>` or `GlobalOrDefault<G>` call names the same type anywhere in the assembly. A type passed as a type argument to
a method or generic type of another library that references Gpx counts as set, since that library may call `SetGlobal<T>`.
`TryGlobal`, `HasGlobal` and `RemoveGlobal` do not throw and are not reported. A `SetGlobal<T>` or `GlobalOrDefault<T>` call
with a type parameter as `T` could set any global, so it turns the rule off for the assembly. The rule does not check the order
of calls: a set in a method that never runs, or a `RemoveGlobal<G>` before the read, is not reported.

<a id="gpx1001"></a>
## GPX1001: entity read or updated while it is already leased

**Severity:** Error. **Category:** `Gpx.Ownership`. **Code fix:** yes, for two shapes (below).

Gpx leases an entity while code that owns its state runs:

- its `Update` or `TryUpdate` callback;
- its `New` builder, and the `UseState`, `ReplaceRoot` and `AddWindowView` builders;
- its `Render` (and the `IEntityInputHandler` methods);
- a listener, observer or subscription registered on its context (`cx.Listener`, `Observe`, `Subscribe`, `ObserveSelf`,
  `DeferIn`, `OnNextFrame`, the `ObserveWindow*` callbacks), and `window.ListenerFor(entity, ...)`.

While the lease is held, `Read`, `Update` and `TryUpdate` of the same entity throw `EntityAlreadyBorrowedException`, every time.
That includes `WeakEntity` and `WindowHandle<V>` access to it. Leases stack: inside `a.Update(cx, (s, c) => b.Update(c, ...))`,
both `a` and `b` are leased.

```csharp
public IIntoElement Render(Window window, Context<Counter> cx)
    => Ui.Text(cx.Entity.Read(cx).Count.ToString());               // GPX1001: Render already leases Counter

counter.Update(cx, (s, c) => { counter.Update(c, (s2, c2) => s2.Count++); });   // GPX1001
cx.Observe(store, (self, _, c) => c.Entity.Read(c));                             // GPX1001
```

Fix: use the state and context the callback received. To change the entity after the current update, schedule it with
`cx.Defer(app => counter.Update(app, ...))`.

```csharp
public IIntoElement Render(Window window, Context<Counter> cx) => Ui.Text(Count.ToString());
counter.Update(cx, (s, c) => s.Count++);
```

The code fix handles two shapes. It replaces `e.Read(c)` of the leased entity with the callback's state parameter, or with `this`
in the view's own `Render`. It also inlines a nested `Update` or `TryUpdate` statement, renaming its state and context to the outer
ones. It offers nothing when the state is a discard, when a name would bind to something else at the use, for `Read<R>`
projections, for a block that returns a value, or for a `TryUpdate` whose result is used.

### How GPX1001 finds leases

A `Context<T>` reaches a callback only while T is leased. So a lambda passed to a Gpx callback parameter with a `Context<T>`
parameter runs under that lease, and so does a method that implements a Gpx member taking one (`IRender<T>.Render`). The rule
walks outward from the read or update along `ExecutionContexts.Chain` and collects leases through the callbacks that
`CallbackTiming.txt` lists as inline (`Update`, `TryUpdate`, `Read` projections, `New`, `UpdateGlobal`, `AnyWindowHandle.Update`,
`WithElementState`, the headless `TestAppContext.Update`, and the rest of the table's `InlineLeased` and `InlineUnleased` lines).
It stops at any other lambda, because that lambda may run later without the lease: element listeners such as `OnClick`, `Spawn`, `Defer`,
`OnRelease`, `ObserveRelease`, LINQ and your own delegates.

The same entity (`Statements.EntitySymbol`) is the same local, parameter, field or `this` property; `c.Entity`, `c.WeakEntity` and `c.Entity.Downgrade()` of a
leased context; a local initialized once from one of these and never assigned again, also through `x is var e`, `x is T e` or
`var (e, n) = (x, 1)`; and `handle.RootView` for a window handle. In Render of a view (and in a listener registered on its
context) a readonly `Entity<T>` or `WeakEntity<T>` field of T itself counts as the view's own handle when every constructor and
initializer sets it only from its own `cx.Entity` or `cx.WeakEntity`, and they are all in one file.
A local function counts only when it is never used as a delegate, and only with the leases held at all of its call sites.

### What GPX1001 does not see

- Your own helper methods that take a `Context<T>`, such as `void Bump(Context<Counter> cx) => cx.Entity.Update(cx, ...)`.
- Cycles through other entities (A updates B, whose observer updates A).
- Handles stored in collections or in fields of other objects, and lambdas passed to non-Gpx methods (`items.Select(...)`).
- A view's own handle in a field that is not readonly, is also set from something other than its own context, or whose
  constructors live in another file of a partial type: an `Entity<Panel>` field can hold another `Panel`.

To suppress a deliberate case, such as a test that checks the runtime exception, use
`#pragma warning disable GPX1001` with a comment that says why.

<a id="gpx1002"></a>
## GPX1002: entity used as an element when its type cannot render

**Severity:** Error. **Category:** `Gpx.Ownership`. **Code fix:** no. A view type has to exist first, and only you can write it.

Every `Entity<T>` converts to `IIntoElement`, so a model entity passed as a child compiles. Only an entity whose `T` implements
`IRender<T>` can render, though. Any other entity throws `InvalidOperationException` ("Store does not implement IRender<Store>")
at the first layout.

```csharp
Entity<TodoStore> store = cx.New(() => new TodoStore());
Ui.Div().Child(store);                        // GPX1002: TodoStore is a model, not a view
```

Fix: render a view that takes the model:

```csharp
Entity<TodoListView> list = cx.New(() => new TodoListView(store));   // TodoListView : IRender<TodoListView>
Ui.Div().Child(list);
```

The rule checks these places:

- every conversion of an `Entity<T>` to `IIntoElement`: an argument, a return value, a local, a cast, or a lambda result;
- the same conversion inside `IEnumerable<>`, arrays and delegates (`Children(listOfEntities)`, `Func<IIntoElement>`);
- Gpx type arguments constrained to `IIntoElement` (`entity.WithAnimation(...)`, `Ui.UniformList<R>`);
- `IntoElement()` and `ToAnyView()`.

It reports only concrete classes. An interface, an abstract class or a type parameter can stand for a type that renders, and
`Entity<object>` can hold anything, so the rule stays silent on those. A concrete class with a subclass that implements
`IRender<Base>` is the one false positive: suppress it with `#pragma warning disable GPX1002`. A handle stored as `object` or
`AnyEntity` and cast back later is not seen.

<a id="gpx1005"></a>
## GPX1005: element state borrowed again inside its own callback

**Severity:** Error. **Category:** `Gpx.Ownership`. **Code fix:** no. Which state the inner code should see is your decision.

`Window.WithElementState<S, R>(id, f)` lends the state stored under `(id, S)` to `f` until `f` returns. A second
`WithElementState` or `WithOptionalElementState` for the same window, id and `S` inside `f` throws `InvalidOperationException`
("Element state ... is already borrowed"). This usually comes up in custom elements.

```csharp
window.WithElementState<Scroll, float>(id, (scroll, w) =>
{
    float offset = w.WithElementState<Scroll, float>(id, (again, _) => (again!.Offset, again!));   // GPX1005
    return (offset, scroll ?? new Scroll());
});
```

Fix: use the state the outer callback received, or keep the inner state under its own id.

The rule matches the window when it is the same local, parameter or field, or the outer callback's `Window` parameter. It
matches the id when it is the same local, parameter or field. It follows the outer callback through the callbacks the timing table
lists as inline (`WithElementId`, `Update`). `WithOptionalElementState` counts only when the nullable analysis knows its id is not null: with a
null id it borrows nothing. The rule does not see nesting through your own helper methods, or two different id expressions that
are equal at run time.

<a id="gpx1006"></a>
## GPX1006: entity read or updated after it was released

**Severity:** Error when every path from the `Release` reaches the use, Warning when only some paths do. **Category:**
`Gpx.Ownership`. **Code fix:** no. Moving the use above the release or adding a check changes what the code does.

`entity.Release(cx)` releases the entity at once. Every later `Read` or `Update` of that handle, and `Read` or `Update` of a weak
handle to it, throws `EntityReleasedException`.

```csharp
counter.Release(cx);
counter.Update(cx, (s, _) => s.Count = 0);   // GPX1006 (Error)

counter.Release(cx);
if (show) Log(counter.Read(cx).Count);       // GPX1006 (Warning): throws whenever show is true
```

Fix: read or update the entity before you release it, or check `IsReleased` first.

The rule looks at one method, lambda or local function. It pairs a `Release` on a local or parameter with the reads and updates of
the same entity (the same handle, an alias of it, `c.Entity`, or a `Downgrade()` of it) and follows the control-flow graph from the
release. A use inside a callback that runs inline, such as another entity's `Update`, counts where that call runs. It does not
report:

- a use after the handle is assigned again;
- a use after an `IsReleased` check of the same handle;
- `TryUpdate` and `weak.Upgrade()?.Read(...)`, which handle a released entity without throwing. A local upgraded before the
  release (`var strong = weak.Upgrade()!; strong.Release(cx); strong.Read(cx)`) holds the released entity and is reported;
- a use inside a deferred callback (`Defer`, `Spawn`, listeners), which may run before or after;
- handles in fields, because other code may assign them in between.

Releases it cannot see: an owner's release that takes this entity with it, a closed window, app quit, and releases in other
methods or local functions. It also misses a release inside a callback with the use after that call
(`app.Update(a => e.Release(a)); app.Update(a => e.Read(a));`), and a use in a `finally` block after a release in its `try` block.

<a id="gpx1003"></a>
## GPX1003: entity created on every render

**Severity:** Warning. **Category:** `Gpx.Ownership`. **Code fix:** yes, one site at a time (no Fix All). It moves the entity
into `window.UseState`.

An entity made with `cx.New` belongs to the context's entity (or to the app, for a plain `App`) and lives until that owner is
released. `cx.New` in `Render` runs on every frame, so each frame adds another entity and the state starts over.

```csharp
public IIntoElement Render(Window window, Context<Panel> cx)
    => Ui.Div().Child(cx.New(() => new Badge()));             // GPX1003

public IIntoElement Render(Window window, Context<Panel> cx)
    => Ui.Div().Child(window.UseState(cx, () => new Badge())); // one Badge per render position
```

Fix: create the entity once (in the constructor or behind a `??=`) and keep the handle in a field, or use
`window.UseState(cx, ...)` for state that belongs to this place in the tree. The code fix rewrites `cx.New(() => v)` to
`window.UseState(cx, () => v)`, and `cx.New<T>(c => v)` to `window.UseState<T>(cx, (_, c) => v)`. The entity then lives while it is
rendered instead of until its owner goes. That is the intended lifetime for most per-render state, but it is your call, so the fix
runs on one site at a time. It is not offered when the `Window` parameter is a discard or the builder is a method group or a lambda
with typed parameters.

The rule reports `New` straight in the body of `IRender<T>.Render` or `IRenderOnce.Render`, on a statement that runs on every
render (not inside an `if`, `?:`, `??`, loop or lambda), when the result is discarded, passed as an argument (also as an element
of an array, a collection expression or a `params` list such as `.Children(a, b)`), returned, or kept only in locals. An explicit
`IRender<T>.Render` implementation counts too. A result stored in a field, a property or through `??=` is a cache and is not reported. Creation in helper methods
called from Render and in list item builders is not seen.

<a id="gpx1004"></a>
## GPX1004: Context<T> stored beyond its callback

**Severity:** Warning. **Category:** `Gpx.Ownership`. **Code fix:** no. What to keep instead depends on what the later code does.

Gpx hands a `Context<T>` to a callback while it leases T's entity. A context kept in a field outlives that lease. Later code can
then update the entity with no lease, or after it was released, when `Notify` silently does nothing.

```csharp
sealed class Panel : IRender<Panel>
{
    readonly Context<Panel> _cx;
    public Panel(Context<Panel> cx) => _cx = cx;        // GPX1004
    // ...
}

sealed class Badge(Context<Badge> cx) : IRender<Badge>
{
    public void Bump() => cx.Notify();                   // GPX1004: the parameter becomes a hidden field
    // ...
}
```

Fix: keep `cx.WeakEntity` (or the `Entity<T>` handle) and update it later with the `App` you have at that point, for example
`_self.TryUpdate(app, (s, c) => ...)`.

The rule reports an assignment (`=` or `??=`) or initializer of a field or property whose value is a `Context<T>`, also after a
conversion to `App` or `object`, and a lambda or local function that captures a `Context<T>` from the method around it and is
stored in a field or property of this object or a static one, or added with `+=` to an event of this object or a static one
(`Bus.Changed += () => cx.Notify()`). A lambda or method group kept first in a local that is never written again counts the
same. It also reports a
`Context<T>` primary-constructor parameter used in a method, accessor or lambda, which the compiler keeps in a hidden field.
Storing a parameter typed `App` is not reported. It does not see a context put in a tuple or a collection, passed to a method
that stores it, kept as a positional record property, or captured by a handler set on another object
(`new Dialog { OnClose = () => cx.Notify() }`, `other.Closed += () => cx.Notify()`).
## Render phases (GPX6001-GPX6005)

A window builds each frame in three phases. Layout runs every `Render` and each element's `RequestLayout`. Prepaint runs each
element's `Prepaint` and the first `Ui.Canvas` callback. Paint runs each element's `Paint` and the second `Ui.Canvas` callback. Event listeners, observers, `Defer`, `OnNextFrame` callbacks and `Spawn` bodies run outside any frame.
Several `Window` methods only work in one of these places and throw anywhere else. GPX6001 to GPX6005 report those calls when the
analyzer knows where the code runs:

- `Render` of an `IRender<T>` or `IRenderOnce`, and `RequestLayout`, `Prepaint` and `Paint` overrides of `Element<,>`;
- a lambda passed straight to a Gpx parameter whose timing the shared callback-timing table lists: the two `Ui.Canvas` (or
  `new Canvas<T>`) callbacks, `Ui` builders such as `Ui.List`, `Ui.UniformList` and `Ui.ContainerQuery` (layout or prepaint),
  `Spawn`, and listeners, observers, subscriptions, `Defer` and `OnNextFrame`;
- a lambda passed to `Entity<T>.Update` or `Read`, `Window.WithElementId`, `WithContentMask` and similar, or `.When`, which runs at
  once and takes the context around it;
- a local function whose calls all run in the same context.

Anything else is unknown, and the rules stay silent there: a method you call from `Render`, a constructor, a local function called
from two different contexts, a method group such as `.OnClick(Clicked)`, a lambda stored in a variable, or a lambda passed to your
own or a LINQ method.

<a id="gpx6001"></a>
## GPX6001: paint call outside the paint phase

**Severity:** Error. **Category:** `Gpx.RenderPhase`. **Code fix:** no.

`PaintQuad`, `PaintPath`, `PaintSurface`, `PaintImage`, `PaintSvg`, `PaintShadows`, `PaintInsetShadows`, `PaintUnderline`,
`PaintStrikethrough`, `PaintGlyph` and `PaintEmoji` on `Window`, and `ShapedLine.Paint` and `WrappedLine.Paint`, add
primitives to the scene being painted. Gpx throws `InvalidOperationException` when they are called during layout, during prepaint or
outside a frame. GPX6001 reports them in `Render`, `RequestLayout` and `Prepaint` overrides, the first `Ui.Canvas` callback, list item
builders, listeners and `Spawn` bodies.

```csharp
public IIntoElement Render(Window w, Context<Chart> cx)
{
    w.PaintQuad(Ui.Fill(_bounds, _color));   // GPX6001
    return Ui.Div();
}
```

Fix: paint where the frame paints, from state the earlier phase or the event stored:

```csharp
public IIntoElement Render(Window w, Context<Chart> cx) =>
    Ui.Canvas((bounds, win, app) => bounds, (bounds, _, win, app) => win.PaintQuad(Ui.Fill(bounds, _color)));
```

There is no code fix: moving the call into a `Paint` callback changes what the code captures and when it runs.

<a id="gpx6003"></a>
## GPX6003: `DeferDraw` outside the prepaint phase

**Severity:** Error. **Category:** `Gpx.RenderPhase`. **Code fix:** no.

`Window.DeferDraw` schedules an element to be prepainted and painted after its siblings, and throws `InvalidOperationException`
outside prepaint. GPX6003 reports it in `Render`, `RequestLayout` and `Paint` overrides, the second `Ui.Canvas` callback, listeners
and `Spawn` bodies. List item builders and `ContainerQuery` can run in prepaint, so the rule does not report calls there.

Fix: call it from your element's `Prepaint` override, or wrap the child in `Ui.Deferred(child)`, which does that for you.

<a id="gpx6004"></a>
## GPX6004: `UseState` or `UseKeyedState` outside rendering

**Severity:** Error. **Category:** `Gpx.RenderPhase`. **Code fix:** no.

`Window.UseState` and `Window.UseKeyedState` tie an entity to the element being rendered, and throw `InvalidOperationException` outside
layout and prepaint. GPX6004 reports them in `Paint` overrides, the second `Ui.Canvas` callback, listeners,
`OnNextFrame` callbacks and `Spawn` bodies.

```csharp
Ui.Div().Id("add").OnClick((e, w, app) =>
{
    var draft = w.UseState(app, () => new Draft());   // GPX6004
});
```

Fix: call it in `Render` and capture the entity:

```csharp
var draft = w.UseState(cx, () => new Draft());
return Ui.Div().Id("add").OnClick((e, win, app) => draft.Update(app, (d, c) => d.Clear(c)));
```

<a id="gpx6005"></a>
## GPX6005: frame-scoped input registration outside a frame

**Severity:** Error. **Category:** `Gpx.RenderPhase`. **Code fix:** no.

`Window.OnMouseEvent`, `OnKeyEvent`, `OnModifiersChanged`, `OnAction`, `OnActionListener`, `SetKeyContext`, `SetFocusHandle`,
`HandleInput`, `InsertHitbox`, `SetCursorStyle` and `SetWindowCursorStyle` register for the frame being built. Outside a frame the
registration lands in a buffer the next frame clears first, so it never takes effect. Current Gpx throws
`InvalidOperationException` there. GPX6005 reports these calls in listeners, observers, `OnNextFrame` callbacks and `Spawn` bodies.

```csharp
Ui.Div().Id("edit").OnClick((e, w, app) =>
    w.OnKeyEvent<KeyDownEvent>((key, phase, win, cx) => Handle(key)));   // GPX6005: dropped
```

Fix: register while the frame is built, from an element's `Prepaint` or `Paint` or a `Ui.Canvas` callback, or use the element methods
in `Render`, driven by state the click sets:

```csharp
Ui.Div().Id("edit").When(_editing, d => d.OnKeyDown((key, w, app) => Handle(key)))
```

GPX6005 does not report registrations in `Render`. The frame is being built then, so they are not dropped.

<a id="gpx6006"></a>
## GPX6006: element keeps state between frames but has no id

**Severity:** Error. **Category:** `Gpx.RenderPhase`. **Code fix:** yes, outside loops and lambdas.

Gpx stores click, active, drag, hover-listener, tooltip, surface-pointer, focus and scroll state per element id from one frame
to the next. An element that uses `.Active`, `.OnClick`, `.OnAuxClick`, `.OnDrag`, `.OnHover`, `.Tooltip`, `.HoverableTooltip`,
`.OnSurfacePointer`, `.Focusable` or `.TabIndex` (without `.TrackFocus`), or `.OverflowScroll`, `.OverflowXScroll` or
`.OverflowYScroll` (without `.TrackScroll`) needs `.Id(...)`. Without one, the first layout that renders it throws
`InvalidOperationException` and lists the methods. GPX6006 reports the same thing at compile time, on the first of those calls.

```csharp
// GPX6006 on OnClick: the Div has no id.
Ui.Div().Child("Save").OnClick(cx.Listener<ClickEvent>((self, e, w, cx) => self.Save(cx)))
```

Fix: give the element an id that is unique among its siblings. For focus and scrolling you can pass your own handle instead.

```csharp
Ui.Div().Id("save").Child("Save").OnClick(cx.Listener<ClickEvent>((self, e, w, cx) => self.Save(cx)))
Ui.Div().TrackFocus(_focus).Focusable()
Ui.Div().OverflowYScroll().TrackScroll(_scroll)
```

The code fix inserts `.Id("name")` right after `Ui.Div()` (or the other factory or constructor). The name comes from the first string
passed to `.Child(...)` in the chain, in kebab case, or else from the method name and the line. A numeric suffix keeps it distinct
from the literal ids already in the type. Check the name: it shows up in tests and inspectors. There is no fix inside a loop, lambda
or local function, because every element built there would get the same id and share its state, and no Fix All, because each id is
a name you should choose.

The rule reports a chain only when it is sure the element can't get an id later:

- The chain starts at `Ui.Div()`, `Ui.Img(...)`, `Ui.Svg()`, `Ui.Surface(...)`, `Ui.List(...)` or the matching constructor.
  `Ui.UniformList` takes its id as an argument.
- Every call in it is a Gpx method. A call to your own extension method, or a callback over the element such as
  `.When(flag, d => d.Id("x"))`, could add the id, so the rule stays silent.
- Its value goes straight into an `IIntoElement` or another Gpx type that can't take an id: a `.Child(...)` argument, the value
  `Render` returns, an element of `.Children(...)`, a branch of `?:` or `??`, or `.IntoElement()`.
- Calls that undo the state count: `.OverflowScroll().OverflowHidden()` and `.Active(...).Disabled(true)` don't need an id.
- A chain kept in a local counts when every use of the local is one of those places (`var row = Ui.Div().OnClick(...);` then
  `return Ui.Div().Child(row);`).

### What GPX6006 does not see

- A chain stored in a local that is reassigned or used any other way (`row.Id("x")`, `row.Child(...)`, a helper's argument),
  returned from a helper typed `Div`, or passed to your own method first. Any of those could still add an id.
- Elements built in a LINQ `Select` whose lambda returns `Div`: the value reaches `.Children(...)` as `IEnumerable<Div>`, so it never
  converts to `IIntoElement` by itself.
- State set with `.Apply(...)`, by your own extension methods, or inside a callback such as `.When(flag, d => d.OnClick(...))`.

<a id="gpx6007"></a>
## GPX6007: lasting registration made on every render

**Severity:** Warning. **Category:** `Gpx.RenderPhase`. **Code fix:** no.

`Render` runs once per frame. A registration made in it is added again every frame and stays until one side is released, so after
N frames the callback runs N times and memory grows with uptime. GPX6007 reports these calls when they are an unconditional
statement of `Render` or of an `Element<,>.RequestLayout` override, which also runs every frame (not inside `if`, `?:`, `??=`, a
loop, a lambda or a local function):

- on `App` or `Context<T>` (or an extension on `App`, such as `ObserveTheme`): `Observe...`, `Subscribe...`, `On...` (`OnRelease`,
  `OnAppQuit`, `OnQuit`, `OnAction`, ...), `Spawn`, `BindKeys` and `AddGlobalActionListener`;
- on `Window`: `Observe...`, `OnFocusIn` and `OnFocusOut`.

`OnNextFrame` and `Defer` run once and are fine. Frame-scoped `Window` registrations such as `OnKeyEvent` belong to the frame being
built and are fine too.

```csharp
public IIntoElement Render(Window w, Context<Sidebar> cx)
{
    cx.Observe(_store, (self, store, c) => c.Notify());   // GPX6007
    return Ui.Div();
}
```

Fix: register once, in the constructor (or where the view is created), and keep the `Subscription`:

```csharp
public Sidebar(Entity<Store> store, Context<Sidebar> cx)
{
    _store = store;
    _storeChanged = cx.Observe(store, (self, s, c) => c.Notify());
}
```

There is no code fix: moving the call to the constructor changes what the lambda captures. A memoized registration
(`_sub ??= cx.Observe(...)`) or one behind a check is not reported. Registrations made in a helper method that `Render` calls are
not seen.

<a id="gpx7001"></a>
## GPX7001: render-scoped state requested with the same key on every iteration

**Severity:** Warning. **Category:** `Gpx.Cache`. **Code fix:** for `for` loops over an `int` counter.

`Window.UseState` keys its entity by the calling file and line. In a loop, in a `Ui.List` item builder (called once per item under
the same list element), or in a per-item callback (a lambda passed to a `System.Linq.Enumerable` method such as `Select`, to
`List<T>.ForEach` or to `Array.ForEach`), every iteration gets the same entity. `UseKeyedState` in the same places needs a key that
changes per item. GPX7001 reports `UseState` there, and `UseKeyedState` whose key reads no local or parameter declared inside the
loop, builder or callback.

```csharp
foreach (var row in rows)
    list = list.Child(Cell(w.UseState(cx, () => new RowState())));   // GPX7001: all rows share one RowState
```

Fix: key the state by the item:

```csharp
foreach (var row in rows)
    list = list.Child(Cell(w.UseKeyedState(new ElementId("row", row.Id), cx, () => new RowState())));
```

For `UseState` directly inside a `for (int i = ...)` loop with no other loop or lambda around it, the code fix rewrites the call to
`UseKeyedState(new ElementId("RowState:12", i), ...)`, keyed by the state type, the line and the counter. It supports Fix All. Elsewhere
the right key is your data, so there is no fix.

Not seen: calls in a helper method called from a loop, lambdas passed to your own per-item helpers, and recursion. Two files with the same name in different folders also share
`UseState` keys, which the analyzer can't see. A `UseKeyedState` key that changes through a variable declared outside the loop
(`counter++`) is reported anyway; suppress it there.

<a id="gpx7002"></a>
## GPX7002: handle that keeps state between frames created on every render

**Severity:** Warning. **Category:** `Gpx.Cache`. **Code fix:** no.

`ListState` (item heights and scroll position), `ScrollHandle`, `UniformListScrollHandle` and `FocusHandle` carry state from one frame
to the next. Created in `Render`, each frame gets a fresh one: the list forgets its scroll offset, and focus drops on the next frame
because the new handle has a new id. GPX7002 reports `new ListState(...)`, `new ScrollHandle()`, `new UniformListScrollHandle()` and
`cx.FocusHandle()` in an unconditional statement of `Render` (or a `RequestLayout` override), unless the value goes straight into a
field or property.

```csharp
public IIntoElement Render(Window w, Context<Inbox> cx) =>
    Ui.List(new ListState(_messages.Count), (ix, win, app) => Row(ix));   // GPX7002
```

Fix: create it once, keep it in a field, and update it when the data changes (`Splice`, `Reset`):

```csharp
readonly ListState _list = new(0);

public IIntoElement Render(Window w, Context<Inbox> cx) => Ui.List(_list, (ix, win, app) => Row(ix));
```

Memoized creation (`_list ??= new ListState(n)`), creation behind a condition, and creation inside a `UseState` initializer are not
reported. Handles created in helpers called from `Render`, or in item builders, are not seen.

<a id="gpx6008"></a>
## GPX6008: Kit overlay in an app that never calls Kit.Root

**Severity:** Warning. **Category:** `Gpx.RenderPhase`. **Code fix:** no.

Kit dialogs, menus, `Select`, `Popover`, `Tooltip` and `CommandPalette` draw through the overlay layer that `Kit.Root` adds to the
window. In a window without one, `Overlays.Request` throws `InvalidOperationException` the first time the overlay renders (a dialog
only when it opens). GPX6008 runs once per compilation: when an application (`OutputKind` console or windows) calls `Kit.Dialog`,
`Kit.ContextMenu`, `Kit.DropdownMenu`, `Kit.Select`, `Kit.Popover`, `Kit.Tooltip` or `Kit.CommandPalette` (or `new` on those types)
and never calls `Kit.Root(...)` or `new KitRoot(...)`, it reports the first overlay in source order.

```csharp
public IIntoElement Render(Window w, Context<Shell> cx) =>
    Ui.Div().Child(Kit.Dialog("confirm", _open).Title("Delete?"));   // GPX6008: no Kit.Root anywhere in the app
```

Fix: return `Kit.Root(...)` from the root view's `Render`:

```csharp
public IIntoElement Render(Window w, Context<Shell> cx) =>
    Kit.Root(Ui.Div().Child(Kit.Dialog("confirm", _open).Title("Delete?")));
```

Libraries are skipped, because the app that uses them may provide the root. So is an app that references another library built
on Gpx.Kit (the KitGallery and KitGalleryLinux split): the analyzer cannot see whether that library's compiled code calls
`Kit.Root`. An app that opens one window with a root and another without is not checked. Toasts are not counted; `Kit.Root` itself
requests them.

<a id="gpx6009"></a>
## GPX6009: two Kit buttons with the same label and no id in one Render

**Severity:** Warning. **Category:** `Gpx.RenderPhase`. **Code fix:** yes (one at a time, no Fix All).

A `Kit.Button` without `.Id(...)` keeps its focus and press state under the id `"button:" + label`. When one view renders two of
them with the same label in one frame, `KitState.Claim` throws `InvalidOperationException`. GPX6009 reports the second and later
`Kit.Button("label")` (or `new Button("label")`) with the same constant label in one `Render`, when every one of them:

- has no `.Id(...)` in its chain;
- is an unconditional statement of `Render` (not in `if`, `?:`, a loop, a lambda or a local function);
- reaches the returned element tree only through core element calls (`.Child`, `.Children`, `Ui.Div(...)`), arrays and `Kit.Root`.

```csharp
public IIntoElement Render(Window w, Context<Editor> cx) => Ui.Div()
    .Child(Kit.Button("Save").OnClick(SaveDraft))
    .Child(Kit.Button("Save").Primary().OnClick(Publish));   // GPX6009
```

Fix: give the second one its own id. The code fix appends `.Id("save-2")` (the label in kebab case and the button's position, kept
distinct from the other literal ids in the type); rename it to something meaningful:

```csharp
    .Child(Kit.Button("Save").Id("save-publish").Primary().OnClick(Publish));
```

A button kept in a local claims its id at each rendered use, so `var save = Kit.Button("Save");` followed by
`.Child(save).Child(save)` is reported too; that report has no code fix, because an id set on the local applies to every use. A
local that gets an `.Id` anywhere, is reassigned, or is passed to a helper is not counted. Buttons inside another Kit control (a
dialog's content renders under the overlay's own id scope), built in a helper, or labelled from a variable are not counted. Other
Kit controls take an explicit id and are not checked.

<a id="gpx7003"></a>
## GPX7003: cached view reads a global it doesn't observe

**Severity:** Warning. **Category:** `Gpx.Cache`. **Code fix:** no.

A view rendered through `entity.ToAnyView().Cached(...)` renders again only when an entity it read notifies, or when its bounds,
content mask, text style or opacity change. Reading a global records nothing, and `SetGlobal`/`UpdateGlobal` only call global
observers, so the cached frame keeps showing the old value. GPX7003 runs once per compilation. For each view type `T` that is
rendered through `ToAnyView().Cached(...)` somewhere in the compilation, it reports `Global<G>()`, `TryGlobal<G>()`,
`GlobalOrDefault<G>(...)` and `HasGlobal<G>()` read during `T`'s `Render` (its body, or a callback that runs in its layout such as
an `Update` lambda or a list item builder) when no member of `T` or its base types calls `ObserveGlobal<G>`.

```csharp
sealed class Sidebar : IRender<Sidebar>
{
    public IIntoElement Render(Window w, Context<Sidebar> cx) =>
        Ui.Div().Child(cx.Global<Settings>().Compact ? "S" : "Sidebar");   // GPX7003 when rendered with .Cached(...)
}
```

Fix: observe the global and notify, and keep the subscription (see [GPX5001](#gpx5001)):

```csharp
public Sidebar(Context<Sidebar> cx) => _settings = cx.ObserveGlobal<Settings>(_ => cx.Notify());
```

Reads in listeners are not reported: they do not affect what the cached frame shows. An observer registered in another type counts
when its callback reaches the view through an `Entity<T>`, `WeakEntity<T>` or `Context<T>`
(`cx.ObserveGlobal<Settings>(app => _sidebar.Update(app, (s, c) => c.Notify()))`); one that only notifies its own view does not
re-render the cached child and does not count. Globals read through helpers (such as Kit's `cx.KitTheme()`), views cached through a
wrapper, and observers whose callback is a method group or reaches the view through a helper are not seen; the last is reported
anyway, so suppress it there. Mutable static fields read in `Render` have the same problem but are
not reported: nothing can observe them, and most static fields read in `Render` are caches or constants.

## Analyzer cost

The analyzers run in every `examples/` and `tests/` project. Measured on 2026-12-11 at 6251169e, on a boat sandbox (AMD EPYC,
8 cores, shared, so wall times vary by tens of percent from run to run). Rerun with `scripts/gx/analyzer-cost.sh`.

Cold builds (`--no-incremental`, `-m:4`), with and without the analyzers (`-p:GpxAnalyzers=false`), interleaved, 3 runs each:

| Build | Wall, analyzers on | Wall, analyzers off | Gpx.Analyzers time (`ReportAnalyzer`) |
| --- | --- | --- | --- |
| `scripts/gx/linux.slnf` | 89.2, 91.2, 91.9 s | 104.5, 80.6, 68.4 s | 12.6, 10.6, 9.0 s: 6.7 to 7.6% of the summed `Csc` time |
| `examples/Workbench` | 26.5, 22.5, 23.8 s | 20.8, 21.9, 21.4 s | 0.51, 0.42, 0.52 s: 1.8 to 2.0% of `Csc` |

The wall-time difference is within the run-to-run spread (an earlier interleaved series of the same builds had the analyzers-on
runs faster on average). The `Csc` time is summed over projects that compile in parallel, so its share overstates the wall-time
effect. The slowest rules in `linux.slnf` are `StrongAfterAwaitAnalyzer`, `KeyContextAnalyzer`,
`RenderedStateWithoutNotifyAnalyzer`, `ActionNameAnalyzer` and `EntityBorrowAnalyzer`, each between 0.4 and 0.75% of `Csc` time. No
rule is above 1%.

One edited file, as the IDE analyzes it: a comment appended to the largest file of the project (a new compilation per edit), then
that file's semantic diagnostics, then the GPX analyzers on that file. Medians of 6 edits after a warm-up; compilation-end actions,
which the IDE runs only for full-solution analysis, are not included:

| File | Compiler | GPX analyzers | GPX callbacks | No-op analyzer |
| --- | --- | --- | --- | --- |
| Workbench `WorkbenchSelfTest.cs`, 405 lines | 198 ms | 408 ms | 153 ms | 1.4 ms |
| KitGallery `SelfTestRunner.cs`, 294 lines | 48 ms | 104 ms | 30 ms | 1.5 ms |
| Gpx.Kit `Menu.cs`, 430 lines | 46 ms | 103 ms | 27 ms | 0.8 ms |

After an edit, the GPX analyzers take about twice as long as the compiler's semantic diagnostics for that file. The analyzer
callbacks are a third of that or less. No single rule takes more than 8 ms per edit. The no-op analyzer registers nothing, so the
driver's fixed cost is about 1 ms. The time outside the callbacks is not attributed to any rule; most of it is probably building the operation
trees and symbol events that operation and symbol analyzers need. A second run of the same measurement gave 288 ms for
Workbench, so these figures are good to a factor of about 1.5.

GPX1006 grows steeply with the number of releases of one handle in a single method (R13-REVIEW5 finding 12); R13-ARESOLVE owns that
fix.
<a id="gpx7004"></a>
## GPX7004: two `UseState` calls of one type on one line share one entity

**Severity:** Warning. **Category:** `Gpx.Cache`. **Code fix:** no.

GPUI's `use_state` keys its entity by the caller's file, line and column. C# has `[CallerFilePath]` and `[CallerLineNumber]` but no
caller column, so `Window.UseState` keys by file and line only. Two `UseState` calls for the same state type on one line of the same
element return the same entity: the second call gets the first one's state.

```csharp
public IIntoElement Render(Window w, Context<Panel> cx) =>
    Ui.Div().Child(w.UseState(cx, () => new Badge())).Child(w.UseState(cx, () => new Badge()));   // GPX7004 on the second
```

Fix: put each call on its own line, or use `UseKeyedState` with a different key for each.

The rule compares the line the compiler passes as the caller line, which is the line of the `UseState` name (in a call chain split
over lines, the line of `.UseState`). It looks at calls in the same function only: a call in a lambda, such as a `Ui.List` item
builder, runs under another element. Calls that pass `file` or `line` themselves are skipped. Two files with the same name in
different folders also share keys (the key holds the file name only); the rule does not see that.

## Writing a rule

The analyzers live in two projects.

- [`src/Gpx.Analyzers`](../src/Gpx.Analyzers) holds the diagnostic analyzers.
  - It targets netstandard2.0 and references `Microsoft.CodeAnalysis.CSharp` 4.14.0, the oldest compiler the supported SDKs load.
    It has no Workspaces reference.
  - [`GpxRules.cs`](../src/Gpx.Analyzers/GpxRules.cs) declares every descriptor.
  - [`GpxSymbols.cs`](../src/Gpx.Analyzers/GpxSymbols.cs) resolves the Gpx types once per compilation.
  - Each rule gets one analyzer file.
- [`src/Gpx.Analyzers.CodeFixes`](../src/Gpx.Analyzers.CodeFixes) holds the code fixes, which reference Workspaces. Each fix
  provides a `FixAllProvider`.

ID ranges: 0xxx async-callback binding and constant arguments, 1xxx ownership and borrowing, 2xxx state mutation and
notification, 3xxx thread affinity, 4xxx async lifetimes, 5xxx disposal and registrations, 6xxx render phases, 7xxx cache
invalidation, 8xxx Native AOT and actions.

To add a rule:

1. Add the descriptor to `GpxRules` with the `Rule(...)` helper.
   - The message names the problem and ends with a `Fix: ...` sentence.
   - The help link is built for you and points to this page at `#gpxnnnn`.
2. List the rule in `AnalyzerReleases.Unshipped.md`. The build fails without it (RS2000).
3. Write the analyzer.
   - Register symbol lookups in `RegisterCompilationStartAction`, and do nothing when `GpxSymbols.TryCreate` returns null (no Gpx
     reference).
   - Prefer operation actions over syntax.
   - Call `EnableConcurrentExecution` and skip generated code.
4. Add a section to this page with a `<a id="gpxnnnn"></a>` anchor, bad code, good code, the fix and the blind spots, and add a
   row to the rules table.
5. Add tests in [`tests/Gpx.Analyzers.Tests`](../tests/Gpx.Analyzers.Tests), one `<Rule>Tests.cs` per rule, registered in
   `Program.cs`. Then add the exact test IDs to `scripts/gx/pr-gpx.analyzers.tests.only`.

Shared helpers in [`src/Gpx.Analyzers/Infrastructure`](../src/Gpx.Analyzers/Infrastructure). Use these instead of writing your
own:

- `CallbackTiming.txt` and `CallbackTimingTable` record when Gpx runs each callback parameter. The timings are inline (leased or
  not), a frame phase, deferred (leased or not), the `Spawn` body, off-thread, or `Unknown`. Each line has the form
  `type | member | parameter | timing`. A test fails when a public delegate parameter has no line. Add one when you add a
  callback API. Lines match only types from the Gpx assemblies or the framework. `FrameLayout` is the layout work of a frame,
  which a subtree built in Prepaint (a `ContainerQuery` child, a list row, a cached view) does during Prepaint.
  `FrameLayoutOrPrepaint` is an element builder (`ContainerQuery`, `List`, `UniformList`) that runs in Layout or Prepaint
  depending on the element; the render-phase rules treat it as either.
- `ExecutionContexts.Classify(operation, table)` returns where an operation runs. The innermost lambda or local function
  decides. A lambda passed to a method that has no table line is `Unknown`. Inline callbacks such as `Update` have their own
  timing. `Chain` and `Effective` look through them to the frame phase or deferred context around them.
- `UseAfter.IsReachedAfter(first, then, symbol, onEveryPath)` checks whether `then` runs after `first` in the same function, on
  some path or on every path, with no write to `symbol` in between. It uses the control-flow graph and runs `finally`
  blocks on the paths that leave a `try`. Exception paths are not followed.
- `Statements.IsUnconditional(operation)` checks that the operation is not inside a branch, loop, `catch`, `??`, `?.`,
  short-circuit operand, lambda or local function.
- `Statements.IsSameEntity(a, b, ...)` treats as the same entity: the same symbol, a `var` alias that is never reassigned,
  `cx.Entity`, and the `Context` of an `Update` lambda.
- `GpxSymbols` holds the Gpx types the rules key on, resolved once per compilation.

A rule fires only where the context is known to be wrong. An `Unknown` context means the rule stays silent.

The test helpers in `Harness/` compile against the real built Gpx assemblies:

- `Verify.Diagnostics(markup)`: `{|GPX0001:async|}` marks the exact span of each expected diagnostic. Unmarked code must produce
  no compiler error and no GPX diagnostic.
- `Verify.CodeFix(markup, expected)`: applies the fixes in an `AdhocWorkspace` and compares the result with `expected` exactly.
  Then it recompiles the result and requires it to be clean.
- `Verify.NoCodeFix(markup)`: the marked diagnostics have no fix.
- The corpus tests (`CorpusTests`) compile every example and every `src/` library with the rules on. They fail on any GPX
  diagnostic, suppressed or not. A rule that fires there is a false positive or has found a real bug.
- The convention tests check each descriptor's ID, help link, anchor on this page and message.
- The adversarial tests rewrite each probe with the transformations in `Harness/Transformations.cs` and check that the verdict
  holds. Every transformation keeps the program's meaning:
  - renaming locals and parameters;
  - hoisting a receiver into a `var` local;
  - replacing a lambda with a method group;
  - moving a statement into a local function or a nested lambda;
  - toggling `var` and explicit types;
  - adding `!.` or `?.` access;
  - using aliases;
  - switching between extension and static call syntax;
  - splitting a class into partial declarations;
  - adding an unused type parameter;
  - toggling expression and block bodies.

  `Adversarial.Run(source, steps, random, ids)` marks the calls the rule reports in the original, applies the steps, and checks
  that each rewritten file still parses to the tree it was built from. `Adversarial.Rejected` then requires each marked call to be
  reported exactly once. `Adversarial.Clean` requires no diagnostic. Use them with `Prop.ForAll` over random sequences, plus one
  test per transformation (see `Gpx0001AdversarialTests`). When a transformation changes the binding on purpose, assert the
  documented difference, not a skip.

Rules must not replace runtime checks or guard overloads, because consumers can turn analyzers off. A rule that duplicates a
compiler error on the same code (such as CS0619 from a guard) should skip that code, as GPX0001 does.

Run the suite with `dotnet run --file scripts/gx.cs -- test --suite Gpx.Analyzers.Tests`.
