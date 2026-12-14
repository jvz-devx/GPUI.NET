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

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net10.0` (compatible with .NET 10 and .NET 11+). Trimming and Native AOT compatible. Full guide: `docs/TESTING.md`; package matrix and per-RID claims:
`docs/PACKAGING.md` in the source tree.
