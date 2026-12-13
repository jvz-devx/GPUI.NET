# Verification

Reference `Gpx.Testing` only from tests. This console check uses [Tally](views.md). In the template, put the body
in a new xUnit fact and import the view's namespace.

```csharp
using Gpx;
using Gpx.Testing;

using var ui = UiSession.OpenHeadless<Tally>((w, c) => new Tally(w, c), out _, setup: Tally.Bind);
ui.Keyboard.Press("up");
ui.GetByRole(AccessibilityRole.Button, "Count: 1").Click();
ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Count: 2")).ToBeVisible();
```

For custom controls, set a stable `.Id(...)`, the right `.Role(...)` and a meaningful `.AriaLabel(...)`. Expose
state such as `.AriaSelected(...)` and implement keyboard activation. A role alone doesn't make a div interactive.
`GetByTestId` reads `.AccessibilityId(...)`, not the element ID.

Locators resolve again on each action. Names match exactly. Scope ambiguous locators inside a named container.
Check the result by role and name, not just model state. To catch missing notifications, also test the rendered
output under normal view reuse: locator diagnostics can force a redraw. For a changing label, retain its
`StyledText` in the view and check `Layout.Text` after input in a headless `TestAppContext` without diagnostics.

## Find a slow frame

Set `GPX_TRACE_LONG_FRAMES=1` for the display budget or a millisecond value like `8.3`. Reproduce the interaction
and inspect `GPX_LONG_FRAME` on stderr. Start with `slowest`: look for blocking handlers in App, excess view work
in Render, unbounded lists in Layout or Prepaint, and repeated uploads in Atlas. These are UI thread timings,
not GPU execution time.

For a repeatable guard, warm up, enable `window.Diagnostics.ProfileFrames`, then drive fixed input steps via
`TestAppContext`. Inspect `LastProfile` for each frame. If a step draws multiple frames, set `LongFrameBudget`
to `TimeSpan.Zero` and read `LongFrames` after each step. It retains only 32 entries, so check frame numbers for gaps.
Keep the inspector and locator diagnostics off during measurement. Bound work such as `LayoutVisits`,
`ViewsRendered` and `AtlasTiles` from the measured baseline. Confirm the guard fails when the extra work returns.
Check pipeline creation on a real GPU, since headless profiles always report zero.
