/// cx.Listen, cx.SubscribeTo and Children, each checked against what the plain Gpx call promises.
module Gpx.FSharp.Tests.HelperTests

open System
open System.Runtime.CompilerServices
open Gpx
open Gpx.ComponentKit
open Gpx.Components
open Gpx.FSharp
open Gpx.Headless
open Gpx.Testing

/// Records what its listeners saw. Each listener gets its event type from the method it is passed to.
type Recorder() =
    let toggled (self: Recorder) (isOn: bool) (_: Window) (_: Context<Recorder>) = self.Note $"switch {string isOn}"

    member val Seen: string list = [] with get, set
    member this.Note text = this.Seen <- this.Seen @ [ text ]

    interface IRender<Recorder> with
        member _.Render(_, cx) =
            Ui.Div()
                .Child(
                    Ui.Div().Id("div").Role(AccessibilityRole.Button).AriaLabel("Div").Child("Div")
                        .OnClick(cx.Listen(fun self _ _ _ -> self.Note "div"))
                )
                .Child(Kit.Button("Kit").OnClick(cx.Listen<ClickEvent>(fun self e _ _ -> self.Note $"kit {string e.ClickCount}")))
                .Child(Kit.Switch("switch", false).AriaLabel("Switch").OnChange(cx.Listen toggled))

/// Shows the element a function builds.
type Host(build: unit -> Div) =
    interface IRender<Host> with
        member _.Render(_, _) = build ()

/// A listener of a view whose window has closed, and a weak reference to the view's entity. Not inlined, so that no local of the
/// test keeps the entity alive.
[<MethodImpl(MethodImplOptions.NoInlining)>]
let private listenerOfClosedView (test: TestAppContext) =
    let view = test.OpenWindow<Recorder>(fun () -> Recorder())
    let listener = view.RootView.Update(test.App, fun _ cx -> cx.Listen<bool>(fun self _ _ _ -> self.Note "called"))
    view.Window.Close()
    struct (listener, WeakReference view.RootView)

let private listen (t: TestRegistry) =
    t.Test("runs in an update of the entity, with its state, the event and the window", fun () ->
        use test = TestAppContext.New()
        let view = test.OpenWindow<Recorder>(fun () -> Recorder())
        let mutable notified = 0
        test.App.Observe(view.RootView, fun _ _ -> notified <- notified + 1).Detach()

        let listener =
            view.RootView.Update(test.App, fun _ cx ->
                cx.Listen<KeyDownEvent>(fun self e window cx ->
                    self.Note $"{e.Keystroke.Key} {string (obj.ReferenceEquals(window, view.Window))}"
                    cx.Notify()
                    Assert.Equal(0, notified, "observers run after the update")))

        test.Update(fun app ->
            listener.Invoke(KeyDownEvent(Keystroke.Parse "a"), view.Window, app)
            Assert.SequenceEqual([ "a True" ], view.Read(app).Seen, "the callback ran before Invoke returned"))

        Assert.Equal(1, notified))

    t.Test("does not notify on its own, and passes on an exception from the callback", fun () ->
        use test = TestAppContext.New()
        let view = test.OpenWindow<Recorder>(fun () -> Recorder())
        let mutable notified = 0
        test.App.Observe(view.RootView, fun _ _ -> notified <- notified + 1).Detach()

        let listener =
            view.RootView.Update(test.App, fun _ cx ->
                cx.Listen<bool>(fun self fail _ _ ->
                    self.Note "called"
                    if fail then invalidOp "from the callback"))

        listener.Invoke(false, view.Window, test.App)
        let error = Assert.Throws<InvalidOperationException>(fun () -> listener.Invoke(true, view.Window, test.App))
        Assert.Equal("from the callback", error.Message)
        Assert.SequenceEqual([ "called"; "called" ], view.Read(test.App).Seen)
        Assert.Equal(0, notified))

    t.Test("does nothing once the entity is released", fun () ->
        use test = TestAppContext.New()
        let window = test.OpenWindow<Host>(fun () -> Host(fun () -> Ui.Div())).Window
        let mutable calls = 0

        // The entity belongs to a window that closes; the listener is all that is left of it.
        let listener =
            let view = test.OpenWindow<Recorder>(fun () -> Recorder())
            let listener = view.RootView.Update(test.App, fun _ cx -> cx.Listen<bool>(fun _ _ _ _ -> calls <- calls + 1))
            listener.Invoke(true, window, test.App)
            view.Window.Close()
            listener

        test.RunUntilParked()
        listener.Invoke(true, window, test.App)
        Assert.Equal(1, calls))

    t.Test("does not keep a released entity in memory", fun () ->
        use test = TestAppContext.New()
        let struct (listener, entity) = listenerOfClosedView test
        // The test context remembers the last window it opened.
        let window = test.OpenWindow<Host>(fun () -> Host(fun () -> Ui.Div())).Window
        GC.Collect()
        GC.WaitForPendingFinalizers()
        GC.Collect()
        Assert.False(entity.IsAlive)
        listener.Invoke(true, window, test.App))

    t.Test("takes the event type from the method it is passed to, and accepts a let-bound function", fun () ->
        let ui, view = UiSession.OpenHeadless<Recorder>(fun _ _ -> Recorder())
        use ui = ui
        ui.GetByRole(AccessibilityRole.Button, TextMatch.Exact "Div").Click()
        ui.GetByRole(AccessibilityRole.Button, TextMatch.Exact "Kit").Click()
        ui.GetByRole(AccessibilityRole.Switch).Click()
        Assert.SequenceEqual([ "div"; "kit 1"; "switch True" ], view.Read(ui.App).Seen))

