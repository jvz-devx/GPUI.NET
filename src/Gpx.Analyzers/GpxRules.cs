using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers;

/// <summary>Every GPX diagnostic descriptor. IDs: 0xxx async-callback binding and infrastructure, 1xxx ownership and borrowing,
/// 2xxx state mutation and notification, 3xxx thread affinity, 4xxx async lifetimes, 5xxx resource disposal, 6xxx render phases,
/// 7xxx cache invalidation, 8xxx Native AOT. Error: the runtime throws or the program is wrong whenever the code runs. Warning:
/// likely wrong. Info: style. Each message ends in "Fix: ..." and each rule has a section in docs/ANALYZERS.md (anchor
/// <c>#gpxNNNN</c>), which the help link opens. Add a rule here, list it in AnalyzerReleases.Unshipped.md, and document it.</summary>
internal static class GpxRules
{
    public const string HelpBase = "https://github.com/jvz-devx/GPUI.NET/blob/main/docs/ANALYZERS.md#";

    public static readonly DiagnosticDescriptor AsyncCallback = Rule("GPX0001", "Gpx.Async", DiagnosticSeverity.Error,
        "Async lambda, method group or discarded task passed to a synchronous Gpx callback",
        "{0} passed to synchronous callback '{1}' of '{2}'. Gpx does not await it, so everything after the first await runs after the callback returned, outside its update or lease, and a fault is lost. Fix: keep the callback synchronous and start the async work inside it with cx.Spawn(async ...).",
        "Gpx calls this callback synchronously and ignores the task an async lambda, or a lambda whose body is a task-returning call, would produce. Start async work with cx.Spawn inside a synchronous callback, then apply its result in a separate synchronous update.");

    public static readonly DiagnosticDescriptor NotifyInRender = Rule("GPX2002", "Gpx.Notify", DiagnosticSeverity.Warning,
        "Render notifies the view it is rendering",
        "Render of '{0}' notifies its own view. A notify during the draw requests no frame and runs none of the view's observers, so the change it announces shows only when something else redraws the window. Fix: notify from the event or update that changed the state and delete this call, or call window.RequestAnimationFrame() for an animation.",
        "A notify made while the window draws only invalidates the view for the next frame: it requests no frame and runs no observers. Notify where the state changes, or request an animation frame when the view animates.");

    public static readonly DiagnosticDescriptor SelfTriggeringObserver = Rule("GPX2003", "Gpx.Notify", DiagnosticSeverity.Error,
        "Observer re-triggers the source it observes",
        "This {1} callback {0} on every run, so each delivery queues the next one and the effect loop never empties on its own: the first time the callback runs, the loop runs 10,000 chained steps, then Gpx throws InvalidOperationException, skips this callback for the rest of the flush and rethrows the error when the flush ends. Fix: re-trigger only when something changed (if (changed) ...), or notify, emit or update something other than the source.",
        "Gpx delivers notifications, events and global changes in a loop that runs until no effect is queued. A callback that unconditionally re-triggers its own source keeps that loop running until the effect-depth guard throws after 10,000 chained steps.");

    public static readonly DiagnosticDescriptor WindowUsedAfterClose = Rule("GPX5003", "Gpx.Lifetime", DiagnosticSeverity.Error,
        "Window used after Close",
        "'{0}' runs on window '{1}' after it was closed ({2}), and throws because the window is closed. Fix: do the work before calling Close(), or check the handle's IsOpen first.",
        "Window.Close releases the window's views. Focus, ReplaceRoot and window handle Update and Read throw on a closed window. Error when every path from Close reaches the call and the window is in a local or by-value parameter that only the method writes; Warning when some path does, or when the window is in a field, auto-property, ref parameter or a local another function writes, which other code (including callbacks Close runs) can reassign.");

    public static readonly DiagnosticDescriptor UndisposedSurfaceSource = Rule("GPX5002", "Gpx.Lifetime", DiagnosticSeverity.Warning,
        "SurfaceSource.Create(App) is never disposed",
        "The SurfaceSource from SurfaceSource.Create(App) {0}, so its renderer resources stay allocated until the app quits. Fix: inside an entity, create it with SurfaceSource.Create(cx) on the entity's Context<T>, which disposes it when the entity is released; otherwise call Dispose() when you are done with it.",
        "SurfaceSource.Create(App) leaves disposal to the caller. SurfaceSource.Create(Context<T>) disposes the source when the entity is released.");

