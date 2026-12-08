# Gpx — Phase 1 contract (architecture, API mapping, ownership, gates)

> Historical record from December 5–6, 2026. Not maintained.

Gpx is an **unofficial clean-room port of Zed's GPUI programming model to C# / .NET 11 Native AOT** (macOS arm64 first).
It is not affiliated with or endorsed by Zed Industries. Reference: upstream `zed-industries/zed` **main @ 7c643f4538453dab53a963456a0eed06f12fc8c2**
(2026-12-05T20:29:47Z), crates `gpui`, `gpui_macos`, `gpui_apple`, `gpui_platform`; sparse read-only checkout in `.reference/zed`
(not part of the deliverable, deleted at the end). Also https://www.gpui.rs/.

**Clean-room rule (all agents):** read upstream to learn *public API shape and observable behavior*. Never copy upstream source,
shaders, comments or tests (Apache-2.0/GPL code must not enter this repo). Write your own implementation from the behavior.
When you mirror a behavior, cite the upstream file path in a comment ("behavior mirrors gpui/src/window.rs dispatch order"), not its code.

## 1. Architecture

```
examples/* (D)  ── user code: Entities + IRender views + actions/keybindings
src/Gpx.Components (C) ── proof components (Button, Checkbox/Switch, TextInput) built ONLY on public core API
src/Gpx (core: B owns app/element/layout/style/text/scene/frame loop; C owns input/focus/actions/interactivity)
   App, Entity<T>, Context<T>, Window, IElement lifecycle, Div/Text/UniformList/Canvas, flex layout engine,
   TextSystem (shaping cache, wrapping), Scene/primitives, dispatch tree, focus, keymap, actions
   ─── IPlatform / IPlatformWindow / IPlatformTextSystem / IPlatformAtlas  (src/Gpx/Platform/*.cs, lead-owned seam)
src/Gpx.Platform.Mac (A): AppKit app/window/menus/clipboard/input/IME, CoreText text system, Metal renderer
   (+ CoreGraphics fallback replaying the SAME Scene), via native/ (Objective-C shim, stable C ABI, static lib for AOT)
src/Gpx.Platform.Headless (B): deterministic platform for tests (fake text metrics, in-memory atlas, scene capture)
```

Frame pipeline (mirrors GPUI): entity `Notify()` → window marked dirty → platform `RequestFrame` (display-link, idle = no frames)
→ `OnRequestFrame` → `Window.Draw()`: root view `Render` → element tree → **request_layout** (flex engine) → compute layout
→ **prepaint** (hitboxes, scroll offsets, element state) → **paint** (primitives into `Scene`, dispatch/focus/input registrations)
→ `IPlatformWindow.Draw(scene)` → Metal: batches → instanced draws (quads/shadows/underlines/glyph sprites from atlas), clip via ContentMask.

GPU honesty (doc in docs/RENDERING.md, agent A): Metal path = genuine custom GPU commands (our shaders, our vertex/instance data,
our atlas textures). CoreGraphics fallback = CPU raster; composition by WindowServer/Core Animation. Never claim one as the other.

## 2. Upstream → .NET API mapping (first order; full matrix + gaps: docs/API-MAPPING.md, maintained by F, seeded by B/C)

