# Gpx.Testing

Development/test-only UI testing for Gpx apps: semantic locators over the accessibility tree (`GetByRole`, `GetByLabel`,
`GetByTestId`, ...), actions (`Click`, `Fill`, keyboard), assertions that retry on the virtual clock (`Expect(...).ToBeVisible()`,
`ToHaveText`, `ToBeChecked`, ...) and replay artifacts on failure (off until `UiTestOptions.ArtifactsDirectory` is set). Runner-agnostic: use it from xUnit, NUnit, MSTest or a plain console
program. Headless by default (Gpx.Platform.Headless): no window, no GPU, deterministic.

**Reference it from test projects only, never from the app you ship.** It depends on `Gpx` and `Gpx.Platform.Headless` only.

```csharp
using var ui = UiSession.OpenHeadless<MyView>((w, c) => new MyView(w, c), out var view, new UiTestOptions { TestName = "smoke" });
ui.GetByRole(AccessibilityRole.Button, "Increment").Click();
ui.Expect(ui.GetByTestId("count")).ToHaveText("1");
```

Only elements with both `.Id(...)` and `.Role(...)` are in the accessibility tree; `.AccessibilityId("...")` is the test id.

**Status:** local prerelease (`-local` version) built from the GPUI.NET source tree. It is not published and not a 1.0. No licence has
been chosen for GPUI.NET yet, so this package carries no licence grant.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full guide: `docs/TESTING.md`; package matrix and per-RID claims:
`docs/PACKAGING.md` in the source tree.
