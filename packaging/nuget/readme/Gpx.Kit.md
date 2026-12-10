# Gpx.Kit

Starter component kit for Gpx (namespace `Gpx.ComponentKit`): behaviour primitives (focus scope, overlays, dismiss) and styled components: Button, TextField, Checkbox, Switch, Select, Tabs, DropdownMenu, ContextMenu, Popover, Tooltip, Toast, Dialog, CommandPalette, Tree and a virtualized DataGrid.

**Status:** pre-1.0. Versions ending in `-local` are local test builds that were never published; `-preview.N` and `-rc.N` versions are public prereleases. The API can change between 0.x releases (`docs/VERSIONING.md` in the source tree).

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

```csharp
using Gpx.ComponentKit;
// inside a view's Render:
return Kit.Root(Ui.Div().Flex().Gap(8)
    .Child(Kit.Button("Save").OnClick((_, w, _) => { /* ... */ }))
    .Child(Kit.Switch("notify", on).Label("Notifications")));
```
