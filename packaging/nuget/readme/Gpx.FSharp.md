# Gpx.FSharp

Three methods for using Gpx from F#. Gpx is a C# library, and F# code calls most of it as it is. These cover the calls where F#
cannot work out the types:

| Method | Use it for |
|---|---|
| `cx.Listen` | callbacks that change the view, instead of `cx.Listener` |
| `cx.SubscribeTo` | events from an entity with more than one event type, such as `TextInput` |
| `Children` | child elements from an F# list or sequence of one element type |

F# support is a preview. The Gpx analyzers do not run on F# code, so the `GPX` rules are not reported. The tests run on
Windows x64, macOS arm64 and Linux x64. Windows was covered by CI only.

```sh
dotnet add package Gpx.Desktop --prerelease     # windows on Windows, macOS and Linux
dotnet add package Gpx.Kit --prerelease         # buttons and other components
dotnet add package Gpx.FSharp --prerelease
```

```fsharp
module Hello.Tasks

open Gpx
open Gpx.ComponentKit
open Gpx.FSharp

type Tasks() =
    member val Items = [ "Write docs" ] with get, set

    interface IRender<Tasks> with
        member this.Render(_, cx) =
            let add =
                Kit.Button("Add").OnClick(cx.Listen(fun self _ _ cx ->
                    self.Items <- self.Items @ [ "New task" ]
                    cx.Notify()))

            Ui.Div().Flex().FlexCol().Gap2()
                .Children(this.Items |> List.map (fun item -> Ui.Div().P2().Child(item)))
                .Child(add)
```

Guide: `docs/FSHARP.md` in the source tree. The `gpx-app` template in `Gpx.Templates` creates an F# app with `-lang "F#"`.

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net10.0` (compatible with .NET 10 and .NET 11+). Full package matrix: `docs/PACKAGING.md` in the source tree.
