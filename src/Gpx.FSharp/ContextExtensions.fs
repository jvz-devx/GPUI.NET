namespace Gpx.FSharp

open System
open Gpx

/// <summary>Members added to <see cref="T:Gpx.Context`1"/>. Opening <c>Gpx.FSharp</c> brings them in.</summary>
[<AutoOpen>]
module ContextExtensions =

    type Context<'T when 'T: not struct and 'T: not null> with

        /// <summary>Wraps a callback so it receives this entity's current state: <c>cx.Listener</c> with one overload, so F#
        /// infers the lambda's types.</summary>
        /// <remarks>The same behavior as <c>cx.Listener</c>. The callback runs in an update of this entity, holds the entity
        /// weakly and does nothing once it is released. It must be synchronous: a body that returns a task does not compile.
        /// Start async work with <c>cx.Spawn</c>. The event type comes from the method the listener is passed to. Name it, as in
        /// <c>cx.Listen&lt;ClickEvent&gt;</c>, when the body uses a member of the event.</remarks>
        /// <typeparam name="E">The event or value type of the method the listener is passed to.</typeparam>
        /// <param name="f">Called on the UI thread with the entity's state, the event, the window and the entity's context.</param>
        /// <returns>The listener, for methods such as <c>OnClick</c>, <c>OnAction</c> and Kit's <c>OnChange</c>.</returns>
        /// <example>
        /// Inside a view's Render:
        /// <code>
        /// Kit.Button("Add").OnClick(cx.Listen(fun self _ _ cx ->
        ///     self.Count &lt;- self.Count + 1
        ///     cx.Notify()))
        /// </code>
        /// </example>
        member cx.Listen<'E>(f: Action<'T, 'E, Window, Context<'T>>) : Action<'E, Window, App> = cx.Listener<'E> f

        /// <summary>Calls a function for every event of type <typeparamref name="E"/> that another entity emits:
        /// <c>cx.Subscribe</c> for an emitter with several event types.</summary>
        /// <remarks>Name the event type and leave the emitter's to F#, as in <c>cx.SubscribeTo&lt;TextInputSubmitted, _&gt;</c>.
        /// With <c>cx.Subscribe</c> F# settles on one of the emitter's event types and rejects a lambda for the others. The type
        /// parameters are in the other order here because that is what stops it. The behavior is that of <c>cx.Subscribe</c>,
        /// which is all an emitter with one event type needs.</remarks>
        /// <typeparam name="E">The event type.</typeparam>
        /// <typeparam name="U">The emitting entity's state type.</typeparam>
        /// <param name="emitter">The emitting entity.</param>
        /// <param name="f">Called on the UI thread after the emitting update completes, inside an update of this entity, with this
        /// entity's state, the emitter, the event and this entity's context.</param>
        /// <returns>A subscription: dispose it to stop, or detach it. It ends by itself when either entity is released.</returns>
        /// <example>
        /// In the constructor of a view with a text field:
        /// <code>
        /// cx.SubscribeTo&lt;TextInputSubmitted, _&gt;(input, fun self input e cx -> self.Add(e.Text, cx)).Detach()
        /// </code>
        /// </example>
        member cx.SubscribeTo<'E, 'U when 'U: not struct and 'U: not null and 'U :> IEventEmitter<'E>>
            (emitter: Entity<'U>, f: Action<'T, Entity<'U>, 'E, Context<'T>>)
            : Subscription =
            cx.Subscribe<'U, 'E>(emitter, f)
