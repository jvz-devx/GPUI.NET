namespace Gpx.FSharp

open System.Runtime.CompilerServices
open Gpx

/// <summary>Methods added to elements. Opening <c>Gpx.FSharp</c> brings them in.</summary>
[<AbstractClass; Sealed; Extension>]
type ElementExtensions =

    /// <summary>Adds children in order from a sequence of one element type.</summary>
    /// <remarks>F# does not convert a <c>Div list</c> to the <c>IIntoElement seq</c> that Gpx's own <c>Children</c> takes. This
    /// overload saves an upcast on every item. Strings and <c>IIntoElement</c> sequences still use Gpx's methods.</remarks>
    /// <typeparam name="P">The parent element type, kept so the call chains.</typeparam>
    /// <typeparam name="E">The child element type.</typeparam>
    /// <param name="parent">The parent.</param>
    /// <param name="children">The children, enumerated once and appended in order.</param>
    /// <returns><paramref name="parent"/>, for chaining.</returns>
    /// <example>
    /// One row per item:
    /// <code>
    /// Ui.Div().Children(items |> Seq.map (fun item -> Ui.Div().Child(item.Title)))
    /// </code>
    /// </example>
    [<Extension>]
    static member Children<'P, 'E when 'P :> IParentElement and 'E :> IIntoElement>(parent: 'P, children: 'E seq) : 'P =
        for child in children do
            parent.AddChild(child.IntoElement())

        parent