    public static readonly DiagnosticDescriptor OwnerlessRegistration = Rule("GPX5001", "Gpx.Lifetime", DiagnosticSeverity.Warning,
        "App-wide registration from an entity outlives the entity",
        "'{0}' registers an app-wide callback that uses this entity, and {1}. Fix: {2}.",
        "ObserveGlobal, ObserveTheme, ObserveNew, ObserveAppearance, ObserveKeyboardLayout, OnThermalStateChange, OnPowerModeChange and ObserveSystemWindowTabs called on a Context<T> end when that entity is released; on the root App they have no owner. SystemWindowTabs.Observe has no owner on any receiver. App.OnAction and AddGlobalActionListener are permanent on any receiver. Registered from an entity without an owner, they keep calling into it after it is released.");

    public static readonly DiagnosticDescriptor OffThread = Rule("GPX3001", "Gpx.Threading", DiagnosticSeverity.Error,
        "Main-thread Gpx API used off the main thread",
        "'{0}' may only run on the main thread, but this code runs off it ({1}), so {2}. Fix: do only pure work off the main thread; await it inside cx.Spawn and use '{0}' after the await.",
        "Entities, windows, App and Context run on the app's main thread and check it. Work passed to BackgroundExecutor.Run, Task.Run, a thread or a timer runs elsewhere. Snapshot the state you need first, compute off the main thread, then apply the result after the await inside Spawn.");

    public static readonly DiagnosticDescriptor ConfigureAwaitFalse = Rule("GPX3002", "Gpx.Threading", DiagnosticSeverity.Warning,
        "Main-thread Gpx API after ConfigureAwait(false)",
        "'{0}' runs after 'await ... ConfigureAwait(false)', which resumes off the main thread unless the awaited task had already finished. Fix: remove ConfigureAwait(false), so the await resumes on the main thread inside Spawn, or move this work out of the method.",
        "ConfigureAwait(false) drops the main-thread context for the rest of the method. Gpx's thread check then throws for every main-thread API after it.");

    public static readonly DiagnosticDescriptor BlockingWait = Rule("GPX3003", "Gpx.Threading", DiagnosticSeverity.Error,
        "Blocking wait on a Spawn or Timer task on the main thread",
        "'{0}' blocks the main thread on a {1} task, which needs the main thread to run: the wait never returns, and a timed wait always times out. Fix: don't block; await the task inside cx.Spawn, or move the code that needs its result into the Spawn body.",
        "Spawn starts its body on a later dispatcher turn and BackgroundExecutor.Timer completes from the dispatcher. Blocking the main thread on either deadlocks: the thread that would finish the task is the one waiting.");

    public static readonly DiagnosticDescriptor CapturedLease = Rule("GPX4001", "Gpx.Async", DiagnosticSeverity.Warning,
        "Spawn body uses leased state or a context captured from outside",
        "The Spawn body uses {0}, captured from the callback that started it. The body runs later, outside that callback's lease, so it bypasses the borrow rules and its notifications are lost once the entity is released. Fix: reach the entity through the Spawn's WeakEntity: weak.TryUpdate(app, (self, cx) => ...).",
        "A Context<T> and the state an update callback receives are valid only during that callback. A Spawn body starts on a later dispatcher turn, so it must reach the entity through the WeakEntity Spawn passes it.");

    public static readonly DiagnosticDescriptor WeakAfterAwait = Rule("GPX4002", "Gpx.Async", DiagnosticSeverity.Warning,
        "Throwing WeakEntity access after an await",
        "'{0}' runs after an await, when the entity may have been released; it then throws EntityReleasedException. Fix: use TryUpdate, which returns false for a released entity, or check weak.Upgrade() is not null first.",
        "A Spawn body can outlive its entity. After every await, reach the entity with WeakEntity.TryUpdate, which does nothing when the entity is gone.");

