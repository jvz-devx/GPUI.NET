# Reactive state

[`State<T>`](../API-GUIDE.md#simple-state) is opt-in. Keep a cell on a view or shared model, read
`.Value` while drawing and assign it from a handler. A derived property is an ordinary C# getter.
No reflection or generated code is required. A future `[Reactive]` generator could emit forwarding
properties without changing the runtime.

## What changes a frame

A read records the cell's version in the current render capture and adds its token to the window's
pending dependencies. A successful frame replaces the previous set. A failed draw discards pending
reads. A paint-only frame keeps layout reads. Reusing a view, component or list row checks recorded
versions and retains the reads. Debug reuse sampling compares only otherwise valid recordings.

A write compares with `EqualityComparer<T>.Default`. A changed value increments the version and
requests a frame in each reading window. The scheduler coalesces requests. The inspector reports
`StateChanged` with the optional name and reading view ID when available. It never logs the value.
The owner entity's revision doesn't change and `Observe` callbacks don't run. Keep `Notify()` for
plain mutable data or observer delivery, and `Emit` for typed events.

## Ownership and cost

Create and access cells on the UI thread. The first draw binds a cell to one application. A write
during drawing throws before changing the value. In a `Spawn` continuation, use `weak.TryUpdate`
on the UI thread. Windows keep version tokens without references to the cells or their values.
Cells hold a weak app reference, not a list of views. Closing a window drops its dependencies.

Each cell has a separate version token. A capture allocates a dictionary on its first state read.
A changed write checks one set per open window. For collections, replace the snapshot as
[Inbox](../../examples/Inbox/InboxView.cs) does for filtered rows. Copying an array costs O(n)
time and space. For frequent edits, mutate in place and notify the entity as
[Notes](../../examples/Notes/NotesStore.cs) does. There is no observable collection API.

[Core tests](../../tests/Gpx.Core.Tests/ReactiveStateTests.cs) cover the redraw and lifetime rules.
