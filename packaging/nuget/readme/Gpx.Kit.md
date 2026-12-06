# Gpx.Kit

Starter component kit for Gpx (namespace `Gpx.ComponentKit`): behaviour primitives (focus scope, overlays, dismiss) and styled components: Button, TextField, Checkbox, Switch, Select, Tabs, DropdownMenu, ContextMenu, Popover, Tooltip, Toast, Dialog, CommandPalette, Tree and a virtualized DataGrid.

**Status:** local prerelease (`-local` version) built from the GPUI.NET source tree. It is not published and not a 1.0. No licence has been chosen for GPUI.NET yet, so this package carries no licence grant.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

```csharp
using Gpx.ComponentKit;
// inside a view's Render:
return Kit.Root(Ui.Div().Flex().Gap(8)
    .Child(Kit.Button("Save").OnClick((_, w, _) => { /* ... */ }))
    .Child(Kit.Switch("notify", on).Label("Notifications")));
```