    public static readonly DiagnosticDescriptor StrongAfterAwait = Rule("GPX4003", "Gpx.Async", DiagnosticSeverity.Warning,
        "Captured entity, window or handle used after an await",
        "'{0}' on captured '{1}' runs after an await and throws if the {2} closed or was released meanwhile. Fix: check {3} first, or capture a WeakEntity and use TryUpdate.",
        "A captured Entity<T>, window handle or Window keeps no entity or window alive. After an await inside Spawn, check that it is still open or alive before a member that throws otherwise.");

    public static readonly DiagnosticDescriptor WallClockWait = Rule("GPX4004", "Gpx.Async", DiagnosticSeverity.Info,
        "Task.Delay or Task.Run awaited in a Spawn body",
        "'{0}' in a Spawn body ignores the app's clock and cancellation: headless tests can't advance it, and Gpx doesn't cancel it when the entity is released or the app quits. Fix: await app.BackgroundExecutor.{1}(...) instead.",
        "BackgroundExecutor.Timer follows the headless virtual clock and BackgroundExecutor.Run and Timer stop with the Spawn's scope. Task.Delay and Task.Run do neither.");

    public static readonly DiagnosticDescriptor InvalidKeystroke = Rule("GPX0101", "Gpx.Keymap", DiagnosticSeverity.Error,
        "Invalid constant keystroke text",
        "Keystroke text \"{0}\" is invalid: {1}. Parsing it throws FormatException every time this code runs. Fix: separate modifiers and the key with '-' and keystrokes with spaces, e.g. \"cmd-shift-z\" or \"cmd-k left\".",
        "Keystroke.Parse and the KeyBinding constructors throw FormatException for text that does not parse. The analyzer checks constant text with the parser Gpx runs.");

    public static readonly DiagnosticDescriptor InvalidKeyContext = Rule("GPX0102", "Gpx.Keymap", DiagnosticSeverity.Error,
        "Invalid constant key context or context predicate",
        "{0} \"{1}\" is invalid: {2}. Parsing it throws FormatException every time this code runs. Fix: a key context is identifiers and key=value pairs (\"Editor mode=full\"); a predicate combines identifiers with !, ==, !=, &&, ||, > and parentheses (\"Editor && !ReadOnly\").",
        "KeyContext parsing (.KeyContext(\"...\"), KeyContext.Parse, the string conversion) and KeyBinding context predicates throw FormatException for text that does not parse. The analyzer checks constant text with the parser Gpx runs.");

    public static readonly DiagnosticDescriptor RejectedArgument = Rule("GPX0103", "Gpx.Arguments", DiagnosticSeverity.Error,
        "Constant argument that the API always rejects",
        "{0} always throws for this argument: {1}. Fix: {2}.",
        "The call checks this argument and throws for the constant value passed, on every run and every platform.");

    public static readonly DiagnosticDescriptor AbstractActionListener = Rule("GPX8001", "Gpx.Actions", DiagnosticSeverity.Error,
        "Action listener for an abstract or interface action type",
        "'{0}' is {1}, but Gpx matches action listeners by the exact runtime type of the dispatched action, so this listener never runs. Fix: register one listener per concrete action type.",
        "Action dispatch looks listeners up by action.GetType(). A listener registered for an interface or abstract base type matches no action.");

    public static readonly DiagnosticDescriptor ActionReferenceEquality = Rule("GPX8002", "Gpx.Actions", DiagnosticSeverity.Warning,
        "Action class compared by reference",
        "Action class '{0}' uses reference equality, so keymap lookups with a new instance (KeyEquivalentFor, BindingsForAction) never find its bindings and menus show no shortcut. Fix: declare it as a record, or override Equals and GetHashCode.",
        "Keymap.BindingsForAction compares actions with Equals. A plain class compares by reference, so a menu item's new action instance matches no binding.");

    public static readonly DiagnosticDescriptor DuplicateActionName = new("GPX8003",
        "Two action types share an action name",
        "Action name '{0}' is used by both '{1}' and '{2}'. Registering both in one ActionRegistry throws ArgumentException, and keymap entries that name '{0}' can only build one of them. Fix: give one of them its own name, e.g. implement IAction.Name as \"{3}\".",
        "Gpx.Actions", DiagnosticSeverity.Warning, isEnabledByDefault: true,
        "Action names key the ActionRegistry, which throws when a second type registers a name. The default name is the last namespace segment and the type name, so types with the same name in namespaces that end alike, or nested in different classes, collide.",
        HelpBase + "gpx8003", WellKnownDiagnosticTags.CompilationEnd);

