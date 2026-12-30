module GpxAppNamespace.Program

open System
open System.Threading.Tasks
open Gpx
open Gpx.Desktop

// --smoke: draw three frames, print which renderer drew them and quit. Scripts and CI use it to check that the app starts on
// a real desktop. Delete it if you do not need it.
let private smoke (app: App) (window: Window) (setExitCode: int -> unit) =
    app.Spawn(fun app ->
        task {
            let mutable frames = 0

            for _ in 1..3 do
                let drawn = TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
                window.OnNextFrame(fun _ _ -> drawn.TrySetResult() |> ignore)
                window.Refresh()
                let! first = Task.WhenAny(drawn.Task, Task.Delay(TimeSpan.FromSeconds 10.0))

                if first = drawn.Task then
                    frames <- frames + 1

            Console.WriteLine $"smoke: {string frames}/3 frames drawn by {window.RendererName}"
            setExitCode (if frames = 3 then 0 else 1)
            app.Quit()
        })
    |> ignore

// [<STAThread>]: Windows needs a single-threaded UI thread for OLE drag and drop. Other systems ignore it.
[<EntryPoint; STAThread>]
let main args =
    let exitCode = ref 0

    // DesktopApp picks Win32, AppKit or Wayland/X11 for the OS the app starts on.
    DesktopApp.Run(fun app ->
        let options = WindowOptions(Title = "GpxApp", Bounds = Bounds(200f, 200f, 480f, 320f))
        let window = app.OpenWindow(options, fun _ app -> app.New(fun () -> MainView())).Window

        if args |> Array.contains "--smoke" then
            smoke app window (fun code -> exitCode.Value <- code)
        else
            app.Activate true)

    exitCode.Value
