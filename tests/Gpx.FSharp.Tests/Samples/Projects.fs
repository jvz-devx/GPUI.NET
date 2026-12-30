/// A menu whose items run an action or a listener, and a dialog that confirms a delete.
module Gpx.FSharp.Tests.Samples.Projects

open Gpx
open Gpx.ComponentKit
open Gpx.FSharp

type ProjectsView() =
    member val Projects = [ "Alpha"; "Beta" ] with get, set
    member val Deleting: string option = None with get, set

    member this.Ask(name, cx: Context<ProjectsView>) =
        this.Deleting <- Some name
        cx.Notify()

    member this.Close(cx: Context<ProjectsView>) =
        this.Deleting <- None
        cx.Notify()

    member this.Delete(cx: Context<ProjectsView>) =
        this.Projects <- this.Projects |> List.filter (fun name -> Some name <> this.Deleting)
        this.Close cx

    interface IRender<ProjectsView> with
        member this.Render(window, cx) =
            // A menu item gets no event, so it uses Window.HandlerFor, which F# infers as it is.
            let item (name: string) =
                Kit.MenuItem($"Delete {name}").Destructive()
                    .OnSelect(window.HandlerFor(cx.Entity, fun self _ cx -> self.Ask(name, cx)))

            let title = this.Deleting |> Option.map (fun name -> $"Delete {name}?") |> Option.defaultValue ""

            Kit.Root(
                Ui.Div().P4()
                    .Children(this.Projects)
                    .Child(Kit.DropdownMenu("project-menu", "Projects").Items(this.Projects |> List.map item |> List.toArray))
                    .Child(
                        Kit.Dialog("confirm-delete", this.Deleting.IsSome).Title(title)
                            .OnOpenChange(cx.Listen(fun self isOpen _ cx -> if not isOpen then self.Close cx))
                            .Footer(
                                Kit.Button("Cancel").Outline().OnClick(cx.Listen(fun self _ _ cx -> self.Close cx)),
                                Kit.Button("Delete").Destructive().OnClick(cx.Listen(fun self _ _ cx -> self.Delete cx))
                            )
                    )
            )
