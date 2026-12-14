# Gpx.Kit

Starter component kit for Gpx (namespace `Gpx.ComponentKit`): behaviour primitives (focus scope, overlays, dismiss) and styled components: Button, TextField, Checkbox, Switch, Select, Tabs, DropdownMenu, ContextMenu, Popover, Tooltip, Toast, Dialog, CommandPalette, Tree and a virtualized DataGrid.

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net10.0` (compatible with .NET 10 and .NET 11+). Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

```csharp
using Gpx.ComponentKit;
// inside a view's Render:
return Kit.Root(Ui.Div().Flex().Gap(8)
    .Child(Kit.Button("Save").OnClick((_, w, _) => { /* ... */ }))
    .Child(Kit.Switch("notify", on).Label("Notifications")));
```
