# Dogfooding: the Inbox app

[examples/Inbox](../../examples/Inbox) is a mail-style app built the way an app author would build one, with Gpx.Kit
components and public APIs only. It exists to be profiled (`GPX_TRACE_LONG_FRAMES=1`, see [Frame performance](../PERFORMANCE.md))
and to drive the stutter guards:

- 5,000 generated messages in a virtualized `Ui.List` whose rows differ in kind and height: day headers, one-line
  messages and messages with a wrapped preview of up to three lines; avatars, unread dots, star and attachment icons,
  label badges;
- a detail pane with a large avatar, labels, the body, a photo and icon buttons with tooltips;
- PNG avatars and photos and SVG icons embedded in the assembly and served through an `IAssetSource`;
- a filter field, a sort menu, a filters popover with switches, a dark theme switch;
- a compose dialog, a delete confirmation, a context menu on the list, a toast;
- keyboard selection (Up/Down or j/k, Ctrl+F, Ctrl+N).

[InboxLinux](../../examples/InboxLinux) and [InboxWin](../../examples/InboxWin) are the hosts.
[InboxUiTests](../../examples/InboxUiTests) drives every flow headless through `Gpx.Testing`. Headless has no SVG renderer,
so the harness gives the platform a stand-in rasterizer (as Gpx's own image tests do).

## Fixed in Gpx

| # | Friction | Fix | Test |
| --- | --- | --- | --- |
| I1 | `Kit.ContextMenu` wraps its content in an area sized to the content, with no way to make it fill a parent. A virtualized list inside it has no height of its own, so the list drew no rows at all. | `ContextMenu.Fill()`, the Kit convention of `ListBox.Fill` and `TextArea.Fill`: the area grows in a flex column and is itself a flex column. | Gpx.Kit.Tests `menu/a filled context menu area gives a virtualized list…`; every InboxUiTests list test |

## Deferred

| # | Friction | Why deferred |
| --- | --- | --- |
| I2 | Gpx has no asset source over embedded resources (GPUI apps use `rust-embed` with `AssetSource`). The app has a 25-line `IAssetSource` over `GetManifestResourceStream`, and it has to normalize the resource names because MSBuild writes `%(RecursiveDir)` with the build machine's separator. | The app code is short and uses only the BCL; a Gpx type would add public API for a convention (logical names) each app already controls in its project file. |
