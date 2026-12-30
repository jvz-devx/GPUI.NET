/// The sample views, driven through Gpx.Testing as an app's own tests would.
module Gpx.FSharp.Tests.SampleTests

open Gpx
open Gpx.Components
open Gpx.Headless
open Gpx.Testing
open Gpx.Styling
open Gpx.FSharp.Tests.Samples.Counter
open Gpx.FSharp.Tests.Samples.Projects
open Gpx.FSharp.Tests.Samples.ThemeSwitch
open Gpx.FSharp.Tests.Samples.Todo
open Gpx.FSharp.Tests.Samples.WordCount

// F# does not apply TextMatch's implicit conversion to the optional name parameter, so names are spelled with TextMatch.Exact.
let private button (ui: UiSession) name = ui.GetByRole(AccessibilityRole.Button, TextMatch.Exact name)

let private counter (t: TestRegistry) =
    t.Test("buttons change the count and the label follows", fun () ->
        let ui, view = UiSession.OpenHeadless<Counter>(fun window cx -> Counter(window, cx))
        use ui = ui
        (button ui "+").Click()
        (button ui "+").Click()
        (button ui "-").Click()
        ui.Expect(ui.GetByRole(AccessibilityRole.StaticText).First()).ToHaveText "Count: 1"
        Assert.Equal(1, view.Read(ui.App).Count))

    t.Test("key bindings dispatch the cases of one action union", fun () ->
        let ui, view = UiSession.OpenHeadless<Counter>((fun window cx -> Counter(window, cx)), setup = bindKeys)
        use ui = ui
        ui.Keyboard.Press "up up down up"
        Assert.Equal(2, view.Read(ui.App).Count)
        ui.Keyboard.Press "secondary-0"
        Assert.Equal(0, view.Read(ui.App).Count))

let private todo (t: TestRegistry) =
    t.Test("the model notifies observers and emits a union to subscribers", fun () ->
        use test = TestAppContext.New()
        let store = test.New(fun () -> TodoStore())
        let log = test.New<TodoLog>(fun cx -> TodoLog(store, cx))
        let mutable notified = 0
        test.App.Observe(store, fun _ _ -> notified <- notified + 1).Detach()
        test.Update(fun app -> store.Update(app, fun store cx -> store.Add("write docs", cx)))
        test.Update(fun app -> store.Update(app, fun store cx -> store.Add("  ", cx)))
        test.Update(fun app -> store.Update(app, fun store cx -> store.Toggle(1, cx)))
        Assert.SequenceEqual([ "toggled 1"; "added write docs" ], test.Read(log).Lines)
        Assert.Equal(2, notified))

    t.Test("typing, enter, the button and a row's checkbox update the shared model", fun () ->
        let mutable store = Unchecked.defaultof<Entity<TodoStore>>

        let ui, _ =
            UiSession.OpenHeadless<TodoView>(
                (fun _ cx -> TodoView(store, cx)),
                setup =
                    fun app ->
                        TextInputActions.EnsureBindings app
                        store <- app.New(fun () -> TodoStore())
            )

        use ui = ui
        let field = ui.GetByLabel "New item"
        field.Fill "milk"
        field.Press "enter"
        field.Fill "bread"
        (button ui "Add").Click()
        ui.Expect(field).ToHaveValue ""
        ui.Expect(ui.GetByRole AccessibilityRole.CheckBox).ToHaveCount 2
        ui.GetByRole(AccessibilityRole.CheckBox, TextMatch.Exact "bread").Click()
        ui.Expect(ui.GetByText "1 left").ToBeVisible()

        Assert.SequenceEqual(
            [ "milk", false; "bread", true ],
            store.Read(ui.App).Items |> List.map (fun item -> item.Title, item.Done)
        ))

let private projects (t: TestRegistry) =
    t.Test("a menu item opens a dialog; cancel keeps the project and delete removes it", fun () ->
        let ui, view = UiSession.OpenHeadless<ProjectsView>(fun _ _ -> ProjectsView())
        use ui = ui
        let dialog = ui.GetByRole(AccessibilityRole.Dialog, TextMatch.Exact "Delete Alpha?")

        let ask () =
            (button ui "Projects").Click()
            ui.GetByRole(AccessibilityRole.MenuItem, TextMatch.Exact "Delete Alpha").Click()
            ui.Expect(dialog).ToBeVisible()

        ask ()
        (button ui "Cancel").Click()
        ui.Expect(dialog).ToBeHidden()
        Assert.SequenceEqual([ "Alpha"; "Beta" ], view.Read(ui.App).Projects)
        ask ()
        (button ui "Delete").Click()
        ui.Expect(dialog).ToBeHidden()
        Assert.SequenceEqual([ "Beta" ], view.Read(ui.App).Projects))

let private theme (t: TestRegistry) =
    t.Test("the switch sets the app theme and ObserveTheme reports it", fun () ->
        let ui, _ = UiSession.OpenHeadless<ThemeView>(fun _ _ -> ThemeView())
        use ui = ui
        let mutable names: string list = []
        ui.App.ObserveTheme(fun theme _ -> names <- names @ [ theme.Name ]).Detach()
        let dark = ui.GetByRole(AccessibilityRole.Switch, TextMatch.Exact "Dark theme")
        dark.Click()
        ui.Expect(dark).ToBeChecked()
        dark.Click()
        ui.Expect(dark).Not.ToBeChecked()
        Assert.SequenceEqual([ Theme.Dark.Name; Theme.Light.Name ], names))

let private wordCount (t: TestRegistry) =
    t.Test("cx.Spawn runs an F# task and resumes on the UI thread", fun () ->
        use test = TestAppContext.New(seed = 7)
        let count = test.New(fun () -> WordCount "one two  three")
        let applied = count.Update(test.App, fun count cx -> count.Start cx)
        Assert.False(applied.IsCompleted)
        test.RunUntilParked()
        Assert.True applied.Result
        Assert.Equal(Some 3, test.Read(count).Words))

let register (t: TestRegistry) =
    t.Group("counter", counter)
    t.Group("todo", todo)
    t.Group("projects", projects)
    t.Group("theme", theme)
    t.Group("word count", wordCount)
