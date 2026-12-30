---
name: gpx-app
description: Build, debug and test F# desktop applications with Gpx (GPUI.NET). Use for F# gpx-app projects, IRender views, Kit controls, cx.Listen, FS0072 or FS0101 errors on callbacks, actions, Gpx.Testing and Native AOT. For apps using Gpx, not framework development.
---

# Build a Gpx app in F#

Start at `GpxApp/Program.fs`, `GpxApp/MainView.fs` and `GpxApp.Tests/MainViewTests.fs`. A new file needs a `<Compile>` line in
the project file, above the files that use it.

This view has a shortcut, a button and a text field:

```fsharp
module GpxAppNamespace.Notes

open Gpx
open Gpx.ComponentKit
open Gpx.Components
open Gpx.FSharp

type NotesAction =
    | Clear
    interface IAction

type Notes(cx: Context<Notes>) =
    let input = TextInput.New(cx, placeholder = "New note")

    do
        cx.SubscribeTo<TextInputSubmitted, _>(input, fun self input e cx ->
            self.Items <- self.Items @ [ e.Text ]
            input.Update(cx, fun input cx -> input.SetText("", cx))
            cx.Notify()).Detach()

    member val Items: string list = [] with get, set

    member this.Clear(cx: Context<Notes>) =
        this.Items <- []
        cx.Notify()

    interface IRender<Notes> with
        member this.Render(_, cx) =
            Kit.Root(
                Ui.Div().Id("notes").KeyContext("Notes").Flex().FlexCol().Gap2().P4()
                    .OnAction(cx.Listen<NotesAction>(fun self _ _ cx -> self.Clear cx))
                    .Child(Kit.TextField(input).AriaLabel "New note")
                    .Children(this.Items |> List.map (fun item -> Ui.Div().Child(item)))
                    .Child(Kit.Button("Clear").OnClick(cx.Listen(fun self _ _ cx -> self.Clear cx)))
            )

// Call once at startup, before the window opens.
let bindKeys (app: App) =
    TextInputActions.EnsureBindings app
    app.BindKeys [ KeyBinding("secondary-k", Clear, "Notes") ]
```

- Wrap callbacks in `cx.Listen`, not `cx.Listener`. FS0072 with FS0101 means F# could not infer a callback: use `cx.Listen`, or
  annotate the parameter whose members you use, as in `app.OnAction<Quit>(fun _ (app: App) -> app.Quit())`.
- Name the event type when the body uses the event: `cx.Listen<ClickEvent>(fun self e _ cx -> ...)`.
- Hold state in `member val ... with get, set`. Call `cx.Notify()` after a change, never inside `Render`.
- Callbacks are synchronous. For async work, use `cx.Spawn(fun weak app -> task { ... })` and change the view with
  `weak.TryUpdate` after an await. Never return a task from `Update` or `Read`: it compiles, but nothing waits for it, so changes
  after the first await run outside the update and errors are lost.
- No case of an action union may carry data. If one does, none of the cases reach `OnAction`, and there is no error. Give an
  action with data its own type.
- For Native AOT, put only strings in interpolation holes and avoid `printf`, `sprintf`, `failwithf` and `%A`. For an error,
  write `failwith $"Bad count: {string count}"`. Trim and AOT warnings for F# code show up in `dotnet publish` only.
- The Gpx analyzers check C# only. No rule warns about a missing `cx.Notify()` here.
- F# has no hot reload. `dotnet watch --non-interactive --project GpxApp` rebuilds and restarts the app on save, and its state is
  lost. Without `--non-interactive` it stops at a question.
- In tests, pass `TextMatch.Exact "Add"` as the name in `GetByRole`. `GetByLabel` and `GetByText` take a plain string.

Run `dotnet build -warnaserror` and `dotnet test` from the solution folder. For a UI change, test the user action and the
visible result. A changed field alone does not prove the view redrew.

More: https://github.com/jvz-devx/GPUI.NET/blob/main/docs/FSHARP.md