/// Subscribes to both event types of a TextInput.
type Form(cx: Context<Form>) =
    let input = TextInput.New(cx)

    let changed =
        cx.SubscribeTo<TextInputChanged, _>(input, fun self _ e _ -> self.Lines.Add $"changed {e.Text}")

    do
        input.Read(cx).AccessibleLabel <- "Name"

        cx.SubscribeTo<TextInputSubmitted, _>(input, fun self input e cx ->
            self.Lines.Add $"submitted {e.Text}"
            // The field's own update is over, so the handler may change it.
            input.Update(cx, fun input cx -> input.SetText("", cx)))
            .Detach()

    member val Lines: ResizeArray<string> = ResizeArray()
    member _.Changed = changed

    interface IRender<Form> with
        member _.Render(_, _) = Ui.Div().W(200).H(28).Child(input)

let private subscribeTo (t: TestRegistry) =
    t.Test("receives each event type of an emitter with two, until the subscription is disposed", fun () ->
        let ui, view =
            UiSession.OpenHeadless<Form>((fun _ cx -> Form cx), setup = fun app -> TextInputActions.EnsureBindings app)

        use ui = ui
        let form = view.Read ui.App
        let field = ui.GetByLabel "Name"
        field.Fill "ada"
        form.Changed.Dispose()
        form.Lines.Add "disposed"
        field.Fill "bob"
        field.Press "enter"
        ui.Expect(field).ToHaveValue ""
        Assert.SequenceEqual([ "changed ada"; "disposed"; "submitted bob" ], form.Lines))

    t.Test("ends when the subscriber is released", fun () ->
        use test = TestAppContext.New()
        let input = TextInput.New(test.App)
        let view = test.OpenWindow<Recorder>(fun () -> Recorder())

        let subscription =
            view.RootView.Update(test.App, fun _ cx -> cx.SubscribeTo<TextInputChanged, _>(input, fun self _ e _ -> self.Note e.Text))

        Assert.True subscription.IsActive
        view.Window.Close()
        test.RunUntilParked()
        Assert.False(input.IsReleased)
        Assert.False subscription.IsActive)

let private children (t: TestRegistry) =
    // The labels of the rendered children, in tree order.
    let labels build =
        let ui, _ = UiSession.OpenHeadless<Host>(fun _ _ -> Host(fun () -> build (Ui.Div())))
        use ui = ui
        [ for child in ui.GetByRole(AccessibilityRole.StaticText).All() -> string child.Name ]

    let row (text: string) = Ui.Div().Child text

    t.Test("a list, an array and a sequence of one element type are added in order", fun () ->
        Assert.SequenceEqual(
            [ "a"; "b"; "c"; "d" ],
            labels _.Children([ row "a"; row "b" ]).Children([| row "c" |]).Children(Seq.singleton "d" |> Seq.map row)
        ))

    t.Test("a list expression adds an optional child", fun () ->
        let build isOpen = labels _.Children([ if isOpen then row "open" ])
        Assert.SequenceEqual([ "open" ], build true)
        Assert.SequenceEqual([], build false))

    t.Test("the sequence is enumerated once", fun () ->
        let mutable runs = 0

        let rows =
            seq {
                runs <- runs + 1
                row "a"
            }

        Ui.Div().Children(rows) |> ignore
        Assert.Equal(1, runs))

    t.Test("strings and IIntoElement sequences still resolve to Gpx's own Children", fun () ->
        Assert.SequenceEqual([ "a"; "b" ], labels _.Children([ "a"; "b" ]))
        Assert.SequenceEqual([ "a"; "b" ], labels _.Children([ row "a" :> IIntoElement; Ui.Text "b" ])))

let register (t: TestRegistry) =
    t.Group("listen", listen)
    t.Group("subscribe to", subscribeTo)
    t.Group("children", children)
