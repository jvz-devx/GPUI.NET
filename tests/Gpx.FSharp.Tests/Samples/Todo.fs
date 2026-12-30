/// A shared model with events, a text field and list rows. The view observes the model; another entity subscribes to it.
module Gpx.FSharp.Tests.Samples.Todo

open Gpx
open Gpx.Components
open Gpx.ComponentKit
open Gpx.FSharp

type Todo = { Id: int; Title: string; Done: bool }

type TodoEvent =
    | Added of Todo
    | Toggled of id: int

type TodoStore() =
    let mutable nextId = 1

    member val Items: Todo list = [] with get, set

    member this.Add(title: string, cx: Context<TodoStore>) =
        if title.Trim() <> "" then
            let item = { Id = nextId; Title = title.Trim(); Done = false }
            nextId <- nextId + 1
            this.Items <- this.Items @ [ item ]
            cx.Emit(Added item)
            cx.Notify()

    member this.Toggle(id, cx: Context<TodoStore>) =
        this.Items <- this.Items |> List.map (fun t -> if t.Id = id then { t with Done = not t.Done } else t)
        cx.Emit(Toggled id)
        cx.Notify()

    interface IEventEmitter<TodoEvent>

/// Keeps one line per event.
type TodoLog(store: Entity<TodoStore>, cx: Context<TodoLog>) =
    do
        cx.Subscribe<TodoStore, TodoEvent>(store, fun self _ event cx ->
            self.Lines <-
                match event with
                | Added item -> $"added {item.Title}" :: self.Lines
                | Toggled id -> $"toggled {string id}" :: self.Lines

            cx.Notify())
            .Detach()

    member val Lines: string list = [] with get, set

type TodoView(store: Entity<TodoStore>, cx: Context<TodoView>) =
    let input = TextInput.New(cx, placeholder = "What needs doing?")

    do
        // The event arrives after the field's own update, so the handler may clear the field. SetOnSubmit runs inside that update.
        cx.SubscribeTo<TextInputSubmitted, _>(input, fun self _ _ cx -> self.AddItem cx).Detach()
        cx.Observe(store, fun _ _ cx -> cx.Notify()).Detach()

    member _.AddItem(cx: Context<TodoView>) =
        let title = input.Read(cx).Text
        store.Update(cx, fun store cx -> store.Add(title, cx))
        input.Update(cx, fun input cx -> input.SetText("", cx))

    member private _.Row(item: Todo, cx: Context<TodoView>) =
        Ui.Div().Id(struct ("todo", item.Id)).Flex().Gap2()
            .Child(
                Kit.Checkbox(struct ("done", item.Id), item.Done).Label(item.Title)
                    .OnChange(cx.Listen(fun _ _ _ cx -> store.Update(cx, fun store cx -> store.Toggle(item.Id, cx))))
            )

    interface IRender<TodoView> with
        member this.Render(_, cx) =
            let items = store.Read(cx).Items
            let left = items |> List.filter (fun t -> not t.Done) |> List.length

            Ui.Div().Flex().FlexCol().Gap2().P4()
                .Child(Kit.TextField(input).AriaLabel "New item")
                .Child(Kit.Button("Add").OnClick(cx.Listen(fun self _ _ cx -> self.AddItem cx)))
                .Children(items |> List.map (fun item -> this.Row(item, cx)))
                .Child($"{string left} left")