    public static readonly DiagnosticDescriptor GlobalNeverSet = new("GPX8004",
        "Global read but never set",
        "Global '{0}' is read with {1}, but nothing in this assembly sets it, so the read throws InvalidOperationException. Fix: call SetGlobal(new {0}(...)) at startup, or read it with GlobalOrDefault(() => new {0}()).",
        "Gpx.Globals", DiagnosticSeverity.Warning, isEnabledByDefault: true,
        "App.Global<G> and UpdateGlobal<G> throw when no global of type G is set. The type is internal to this assembly, so only this assembly can set it.",
        HelpBase + "gpx8004", WellKnownDiagnosticTags.CompilationEnd);

    public static readonly DiagnosticDescriptor EntityBorrowed = Rule("GPX1001", "Gpx.Ownership", DiagnosticSeverity.Error,
        "Entity read or updated while it is already leased",
        "'{0}' is {1} while {2} already leases it, so this throws EntityAlreadyBorrowedException every time it runs. Fix: use the state and Context<T> that {2} passed in, or schedule the change after the update with cx.Defer(...).",
        "Gpx leases an entity while its Update callback, its New builder, its Render, or a listener, observer or subscription registered on its context runs. Reading or updating the same entity again inside that lease throws EntityAlreadyBorrowedException. Use the state and context the callback received.");

    public static readonly DiagnosticDescriptor EntityNotView = Rule("GPX1002", "Gpx.Ownership", DiagnosticSeverity.Error,
        "Entity used as an element when its type cannot render",
        "Entity<{0}> is used as an element, but {0} does not implement IRender<{0}>, so the first layout throws InvalidOperationException. Fix: render a view entity whose type implements IRender<T> and pass this entity to it, or implement IRender<{0}> on {0}.",
        "Every Entity<T> converts to IIntoElement, but only an entity whose T implements IRender<T> can render. A model entity used as a child, an AnyView or an element type argument compiles and then throws at the first layout.");

    public static readonly DiagnosticDescriptor ElementStateBorrowed = Rule("GPX1005", "Gpx.Ownership", DiagnosticSeverity.Error,
        "Element state borrowed again inside its own callback",
        "Element state {0} for id '{1}' is borrowed again inside the callback that already borrows it, so the window throws InvalidOperationException (\"is already borrowed\"). Fix: use the state passed to the outer callback, or use a different id.",
        "Window.WithElementState lends the state for (id, state type) for the whole callback. A nested WithElementState or WithOptionalElementState for the same window, id and state type throws.");

    public static readonly DiagnosticDescriptor EntityUsedAfterRelease = Rule("GPX1006", "Gpx.Ownership", DiagnosticSeverity.Error,
        "Entity read or updated after it was released",
        "'{0}' is {1} after {2}.Release(...) released it ({3}), and a released entity throws EntityReleasedException. Fix: read or update it before releasing it, or check {2}.IsReleased first.",
        "AnyEntity.Release releases the entity at once. A later Read or Update of the same handle throws EntityReleasedException. The rule reports an Error when every path from the release reaches the use, and a Warning when only some paths do.");

    public static readonly DiagnosticDescriptor EntityPerRender = Rule("GPX1003", "Gpx.Ownership", DiagnosticSeverity.Warning,
        "Entity created on every render",
        "Render creates a new Entity<{0}> every time it runs, and each one lives until its owner is released, so entities pile up and the state starts over each frame. Fix: create it once and keep the handle in a field, or use window.UseState(cx, ...) for state that belongs to this render position.",
        "An entity created with New is owned by the context's entity (or the app) and lives until that owner is released. Creating one unconditionally in Render leaks one entity per frame and loses its state. Window.UseState keeps one entity per render position and releases it when it is no longer rendered.");

    public static readonly DiagnosticDescriptor ContextStored = Rule("GPX1004", "Gpx.Ownership", DiagnosticSeverity.Warning,
        "Context<T> stored beyond its callback",
        "'{0}' keeps a {1} after the callback that received it returns, so later code can change the entity without its lease or after it was released, when Notify does nothing. Fix: store the entity handle or cx.WeakEntity and update it later with the App you have then.",
        "A Context<T> is valid only inside the callback Gpx handed it to, while the entity is leased. Kept in a field, a property or a captured primary-constructor parameter, it lets later code act on the entity outside that lease.");

