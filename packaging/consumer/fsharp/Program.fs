// GPUI.NET clean-consumer check from F#. packaging/verify-consumer.cs creates a fresh "dotnet new console -lang F#" project, adds the
// local Gpx.FSharp, Gpx.Kit and Gpx.Testing packages, copies this file in, builds and runs it. Headless: no window, no GPU.
// It covers what only a package can get wrong: the FSharp.Core version, the F# metadata in the DLL and the extension members.
module GpxConsumer.FSharp.Program

open Gpx
open Gpx.ComponentKit
open Gpx.FSharp
open Gpx.Testing

type Counter() =
    member val Clicks = 0 with get, set

    interface IRender<Counter> with
        member this.Render(_, cx) =
            let count = $"{this.Clicks} click(s)"

            Ui.Div().Id("root").Flex().FlexCol()
                .Child(Ui.Div().Id("count").Role(AccessibilityRole.StaticText).AriaLabel(count).Child(count))
                .Child(
                    Kit.Button("Click me").OnClick(cx.Listen(fun self _ _ cx ->
                        self.Clicks <- self.Clicks + 1
                        cx.Notify()))
                )

[<EntryPoint>]
let main _ =
    try
        let ui, _ = UiSession.OpenHeadless<Counter>(fun _ _ -> Counter())
        use ui = ui
        let count = ui.GetByRole(AccessibilityRole.StaticText).First()
        ui.Expect(count).ToHaveText "0 click(s)"
        ui.GetByRole(AccessibilityRole.Button, TextMatch.Exact "Click me").Click()
        ui.Expect(count).ToHaveText "1 click(s)"
        printfn "== GpxConsumer.FSharp: 1 passed, 0 failed"
        0
    with e ->
        printfn $"{e}\n== GpxConsumer.FSharp: 0 passed, 1 failed"
        1
