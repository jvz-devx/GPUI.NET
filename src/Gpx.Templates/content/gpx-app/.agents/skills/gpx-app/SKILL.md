---
name: gpx-app
description: Build, debug and test C# desktop applications with Gpx (GPUI.NET). Use for gpx-app projects, IRender views, stale UI, Kit controls, virtual lists, keyboard input, Gpx.Testing, frame profiling and Native AOT. For apps using Gpx, not framework development.
---

# Build a Gpx app

Start with the app's project files, window launcher, nearest view and its tests. Match the installed package version.
In a generated solution, start at `GpxApp/Program.cs`, `GpxApp/MainView.cs` and `GpxApp.Tests/MainViewTests.cs`.

Keep simple values in `State<T>` fields on a view or shared entity. Read `.Value` in `Render` and assign it
in a synchronous handler. Use `cx.Notify()` for plain fields, in-place changes or entity observers.

Read just the reference you need:

- [Setup and publishing](references/setup.md): create a solution, run it and publish for one OS.
- [State](references/state.md): model updates, observations, typed events, async work and missing notifications.
- [Views and input](references/views.md): Kit, theme, layout, lists, DataGrid, stable IDs, actions and focus.
- [Verification](references/verification.md): accessible names, headless tests, frame profiles and stutter guards.

Run `dotnet build -warnaserror` and `dotnet test` from the generated solution. For a UI change, test the user action
and the visible result. A changed field alone doesn't prove the view redrew.