    public static readonly DiagnosticDescriptor PaintOutsidePaint = Rule("GPX6001", "Gpx.RenderPhase", DiagnosticSeverity.Error,
        "Paint call outside the paint phase",
        "{0} is called {1}, and Gpx throws when it is called outside the paint phase. Fix: paint from an element's Paint override or the second Ui.Canvas callback, using state the earlier phase or the event stored.",
        "Window.Paint* methods, ShapedLine.Paint and WrappedLine.Paint add primitives to the scene that is being painted. They throw InvalidOperationException during layout, prepaint and outside a frame.");

    public static readonly DiagnosticDescriptor DeferDrawOutsidePrepaint = Rule("GPX6003", "Gpx.RenderPhase", DiagnosticSeverity.Error,
        "DeferDraw outside the prepaint phase",
        "{0} is called {1}, and Gpx throws when it is called outside prepaint. Fix: call it from an element's Prepaint override, or wrap the child in Ui.Deferred(child).",
        "Window.DeferDraw schedules an element to be prepainted and painted after its siblings. It throws InvalidOperationException outside the prepaint phase.");

    public static readonly DiagnosticDescriptor UseStateOutsideRender = Rule("GPX6004", "Gpx.RenderPhase", DiagnosticSeverity.Error,
        "UseState or UseKeyedState outside rendering",
        "{0} is called {1}, and Gpx throws when render-scoped state is requested outside layout or prepaint. Fix: call it in Render and capture the returned Entity<T> in the callback.",
        "Window.UseState and UseKeyedState tie an entity to the element being rendered. They throw InvalidOperationException during paint and outside a frame.");

    public static readonly DiagnosticDescriptor RegistrationOutsideFrame = Rule("GPX6005", "Gpx.RenderPhase", DiagnosticSeverity.Error,
        "Frame-scoped input registration outside a frame",
        "{0} is called {1}. It registers for the frame being built, so outside a frame the registration is dropped (newer Gpx versions throw). Fix: register it from an element's Prepaint or Paint or a Ui.Canvas callback, or use the element methods (.OnKeyDown, .OnMouseMove, .OnAction) in Render.",
        "Window input registrations (OnMouseEvent, OnKeyEvent, OnAction, InsertHitbox, SetKeyContext, SetCursorStyle and the others) go into the frame being built. The next frame starts with none, so a registration made in a listener, observer, OnNextFrame callback or Spawn body never takes effect.");

    public static readonly DiagnosticDescriptor MissingElementId = Rule("GPX6006", "Gpx.RenderPhase", DiagnosticSeverity.Error,
        "Element keeps state between frames but has no id",
        "{0} keeps state between frames, so this element needs an id, and Gpx throws during layout without one. Fix: add .Id(\"name\") (unique among its siblings) to the element, or for focus and scrolling pass your own handle with .TrackFocus(handle) or .TrackScroll(handle).",
        "Click, active, drag, hover-listener, tooltip, surface-pointer, focus and scroll state is stored per element id between frames. An element that uses one of them without .Id(...) throws InvalidOperationException in the first layout that renders it.");

    public static readonly DiagnosticDescriptor RegistrationInRender = Rule("GPX6007", "Gpx.RenderPhase", DiagnosticSeverity.Warning,
        "Lasting registration made on every render",
        "{0} is called on every render, so each frame adds another registration and its callback runs once for every frame rendered so far. Fix: register it once, in the constructor or where the view is created, and keep the returned Subscription.",
        "Render runs once per frame. Observers, subscriptions, release and quit callbacks, global action listeners, key bindings, focus listeners and Spawn calls made in it are added again each frame and never removed by the next render.");

    public static readonly DiagnosticDescriptor UseStateInLoop = Rule("GPX7001", "Gpx.Cache", DiagnosticSeverity.Warning,
        "Render-scoped state requested with the same key on every iteration",
        "{0} is called {1}, and its key is the same on every iteration, so every item shares one entity. Fix: call UseKeyedState with a key built from the item, such as new ElementId(\"row\", item.Id).",
        "UseState keys its entity by source file and line, so every iteration of a loop gets the same entity. UseKeyedState needs a key that differs per item.");

