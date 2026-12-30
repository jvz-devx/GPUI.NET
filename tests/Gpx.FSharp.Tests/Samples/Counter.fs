/// Buttons, and actions with key bindings: the F# version of examples/Counter.
module Gpx.FSharp.Tests.Samples.Counter

open Gpx
open Gpx.ComponentKit
open Gpx.FSharp

/// One union for the view's actions. Its cases carry no data: Gpx dispatches by exact runtime type, and as soon as one case has
/// fields F# gives every case its own type, so none would reach OnAction<CounterAction>.
type CounterAction =
    | Increment
    | Decrement
    | Reset

    interface IAction

let bindKeys (cx: App) =
    cx.BindKeys
        [ KeyBinding("up", Increment, "Counter")
          KeyBinding("down", Decrement, "Counter")
          KeyBinding("secondary-0", Reset, "Counter") ]

type Counter(window: Window, cx: Context<Counter>) =
    let focus = cx.FocusHandle()
    do window.Focus focus

    member val Count = 0 with get, set

    member this.Apply(action, cx: Context<Counter>) =
        this.Count <-
            match action with
            | Increment -> this.Count + 1
            | Decrement -> this.Count - 1
            | Reset -> 0

        cx.Notify()

    interface IRender<Counter> with
        member this.Render(_, cx) =
            let count = $"Count: {string this.Count}"

            Ui.Div().Id("counter").KeyContext("Counter").TrackFocus(focus).Flex().Gap2().P4()
                .OnAction(cx.Listen<CounterAction>(fun self action _ cx -> self.Apply(action, cx)))
                .Child(Ui.Div().Id("count").Role(AccessibilityRole.StaticText).AriaLabel(count).Child(count))
                .Child(Kit.Button("+").OnClick(cx.Listen(fun self _ _ cx -> self.Apply(Increment, cx))))
                .Child(Kit.Button("-").OnClick(cx.Listen(fun self _ _ cx -> self.Apply(Decrement, cx))))