| GPUI (Rust) | Gpx (C#) | Owner |
|---|---|---|
| `gpui_platform::application().run(\|cx\| ..)` | `MacPlatform.Application().Run(cx => ..)`; `Application.New(IPlatform).Run(Action<App>)` | B (+A for MacPlatform) |
| `App`, `cx.quit()`, `cx.activate(true)`, `cx.set_menus`, `cx.on_action`, globals | `App` class: `Quit()`, `Activate(bool)`, `SetMenus`, `OnAction<A>`, `SetGlobal<G>/Global<G>` | B (+C actions) |
| `cx.open_window(opts, \|window, cx\| cx.new(\|cx\| V{..}))` | `cx.OpenWindow(opts, (window, cx) => cx.New(cx => new V(..)))` → `WindowHandle<V>` | B |
| `Entity<T>`, `WeakEntity<T>`, `cx.new`, `e.read(cx)`, `e.update(cx, \|t, cx\| ..)`, `downgrade/upgrade` | `Entity<T>` (class handle), `WeakEntity<T>`, `cx.New<T>(Func<Context<T>,T>)`, `e.Read(cx)`, `e.Update(cx, (t, cx) => ..)`, `Downgrade()/Upgrade()` | B |
| `Context<T>`: `notify`, `observe`, `subscribe`, `emit` (`EventEmitter<E>`), `on_release`, `observe_release`, `listener`, `spawn`, `entity()` | `Context<T>`: `Notify()`, `Observe`, `Subscribe<U,E>`, `Emit<E>` (`T : IEventEmitter<E>`), `OnRelease`, `ObserveRelease`, `Listener`, `Spawn`, `Entity`; implicit `Context<T>` → `App` | B |
| `Subscription` (drop = unsubscribe, `.detach()`) | `Subscription : IDisposable` (`Dispose` = unsubscribe, `Detach()`); auto-cancelled when either side is released | B |
| Entity release when last strong handle drops (refcount) | **Deliberate .NET mapping**: deterministic ownership — released by `entity.Release(cx)`, when its owner entity is released (entities created from a `Context<T>` are owned by T), when its window closes (root view tree), or at app quit (`OnRelease` runs, reverse creation order). `WeakEntity.Upgrade()` → null after release; using a released entity throws `EntityReleasedException`. GC never releases a live entity. | B |
| `impl Render for V { fn render(&mut self, window, cx: &mut Context<Self>) -> impl IntoElement }` | `class V : IRender<V> { public IIntoElement Render(Window window, Context<V> cx) }` | B |
| `IntoElement`, `AnyElement`, `RenderOnce`/`#[derive(IntoElement)]` components | `IIntoElement` (`AnyElement IntoElement()`), `AnyElement`, `IRenderOnce` (`IIntoElement Render(Window, App)`) | B |
| `Element` trait: `request_layout → (LayoutId, S1)`, `prepaint(bounds, &mut S1) → S2`, `paint(bounds, &mut S1, &mut S2)` | `abstract class Element<TLayout,TPrepaint> : IElement` with `RequestLayout(GlobalElementId?, Window, App) → (LayoutId, TLayout)`, `Prepaint(id, Bounds, ref TLayout, Window, App) → TPrepaint`, `Paint(id, Bounds, ref TLayout, ref TPrepaint, Window, App)` | B |
| `ElementId`, `GlobalElementId`, `window.with_element_state` (retained state keyed across frames) | `ElementId` (string/int/compound), `GlobalElementId` (path), `window.WithElementState<S,R>(GlobalElementId, Func<S?, Window, (R, S)>)` — state persists while the id is painted each frame, dropped otherwise | B |
| `div()`, `.flex().flex_col().gap_2().p_4().size_full().bg(rgb(..)).child(..).children(..)` | `Gpx.Ui.Div()`, `.Flex().FlexCol().Gap2().P4().SizeFull().Bg(Colors.Rgb(..)).Child(..).Children(..)` (Styled extension methods, generic self type) | B |
| `Style`/`StyleRefinement`, `Length`, `rems`, `px`, `relative` | `Style`/`StyleRefinement`, `Length` (Auto / Px / Rems / Fraction), `Units.Px/Rems/Relative` | B |
| Taffy flexbox layout: `window.request_layout`, `request_measured_layout`, `layout_bounds` | own flexbox engine (no Taffy): `window.RequestLayout(Style, IEnumerable<LayoutId>, App)`, `RequestMeasuredLayout(Style, App, MeasureFunc)`, `LayoutBounds(LayoutId)` | B |
| text: `"str"` as element, `StyledText`, `SharedString`, `TextStyle`, line wrapping, `ShapedLine/WrappedLine` | `string` → text element (`Ui.Text`), `StyledText` with highlight runs, `TextStyle`, `TextSystem.ShapeLine/ShapeText`, `ShapedLine`, `WrappedLine` | B (+A CoreText) |
| `uniform_list(id, count, \|range, window, cx\| ..)`, `UniformListScrollHandle` | `Ui.UniformList(id, count, (range, window, cx) => ..)`, `UniformListScrollHandle` | B |
| `canvas(prepaint, paint)`, custom elements | `Ui.Canvas(prepaint, paint)` and user `Element<,>` subclasses | B |
| overflow scroll + `ScrollHandle` | `.OverflowYScroll()`, `.TrackScroll(ScrollHandle)` | B style + C interactivity |
| `.id(..)`, `.on_click`, `.on_mouse_down/up/move`, `.on_scroll_wheel`, `.hover(\|s\| ..)`, `.active(..)`, `.cursor_pointer()` | `.Id(..)`, `.OnClick`, `.OnMouseDown/Up/Move`, `.OnScrollWheel`, `.Hover(s => ..)`, `.Active(..)`, `.CursorPointer()` | C |
| `FocusHandle`, `cx.focus_handle()`, `.track_focus(&h)`, `window.focus(&h)`, `.tab_index`, `.tab_stop`, `.focus(\|s\| ..)`, `.focus_visible` | same names in PascalCase; Tab/Shift-Tab traversal in tree order + tab_index | C |
| `actions!(ns, [A, B])`, `#[derive(Action)]`, `KeyBinding::new("cmd-up", A, Some("Ctx"))`, `cx.bind_keys`, `.key_context("Ctx")`, `.on_action(cx.listener(..))`, `window.dispatch_action` | `sealed record A : IAction;`, `new KeyBinding("cmd-up", new A(), "Ctx")`, `cx.BindKeys(..)`, `.KeyContext("Ctx")`, `.OnAction<A>(cx.Listener<A>((self, a, window, cx) => ..))`, `window.DispatchAction(a, cx)` | C |
| `EntityInputHandler` / `ElementInputHandler` / `window.handle_input` (IME) | `IEntityInputHandler`, `ElementInputHandler<V>`, `window.HandleInput(focusHandle, handler, cx)` → `IPlatformInputHandler` | C (+A native IME) |
| `Scene` (Quad/Shadow/Underline/Mono/Polychrome sprites, content mask), `PlatformAtlas`, Metal renderer | `Scene`, primitives, `IPlatformAtlas` (src/Gpx/Scene, src/Gpx/Platform); Metal renderer in Gpx.Platform.Mac | B / A |
| `Platform`, `PlatformWindow`, `PlatformDispatcher`, `PlatformTextSystem` | `IPlatform`, `IPlatformWindow`, `IPlatformDispatcher`, `IPlatformTextSystem` | lead seam / A,B implement |
| `cx.spawn(async move \|cx\| ..)`, `Task`, background executor, `Timer` | `cx.Spawn(async (weakThis, cx) => ..)` returning `Task`; awaits resume on main thread (SynchronizationContext over the dispatcher); `cx.BackgroundExecutor.Run`, `Timer(TimeSpan)` | B |
| `TestAppContext` / `VisualTestContext`, `simulate_keystrokes`, `simulate_click` | `TestAppContext` on the headless platform: `SimulateKeystrokes("cmd-a backspace")`, `SimulateInput(text)`, `SimulateClick(pos)`, `RunUntilParked()` | B (context) + C (simulate*) |

**Scope update (Jens, 2026-12-05 23:00): v0.1 = Milestone 1 only; the parity backlog in docs/PARITY-PLAN.md (M2/M3) is in scope overnight.** Items below are deferred until M1 is green, not dropped: Linux/Windows/web platforms, accessibility tree (AX),
`list` (variable-height), `img`/`svg`, paths/`PathBuilder`, animations, drag & drop, tooltips/popovers/`anchored`/`deferred`,
inspector, hot-reloadable assets, multi-window move, `cached` views, prompts/file dialogs, full Taffy parity (grid).
Upgrade any of these into scope only after the acceptance criteria below are green.

## 3. Seams between agents (exact signatures; implement, do not rename)

### 3.1 Window is a partial class
- `src/Gpx/Window/Window.cs` (+ any `Window.*.cs` except below): **B** — frame loop, render/layout/prepaint/paint driving, element
  offset & content-mask stacks, element state, text style stack, paint APIs (`PaintQuad`, `PaintShadows`, `PaintUnderline`,
  `PaintGlyph`, `PaintEmoji`, `PaintLayer`), `Refresh()`, `ScaleFactor`, `ViewportSize`, `RemSize`, `TextSystem`.
- `src/Gpx/Window/Window.Input.cs`, `Window.Focus.cs`, `Window.Actions.cs`: **C** — hitboxes, mouse/key listeners, dispatch tree,
  focus, actions, keymap matching, IME bridge. B calls these hooks (C provides them; B may add temporary no-op bodies in
  `Window.InputStubs.cs` until C lands — C deletes that file when replacing it):
  ```csharp
  internal void InputBeginFrame();                    // B: at start of Draw(), before rendering (clears next-frame dispatch data)
  internal void InputEndFrame();                      // B: after paint, before platform Draw (swap frames, re-hit-test mouse, push IME handler)
  internal DispatchEventResult DispatchPlatformInput(PlatformInput e, App cx); // B wires IPlatformWindow.OnInput to this
  internal void PushDispatchNode(); internal void PopDispatchNode();             // B: around each AnyElement paint
  internal void OnWindowActivationChanged(bool active, App cx);
  ```
  Public API C exposes on Window: `Hitbox InsertHitbox(Bounds, HitboxBehavior)`, `bool Hitbox.IsHovered(Window)`,
  `void OnMouseEvent<TEvent>(Action<TEvent, DispatchPhase, Window, App>)`, `void OnKeyEvent<TEvent>(..)`,
  `void OnModifiersChanged(..)`, `void SetKeyContext(KeyContext)`, `void SetFocusHandle(FocusHandle, App)`,
  `void OnActionListener(Type, Action<IAction, DispatchPhase, Window, App>)`, `void HandleInput(FocusHandle, IElementInputHandler, App)`,
  `void Focus(FocusHandle)`, `void Blur()`, `FocusHandle? FocusedHandle`, `void FocusNext()`, `void FocusPrev()`,
  `void DispatchAction(IAction, App)`, `void SetCursorStyle(CursorStyle, Hitbox)`, `Point MousePosition`, `Modifiers Modifiers`.
- `src/Gpx/Interactivity/**`: **C** — `Interactivity` (GPUI's Interactivity inside div.rs) and the `IInteractiveElement` /
  `IStatefulInteractiveElement` fluent extension methods. **B's `Div` composes it** and calls exactly:
  ```csharp
  public sealed class Interactivity {
    public ElementId? ElementId { get; set; }
    public StyleRefinement BaseStyle { get; }              // B's Styled methods write here (Div.Style => Interactivity.BaseStyle)
    public LayoutId RequestLayout(GlobalElementId? id, Window window, App cx, Func<Style, Window, App, LayoutId> f);
    public void Prepaint(GlobalElementId? id, Bounds bounds, Size contentSize, Window window, App cx,
                         Action<Style, Point /*scrollOffset*/, Hitbox?, Window, App> f);
    public void Paint(GlobalElementId? id, Bounds bounds, Hitbox? hitbox, Window window, App cx,
                      Action<Style, Window, App> paintChildren);  // paints background/border/shadow via B's Style.Paint, then children
    public Style ComputeStyle(GlobalElementId? id, Hitbox? hitbox, Window window, App cx); // base + focus/hover/active refinements
  }
  ```
  Phase 1 **B** writes a minimal non-interactive `Interactivity` (style passthrough, no events) so Div works immediately; **C** then
  takes over the file. Until handover, B edits it; after C's first edit, only C.
- `Style.Paint(Bounds, Window, App, Action continuation)` (background, border, shadow, then continuation, B) is what Interactivity.Paint calls.

### 3.2 Platform seam
`src/Gpx/Platform/*.cs`, `src/Gpx/Scene/Primitives.cs` — lead-owned contract. Additive members: allowed for the consumer that needs them,
note in `coord/CHANGELOG.md` in the same edit. Breaking change: write `coord/issues/<agent>-<topic>.md` and wait for the lead.
`Scene.cs`, `Geometry`, `Color`: owned by B after phase 1 (A may request changes via issues).

### 3.3 Native shim (A)
`native/include/gpx_native.h` is the only C ABI. All exported symbols `gpx_*`, plain C types, UTF-16 strings as `(const uint16_t*, int32_t len)`,
callbacks to C# via `[UnmanagedCallersOnly]` function pointers (no delegates/marshalling stubs), blittable structs only (`[LibraryImport]`
or `DllImport` with `DisableRuntimeMarshalling`). JIT builds load `libgpx_native.dylib`; Native AOT links `libgpx_native.a`
(`NativeLibrary` + `DirectPInvoke`) so the .app has a single executable. Exceptions never cross the boundary (catch in every callback).

## 4. Ownership (write only inside your area; read anything)

| Agent | Writes | Main deliverable |
|---|---|---|
| lead | docs/PHASE1.md, src/Gpx/Platform/*.cs, src/Gpx/Scene/Primitives.cs, tests/Gpx.TestKit, Directory.Build.props, global.json, nuget.config, Gpx.slnx (others add their own project lines), coord/README.md | contract, integration, gates, parent-thread milestones |
| **A** native/render | native/**, src/Gpx.Platform.Mac/**, tests/Gpx.Render.Tests/**, docs/RENDERING.md | AppKit app/window/menus/input/IME/clipboard/cursor, CoreText text system, Metal renderer + atlas, CG fallback, offscreen readback |
| **B** core | src/Gpx/** except Platform/*.cs, Primitives.cs and C's files; src/Gpx.Platform.Headless/**; tests/Gpx.Core.Tests/**; docs/API.md (core sections) | App/Entity/Context/Window frame loop/Element/Div/Text/UniformList/Canvas/layout/style/text system/scene/executor/TestAppContext |
| **C** input/widgets | src/Gpx/Window/Window.{Input,Focus,Actions}.cs, src/Gpx/Interactivity/**, src/Gpx/Input/**, src/Gpx/Actions/**, src/Gpx/Focus/**, src/Gpx/Keymap/**, src/Gpx.Components/**, tests/Gpx.Input.Tests/** | hit-test/mouse/key dispatch, focus+tab, actions/keymap/key contexts, IME handler, TextInput, Button/Checkbox/Switch, clipboard semantics |
| **D** examples/docs | examples/**, docs/QUICKSTART.md, docs/ACCESSIBILITY.md, docs/API-GUIDE.md, README.md | Counter, ActionsTodo (state/actions/keybindings), CustomElementList (imperative Element + uniform_list), Showcase demo (Metal, shared state driven by controls + keyboard, self-test mode) |
| **E** packaging/bench | gx, scripts/** (except env.sh/locked.sh/dotnet.sh: additive edits ok), bench/**, packaging/**, results/**, LICENSE, THIRD_PARTY_NOTICES.md, docs/BENCHMARKS.md, docs/DEV-LOOP.md | one-command dev/test/publish/package/bench/smoke, .app + DMG, size/startup/idle memory/CPU/scroll-redraw benchmarks, clean vs warm edit-to-visible |
| **F** verification | tests/Gpx.Verification/**, docs/VERIFICATION.md, docs/API-MAPPING.md (gap matrix), coord/issues/F-*.md | independent acceptance checks: AOT warning gate, no-JIT proof, .app launch + input evidence, Metal offscreen/onscreen readback, parity matrix vs upstream. Never edits others' files: files issues. |

## 5. Rules for every agent
1. **Opus only, no nesting:** do not start subagents (no Agent/Task tool, no delegate_task, no Workflow, no advisor/reviewer tools).
2. **Heavy work goes through the lock:** `./gx build|test|run` or `scripts/locked.sh <cmd>`. Never run two builds yourself; never bypass the lock.
   Use `-m:4` max. Light commands (reading, grep, single-file clang syntax checks < 5 s) need no lock.
3. **Keep the shared tree compiling.** Batch your edits, build, fix. If someone else's file breaks the build, do not edit it: wait a few
   minutes, retry, and if still broken write `coord/issues/<you>-build-<topic>.md`. Never leave your own files broken when you pause.
4. No git anywhere (this folder is not a repo; never `git init`; `.reference/zed` is read-only). No global installs, no Homebrew/nix changes,
   no TCC/security changes, no network except official NuGet restores. Do not touch ~/ or other projects. Never write the user's
   general clipboard in tests (use `GPX_PASTEBOARD_NAME` private pasteboards or the headless platform).
5. Do not delete outputs you did not create. `artifacts/` is regenerable build output; `results/` holds raw measurements (keep).
6. Status: keep `coord/status/<agent>.md` current (what works, what is next, blockers, exact verification commands + results).
   Additive contract changes → `coord/CHANGELOG.md`. Questions/blockers for the lead → `coord/issues/<agent>-<topic>.md`.
7. Honesty: report what you verified with which command and output. Mark unverified items. No placeholders presented as features.
8. Native AOT: no reflection-based serialization, no `Expression.Compile`, no `Assembly.Load`, no `dynamic`; publish must have
   **zero** IL2xxx/IL3xxx warnings. Generic virtual methods and `MakeGenericType` only if AOT-safe.

## 6. Waves and gates
- **Wave 1 (now, all parallel):** B core skeleton compiling within its first step (types + stubs), then real implementation;
  A native window + Metal clear/quads + CoreText; C input layer against the seams; D example apps written against §2 (compile once B lands);
  E scripts/packaging/bench harness; F verification harness + AOT gate + mapping/gap matrix draft.
- **Gate 1 (lead):** `examples/Counter` published Native AOT as a .app, opens a real AppKit window rendered by **Metal**, button click
  and keybinding change state; size measured. → parent milestone 1.
- **Gate 2:** Showcase demo: text (Unicode incl. emoji/CJK/RTL shaping), TextInput editing + IME marked text, focus/tab, hover/active,
  scroll + uniform_list (10k rows), resize/HiDPI, shared state; headless + input tests green; offscreen Metal pixel tests green. → milestone 2.
- **Gate 3:** packaging (.app + DMG), benchmarks with raw results, smoke launch with exit/input evidence, F's independent verification
  report, docs complete, parity/gap matrix precise. → milestone 3 / handoff.

## 7. Acceptance (v0.1, macOS arm64) — plus the DX gate in docs/PARITY-PLAN.md (DX1–DX8), which is an acceptance gate
Runnable standalone Cocoa .app; `net11.0` `osx-arm64` Native AOT publish with zero AOT/trim warnings; no JIT/runtime dependency (no
libcoreclr/clrjit, no .dll in the bundle); stable lifecycle (window close, app quit, entity release, native handle disposal).
Component model with row/column/padding/alignment/constraints, clipping/scroll, Unicode text rendering + measurement (limitations stated),
focus/tab traversal + pointer hit-testing, styled text/button/toggle/scroll list/usable text field, resize + HiDPI, illustrative demo.
Metal renderer used by the demo, validated by offscreen + on-screen readback. Public API docs, quickstart, one-command dev/test/publish,
own license + notices, regression/layout/event/render tests, smoke launch of the .app with exit/input evidence, benchmarks (clean vs warm
edit-to-visible, release .app size, startup, idle memory, scroll/redraw workload) with units, endpoints and recorded interference.
