# Public API review records

Each entry identifies the Git tree of the complete `api/` directory, the reviewer and the consumer impact.
The initial entry pins the existing contracts. It does not declare 1.0 readiness.

- 033c9cbf88dd1715de1b0700972286a554d69af1 initial : Existing API at 4d8a7a8a, unchanged when architecture checks were introduced.
- c9352fd11d31498d5c7e0790270c167ba938b25c R15-NOTES : Additive. Gpx.Kit TextField.AriaLabel(string) names a text field that has no visible label (a search box); it overrides Label as the accessible name. No migration.
- ea63ed8b403c379677470a48e0c4986ebf3113ca R15-NOTES : Additive. Gpx Window.RequestAutoscroll(Bounds) asks the nearest scrolling ancestor to show a rectangle (GPUI request_autoscroll); TextInput uses it so the caret stays in view while typing in a scrolled editor. No migration.
- b9928f54cfd2347ab4f3a1a2087c438b14f433ab R15-NOTES : Additive. Gpx.Kit ListBoxState<TKey>.ScrollToRevealItem(TKey) scrolls the least distance that shows an item by key at the next render (GPUI scroll_to_reveal_item), so code that selects an item can show it without finding its index. No migration.
- 7ead795ff67e6bd6bf5b4a0885924743e59a8ebb R15-NOTES : Additive. Gpx.Components TextInput.NewMultiLine(App, string, string) creates a multi-line input whose initial text keeps its line breaks; TextInput.New is single-line and flattens them before MultiLine can be set. No migration.
- a41ccac5a73f7ef02bc0b975744b23c9abaf4118 R15-NOTES : Additive. Gpx.Kit TextArea (Kit.TextArea(Entity<TextInput>)) is a labeled, scrolling multi-line text box with TextField's settings and theme, a focus ring, Height/Fill, SoftWrap, TextSize and TrackScroll. No migration.
- 94bb2cbede425d7527d2b6955b71fc2c43c0cef6 R15-PERF : Additive. Gpx Window.RequestAnimationPaint() asks for a paint-only frame from paint, for an animation drawn there (a busy bar); only views whose paint asked paint again and the rest replay, where RefreshPaint makes every view paint. Kit ProgressBar uses it. No migration.
- e9bb9fd61cb115a1cb1bac48f0af59acc85d20d2 R16-LONGFRAME : Additive. Gpx WindowDiagnostics.ProfileFrames, LongFrameBudget, LastProfile and LongFrames record where each frame's UI-thread time went (FrameProfile: time per FrameProfilePhase, GC pause, allocated bytes, work counters) and keep frames over budget; GPX_TRACE_LONG_FRAMES turns it on for every window and logs GPX_LONG_FRAME lines. No migration.
- 15b26a30ef35f38efffe437db8eb63c6d727b059 R16-SAMPLE : Additive. Gpx.Kit ContextMenu.Fill(bool) makes the menu's right-click area take its parent's remaining height (flex-1, min-height 0, a flex column), so a virtualized list wrapped in one context menu gets the space to show its rows. No migration.