    public static readonly DiagnosticDescriptor HandleCreatedInRender = Rule("GPX7002", "Gpx.Cache", DiagnosticSeverity.Warning,
        "Handle that keeps state between frames created on every render",
        "{0} creates a new handle on every render, so the scroll position, measured sizes or focus it holds are lost each frame. Fix: create it once in the constructor and keep it in a field.",
        "ListState, ScrollHandle, UniformListScrollHandle and FocusHandle carry state from one frame to the next. Render runs every frame, so a handle created there starts empty each time.");

    public static readonly DiagnosticDescriptor DuplicateButtonLabel = Rule("GPX6009", "Gpx.RenderPhase", DiagnosticSeverity.Warning,
        "Two Kit buttons with the same label and no id in one Render",
        "Kit.Button(\"{0}\") has no .Id and the same label as the button on line {1}, so both claim the id 'button:{0}' and Kit throws when they render in the same view. Fix: give this one its own id, e.g. .Id(\"{2}\").",
        "Kit.Button without .Id keys its focus and press state by \"button:\" + label. Two such buttons rendered by one view in one frame claim the same id, and KitState throws.");

    public static readonly DiagnosticDescriptor OverlayWithoutKitRoot = new("GPX6008", "Kit overlay in an app that never calls Kit.Root",
        "{0} needs a Kit.Root in its window, and this app never calls Kit.Root, so Kit throws when the overlay renders. Fix: return Kit.Root(yourContent) from the root view's Render.",
        "Gpx.RenderPhase", DiagnosticSeverity.Warning, isEnabledByDefault: true,
        "Kit dialogs, menus, Select, Popover, Tooltip and CommandPalette register with the overlay layer of Kit.Root. In a window without one, Overlays.Request throws InvalidOperationException.",
        HelpBase + "gpx6008", WellKnownDiagnosticTags.CompilationEnd);

    public static readonly DiagnosticDescriptor CachedViewReadsUnobservedGlobal = new("GPX7003", "Cached view reads a global it doesn't observe",
        "{0} is read in Render of {1}, which is rendered through ToAnyView().Cached(...), and {1} never observes it, so the view keeps showing the old value after it changes. Fix: in the constructor, cx.ObserveGlobal<{2}>(_ => cx.Notify()) and keep the subscription.",
        "Gpx.Cache", DiagnosticSeverity.Warning, isEnabledByDefault: true,
        "A cached view renders again only when an entity it read notifies or its bounds, mask, text style or opacity change. Reading a global is not recorded, so a change to it leaves the cached frame on screen.",
        HelpBase + "gpx7003", WellKnownDiagnosticTags.CompilationEnd);

    public static readonly DiagnosticDescriptor RenderedStateWithoutNotify = Rule("GPX2001", "Gpx.Notify", DiagnosticSeverity.Warning,
        "Rendered state changed without a notify",
        "{0} changes '{1}', which {2}.Render reads, and nothing in it notifies {2}. The window keeps showing the old value until something else redraws it. Fix: {3}.",
        "A window redraws a view only after the view's entity notifies, or after an explicit refresh. A listener, update or Context<T> method that changes a field Render reads must call cx.Notify(), or the change does not show.");

    public static readonly DiagnosticDescriptor UseStateSharedLine = Rule("GPX7004", "Gpx.Cache", DiagnosticSeverity.Warning,
        "Two UseState calls of one type on one line share one entity",
        "This UseState<{0}> is on line {1}, like an earlier UseState<{0}> in the same function, and UseState keys its entity by file and line, so both calls get the same entity. Fix: put each call on its own line, or call UseKeyedState with a different key for each.",
        "UseState has no caller column in C#, so it keys its entity by the calling file and line only (GPUI keys by line and column). Two calls for the same state type on one line of one element return the same entity.");

    static DiagnosticDescriptor Rule(string id, string category, DiagnosticSeverity severity, string title, string message, string description) =>
        new(id, title, message, category, severity, isEnabledByDefault: true, description, HelpBase + id.ToLowerInvariant());
}
