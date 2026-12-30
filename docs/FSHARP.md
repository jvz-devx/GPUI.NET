# Using Gpx from F#

Gpx is a C# library, and F# code calls it directly. The `Gpx.FSharp` package adds three methods, for the calls where F# cannot
work out the types on its own. Everything else on this page is the normal Gpx API, so the [API guide](API-GUIDE.md) and the
other C# guides apply to F# too.

F# support is a preview. The [limits](#limits) say what is missing and what was not tested.

## Create an app

The F# template and `Gpx.FSharp` need `0.1.0-preview.4` or later:

```sh
dotnet new install Gpx.Templates@0.1.0-preview.4
dotnet new gpx-app -lang "F#" -n Hello
cd Hello
dotnet test                       # 3 headless UI tests, no window or GPU needed
dotnet run --project Hello        # opens the window
```

You need the same SDK and system libraries as for the
[C# template](GETTING-STARTED.md#create-an-app-from-the-template). To add Gpx to an existing F# app, reference
`Gpx.Desktop`, `Gpx.Kit` and `Gpx.FSharp` at the same version.

Hot reload does not support F#. To restart the app when you save a file, run this from the solution folder:

```sh
dotnet watch --non-interactive --project Hello
```

It closes the app, builds it and starts it again, so the app loses its state. If the build fails, it waits for your next save.
Without `--non-interactive` it asks before each restart. The old app keeps running until you answer. Its advice to set
`StartupHookSupport` does not turn hot reload on for F#.

The F# blocks below are complete files of one app. Add each file to the `.fsproj` above the files that use it.
[More samples](../tests/Gpx.FSharp.Tests/Samples) cover menus, dialogs and themes.

## A counter

A view is a class that implements `IRender`. It keeps its state in properties.

```fsharp
module Hello.Counter

open Gpx
open Gpx.ComponentKit
open Gpx.FSharp

type Counter() =
    member val Count = 0 with get, set

    interface IRender<Counter> with
        member this.Render(_, cx) =
            let add =
                Kit.Button("Add one").OnClick(cx.Listen(fun self _ _ cx ->
                    self.Count <- self.Count + 1
                    cx.Notify()))

            Kit.Root(
                Ui.Div().SizeFull().Flex().FlexCol().ItemsCenter().JustifyCenter().Gap4()
                    .Child($"Count: {string this.Count}")
                    .Child(add)
            )
```

The last file opens the window. `STAThread` is needed for drag and drop on Windows.

```fsharp
module Hello.Program

open System
open Gpx
open Gpx.Desktop
open Hello.Counter

[<EntryPoint; STAThread>]
let main _ =
    DesktopApp.Run(fun app ->
        app.OpenWindow(
            WindowOptions(Title = "Hello", Bounds = Bounds(200f, 200f, 480f, 320f)),
            fun _ app -> app.New(fun () -> Counter())
        )
        |> ignore

        app.Activate true)

    0
```

## State and listeners

`cx.Listen` wraps a callback for methods such as `OnClick`, `OnAction` and `OnChange`. The callback gets the view's current
state, the event, the window and the view's context. Change the state, then call `cx.Notify()` to render again.

- Name the event type when you use a member of the event: `cx.Listen<ClickEvent>(fun self e _ _ -> self.Clicked e.ClickCount)`.
- Use `member val ... with get, set` for state. A `let mutable` field is not reachable through `self`.
- The callback is synchronous. For async work, call [`cx.Spawn`](#async-work-with-tasks) inside it.

`cx.Listen` does the same as the C# `cx.Listener`. F# cannot infer the lambda for `cx.Listener`, because it has a second
overload that rejects async callbacks. The compiler then reports FS0072 together with FS0101, "This callback must be
synchronous". Other methods with such an overload, for example `app.OnAction`, need a type on the parameter whose members you
use: `app.OnAction<Quit>(fun _ (app: App) -> app.Quit())`.

## Entities

An entity holds state that several views can share. This store emits one union as its event type. The view observes the store,
listens to a text field and shows one row per item.

```fsharp
module Hello.Todo

open Gpx
open Gpx.ComponentKit
open Gpx.Components
open Gpx.FSharp

type TodoEvent =
    | Added of title: string
    | Cleared

type TodoStore() =
    member val Items: string list = [] with get, set

    member this.Add(title: string, cx: Context<TodoStore>) =
        this.Items <- this.Items @ [ title ]
        cx.Emit(Added title)
        cx.Notify()

    member this.Clear(cx: Context<TodoStore>) =
        this.Items <- []
        cx.Emit Cleared
        cx.Notify()

    interface IEventEmitter<TodoEvent>

type TodoView(store: Entity<TodoStore>, cx: Context<TodoView>) =
    let input = TextInput.New(cx, placeholder = "What needs doing?")

    do
        cx.Observe(store, fun _ _ cx -> cx.Notify()).Detach()

        cx.Subscribe<TodoStore, TodoEvent>(store, fun self _ event _ ->
            self.Status <-
                match event with
                | Added title -> $"Added {title}"
                | Cleared -> "Cleared")
            .Detach()

        cx.SubscribeTo<TextInputSubmitted, _>(input, fun _ input e cx ->
            store.Update(cx, fun store cx -> store.Add(e.Text, cx))
            input.Update(cx, fun input cx -> input.SetText("", cx)))
            .Detach()

    member val Status = "" with get, set

    interface IRender<TodoView> with
        member this.Render(_, cx) =
            let clear =
                Kit.Button("Clear").OnClick(cx.Listen(fun _ _ _ cx -> store.Update(cx, fun store cx -> store.Clear cx)))

            Ui.Div().Flex().FlexCol().Gap2().P4()
                .Child(Kit.TextField(input).AriaLabel "New item")
                .Children(store.Read(cx).Items |> List.map (fun title -> Ui.Div().P2().Child(title)))
                .Child(clear)
                .Child(this.Status)
```

- Create the store with `app.New(fun () -> TodoStore())` and pass it to each view that needs it.
- `cx.Subscribe` is enough when the entity has one event type. `TextInput` has two, so it needs `cx.SubscribeTo` from
  `Gpx.FSharp`. Name the event and leave the entity type as `_`.
- `cx.SubscribeIn` and `app.Subscribe` have no such helper. For an entity with two event types, pass the lambda as an `Action`
  with all types written out:
  `app.Subscribe<_, TextInputChanged>(input, Action<Entity<TextInput>, TextInputChanged, App>(fun _ e _ -> ...))`.
- `Children` with a list of one element type is the third `Gpx.FSharp` method. In a list with different element types, write
  `:> IIntoElement` after the first item.
- An app that uses text fields calls `TextInputActions.EnsureBindings app` once at startup, for keys such as Enter and
  Backspace.

## Async work with tasks

`cx.Spawn` runs an F# `task` on the UI thread. `BackgroundExecutor.Run` moves slow work to another thread. After an await, use
`TryUpdate` to change the view. It does nothing if the view is gone. Do not return a task from `Update` or `Read`: it compiles,
but [Gpx does not wait for it](#limits).

```fsharp
module Hello.WordCount

open System
open Gpx
open Gpx.ComponentKit
open Gpx.FSharp

type WordCount(text: string) =
    member val Words: int option = None with get, set

    member _.Start(cx: Context<WordCount>) =
        cx.Spawn(fun weak app ->
            task {
                let! words =
                    app.BackgroundExecutor.Run(fun () -> text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length)

                weak.TryUpdate(app, fun self cx ->
                    self.Words <- Some words
                    cx.Notify())
                |> ignore
            })

    interface IRender<WordCount> with
        member this.Render(_, cx) =
            let label =
                match this.Words with
                | Some words -> $"{string words} words"
                | None -> "Not counted"

            Ui.Div().P4()
                .Child(label)
                .Child(Kit.Button("Count").OnClick(cx.Listen(fun self _ _ cx -> self.Start cx |> ignore)))
```

## Actions and shortcuts

An action is a type that implements `IAction`. A union can hold all actions of a view, as long as no case carries data.

```fsharp
module Hello.Zoom

open Gpx
open Gpx.FSharp

type ZoomAction =
    | ZoomIn
    | ZoomOut
    | ResetZoom

    interface IAction

let bindKeys (app: App) =
    app.BindKeys
        [ KeyBinding("up", ZoomIn, "Zoom")
          KeyBinding("down", ZoomOut, "Zoom")
          KeyBinding("secondary-0", ResetZoom, "Zoom") ]

type Zoom(window: Window, cx: Context<Zoom>) =
    let focus = cx.FocusHandle()
    do window.Focus focus

    member val Percent = 100 with get, set

    interface IRender<Zoom> with
        member this.Render(_, cx) =
            Ui.Div().Id("zoom").KeyContext("Zoom").TrackFocus(focus)
                .OnAction(cx.Listen<ZoomAction>(fun self action _ cx ->
                    self.Percent <-
                        match action with
                        | ZoomIn -> self.Percent + 10
                        | ZoomOut -> self.Percent - 10
                        | ResetZoom -> 100

                    cx.Notify()))
                .Child($"{string this.Percent}%%")
```

Call `bindKeys app` before you open the window. `secondary` is Command on macOS and Ctrl elsewhere.

Gpx finds the handler by the exact runtime type of the action. When one case carries data, F# gives the cases their own types
and `OnAction<ZoomAction>` receives none of them. There is no error. Use a separate type for an action with data.

## Headless tests

[Gpx.Testing](TESTING.md) runs a view without a window. This file goes in the xUnit project that the template creates.

```fsharp
module Hello.Tests.ViewTests

open Gpx
open Gpx.Components
open Gpx.Testing
open Xunit
open Hello.Counter
open Hello.Todo

[<Fact>]
let ``the button adds one`` () =
    let ui, view = UiSession.OpenHeadless<Counter>(fun _ _ -> Counter())
    use ui = ui
    ui.GetByRole(AccessibilityRole.Button, TextMatch.Exact "Add one").Click()
    ui.Expect(ui.GetByText "Count: 1").ToBeVisible()
    Assert.Equal(1, view.Read(ui.App).Count)

[<Fact>]
let ``enter adds an item and clears the field`` () =
    let ui, _ =
        UiSession.OpenHeadless<TodoView>(
            (fun _ cx -> TodoView(cx.New(fun () -> TodoStore()), cx)),
            setup = fun app -> TextInputActions.EnsureBindings app
        )

    use ui = ui
    let field = ui.GetByLabel "New item"
    field.Fill "milk"
    field.Press "enter"
    ui.Expect(ui.GetByText "Added milk").ToBeVisible()
    ui.Expect(field).ToHaveValue ""
```

`GetByRole` needs `TextMatch.Exact "Add one"` for the name. F# does not convert a plain string there.

## Native AOT

Publish on the system you target, as in the
[C# guide](GETTING-STARTED.md#publish-one-native-executable):

```sh
dotnet publish Hello -r osx-arm64      # or win-x64, linux-x64
```

F# records, unions and `printf` use reflection in FSharp.Core, which gives trim and AOT warnings. Two rules avoid them:

- Add this property to the app's `.fsproj`. The template already has it.

  ```xml
  <OtherFlags>$(OtherFlags) --reflectionfree</OtherFlags>
  ```

  It makes `%A` a compile error. With the .NET 10 SDK it also leaves out the generated `ToString` of records and unions, so you
  get the type name. The .NET 11 SDK generates one that needs no reflection. Do not show that text to users.
- Put only strings in interpolation holes: `$"Count: {string count}"`. Other types give trim and AOT warnings with the .NET 10
  SDK. Avoid `printf`, `sprintf` and `failwithf`. In a test app they compiled and then failed at run time under Native AOT, so
  the message of `failwithf` was lost. Write `failwith $"Bad count: {string count}"` instead.

## Limits

- F# support is a preview. The three `Gpx.FSharp` methods can still change before 1.0, like the rest of Gpx.
- The [Gpx analyzers](ANALYZERS.md) are Roslyn analyzers and do not run on F# code. You get none of the `GPX` rules, for example
  GPX2001 for a missing `Notify`.
- That includes GPX0001, the async callback rule. The F# compiler rejects a task from `cx.Listen`, `OnClick` and other
  callbacks that return nothing. It does not report a task that you start in a callback and pass to `ignore`.
- `Update` and `Read` return what their callback returns, so in F# they accept a task. In C#, `Update` rejects an async
  lambda. Gpx does not wait for the task: the code after its first await runs outside the update, can run on another thread, and
  its errors go unseen. Use [`cx.Spawn` and `TryUpdate`](#async-work-with-tasks).
- F# was tested on Windows x64, macOS arm64 and Linux x64, headless and in a window, under JIT and Native AOT. Windows was covered
  by CI only. The Linux windows ran under Xvfb without a GPU, so Wayland and Linux GPU rendering were not tested.
- F# has no [hot reload](#create-an-app). `gx preview`, F# Interactive and editor tooling were not tested with F#.
