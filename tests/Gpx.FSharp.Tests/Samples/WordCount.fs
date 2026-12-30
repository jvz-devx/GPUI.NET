/// Async work: count off the UI thread in cx.Spawn, then apply the result if the entity is still alive.
module Gpx.FSharp.Tests.Samples.WordCount

open System
open Gpx

type WordCount(text: string) =
    member val Words: int option = None with get, set

    member _.Start(cx: Context<WordCount>) =
        cx.Spawn(fun weak app ->
            task {
                let! words =
                    app.BackgroundExecutor.Run(fun () -> text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length)

                return
                    weak.TryUpdate(app, fun self cx ->
                        self.Words <- Some words
                        cx.Notify())
            })
