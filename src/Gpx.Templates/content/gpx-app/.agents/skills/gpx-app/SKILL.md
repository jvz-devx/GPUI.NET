---
name: gpx-app
description: Build, debug and test C# desktop applications with Gpx (GPUI.NET). Use for gpx-app projects, IRender views, stale UI, Kit controls, virtual lists, keyboard input, Gpx.Testing, frame profiling and Native AOT. For apps using Gpx, not framework development.
---

# Build a Gpx app

Start with the app's project files, window launcher, nearest view and its tests. Match the installed package version.
In a generated solution, start at `GpxApp/Program.cs`, `GpxApp/MainView.cs` and `GpxApp.Tests/MainViewTests.cs`.

Keep state in a view or shared entity. Build the element tree in `Render`. Change state in a synchronous handler and
notify the entity whose state changed. If the screen updates only when resized, check that path first.

Read just the reference you need:

- [Setup and publishing](references/setup.md): create a solution, run it and publish for one OS.
- [State](references/state.md): model updates, observations, typed events, async work and missing notifications.
- [Views and input](references/views.md): Kit, theme, layout, lists, DataGrid, stable IDs, actions and focus.
- [Verification](references/verification.md): accessible names, headless tests, frame profiles and stutter guards.

Run `dotnet build -warnaserror` and `dotnet test` from the generated solution. For a UI change, test the user action
and the visible result. A changed field alone doesn't prove the view redrew.
