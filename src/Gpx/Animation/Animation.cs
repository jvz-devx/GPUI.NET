// Time-based animations (GPUI: gpui/src/elements/animation.rs, Animation / AnimationExt / with_animation / with_animations
// and gpui/src/spring.rs, SpringConfig / with_spring). Behavior mirrored, code written fresh.
// Time comes from App.Now (IPlatformDispatcher.Now): headless tests drive it with TestAppContext.AdvanceClock.
namespace Gpx;

/// <summary>
/// A time-based animation (GPUI: Animation). Immutable: each builder method returns a modified copy.
/// <code>Ui.Div().Size(Length.Px(20)).WithAnimation("pulse", new Animation(TimeSpan.FromSeconds(1)).Repeat(), (d, t) => d.Opacity(t))</code>
/// </summary>
public sealed record Animation
{
    /// <summary>An animation that runs once over duration with linear easing.</summary>
    public Animation(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration), duration, "Animation duration must not be negative. Fix: pass a positive TimeSpan, e.g. TimeSpan.FromMilliseconds(200).");
        Duration = duration;
    }
    /// <summary>How long one run takes.</summary>
    public TimeSpan Duration { get; init; }
    /// <summary>True (default): stop at the end. False: loop (see <see cref="Repeat"/>).</summary>
    public bool Oneshot { get; init; } = true;
    /// <summary>The phase comes from an app-wide clock, so every synced animation with the same duration is in step.</summary>
    public bool Synced { get; init; }
    /// <summary>Maps normalized time (0..1) to the value passed to the animator. Not clamped (overshoot is allowed).</summary>
    public Func<float, float> Easing { get; init; } = Gpx.Easing.Linear;
    /// <summary>Upper bound on re-renders per second; null = every frame.</summary>
    public float? MaxFps { get; init; }
    /// <summary>Advance in this many equal steps (CSS steps()); null = continuous.</summary>
    public int? Steps { get; init; }

    /// <summary>Loop when finished (GPUI: repeat). Throws InvalidOperationException when <see cref="Duration"/> is zero: a loop of
    /// zero length has no phase.</summary>
    public Animation Repeat() => CheckLoop(nameof(Repeat)) with { Oneshot = false };
    /// <summary>Loop, phase-locked to the app-wide animation clock (GPUI: repeat_synced). Two elements mounted at different
    /// times show the same phase. Throws InvalidOperationException when <see cref="Duration"/> is zero.</summary>
    public Animation RepeatSynced() => CheckLoop(nameof(RepeatSynced)) with { Oneshot = false, Synced = true };

    // A loop of zero length divides by zero: its phase is NaN on every frame and it never ends (upstream debug-asserts that the
    // eased value is finite). A one-shot animation of zero length is fine: it shows its end at once.
    Animation CheckLoop(string method) => Duration > TimeSpan.Zero ? this : throw new InvalidOperationException(
        $"Animation.{method}: a repeating animation needs a positive Duration, and this one is {Duration}. Fix: pass a positive TimeSpan to new Animation(...), or leave out {method}() to show the end state at once.");

    /// <summary>Checks an animation built with a <c>with</c> expression, which skips the constructor and Repeat.</summary>
    internal static void Validate(Animation animation, string paramName)
    {
        if (animation.Duration < TimeSpan.Zero)
            throw new ArgumentException($"Animation Duration must not be negative, and this one is {animation.Duration}. Fix: pass a positive TimeSpan, e.g. TimeSpan.FromMilliseconds(200).", paramName);
        if (!animation.Oneshot && animation.Duration == TimeSpan.Zero)
            throw new ArgumentException("A repeating animation needs a positive Duration, and this one is zero. Fix: pass a positive TimeSpan, or make it one-shot to show the end state at once.", paramName);
    }
    /// <summary>Use easing to map normalized time to the animated value (GPUI: with_easing). See <see cref="Gpx.Easing"/>.</summary>
    public Animation WithEasing(Func<float, float> easing) => this with { Easing = easing ?? throw new ArgumentNullException(nameof(easing)) };
    /// <summary>Re-render at most maxFps times per second instead of every frame (GPUI: with_max_fps). Non-finite or
    /// non-positive values are ignored.</summary>
    public Animation WithMaxFps(float maxFps) => this with { MaxFps = float.IsFinite(maxFps) && maxFps > 0 ? maxFps : null };
    /// <summary>Advance in steps equal steps: normalized time is 0, 1/steps, 2/steps ... and the element re-renders only
    /// when it steps (GPUI: with_steps). Zero or less = continuous.</summary>
    public Animation WithSteps(int steps) => this with { Steps = steps > 0 ? steps : null };
}

/// <summary>Easing functions for <see cref="Animation.WithEasing"/> (GPUI: animation::easing).</summary>
public static class Easing
{
    /// <summary>t.</summary>
    public static float Linear(float t) => t;
    /// <summary>t².</summary>
    public static float Quadratic(float t) => t * t;
    /// <summary>Quadratic ease-in-out: slow at both ends, fast in the middle.</summary>
    public static float EaseInOut(float t)
    {
        if (t < 0.5f) return 2 * t * t;
        float x = 2 - 2 * t;
        return 1 - x * x / 2;
    }
    /// <summary>Quintic ease-out: fast start, slow stop.</summary>
    public static Func<float, float> EaseOutQuint() => t => 1 - MathF.Pow(1 - t, 5);
    /// <summary>A strong beat followed by a weaker one, then rest. 0 at both ends, peak 1.</summary>
    public static float Heartbeat(float t)
    {
        static float Beat(float t, float center, float width, float height) { float x = (t - center) / width; return height * MathF.Exp(-x * x); }
        return Beat(t, 0.2f, 0.06f, 1f) + Beat(t, 0.4f, 0.05f, 0.58f);
    }
    /// <summary>Runs easing forward over the first half and backward over the second.</summary>
    public static Func<float, float> Bounce(Func<float, float> easing) => t => t < 0.5f ? easing(t * 2) : easing((1 - t) * 2);
    /// <summary>A breathing curve between min and max (for pulsing opacity); use with a repeating animation.</summary>
    public static Func<float, float> PulsatingBetween(float min, float max) => t =>
    {
        float s = MathF.Sin(t * 2 * MathF.PI);
        float breath = (s * s * s + s) / 2;
        return min + (breath + 1) / 2 * (max - min);
    };
}

/// <summary>Adds animations to any element (GPUI: AnimationExt).</summary>
public static class AnimationExtensions
{
    /// <summary>
    /// Renders element through animator with the eased progress of animation (GPUI: with_animation). The id keeps the
    /// animation's start time across frames, so keep it stable. Frames are requested only while the animation runs.
    /// </summary>
    public static AnimationElement<E> WithAnimation<E>(this E element, ElementId id, Animation animation, Func<E, float, E> animator) where E : IIntoElement
    {
        ArgumentNullException.ThrowIfNull(animator);
        ArgumentNullException.ThrowIfNull(animation);
        Animation.Validate(animation, nameof(animation));
        return new AnimationElement<E>(id, element, animation, animator);
    }

    /// <summary>Runs animations one after another; animator gets the index of the running one (GPUI: with_animations).</summary>
    public static AnimationElement<E> WithAnimations<E>(this E element, ElementId id, IReadOnlyList<Animation> animations, Func<E, int, float, E> animator) where E : IIntoElement
    {
        ArgumentNullException.ThrowIfNull(animator);
        if (animations is null || animations.Count == 0)
            throw new ArgumentException("WithAnimations needs at least one Animation. Fix: pass e.g. [new Animation(TimeSpan.FromMilliseconds(200))], or use WithAnimation.", nameof(animations));
        Animation[] chain = [.. animations];
        foreach (var animation in chain)
        {
            if (animation is null) throw new ArgumentException("WithAnimations got a null Animation.", nameof(animations));
            Animation.Validate(animation, nameof(animations));
        }
        return new AnimationElement<E>(id, element, chain, animator);
    }

    /// <summary>
    /// Renders element at the current value of a spring moving toward animation.Target (GPUI: with_spring). Position and
    /// velocity are kept per id, so changing the target mid-flight continues smoothly.
    /// </summary>
    public static SpringAnimationElement<E> WithSpring<E>(this E element, ElementId id, SpringAnimation animation, Func<E, float, E> animator) where E : IIntoElement
    {
        ArgumentNullException.ThrowIfNull(animator);
        return new SpringAnimationElement<E>(id, element, animation ?? throw new ArgumentNullException(nameof(animation)), animator);
    }
}

/// <summary>An element wrapped with a time-based animation; create it with <see cref="AnimationExtensions.WithAnimation"/>.</summary>
public sealed class AnimationElement<E> : Element<AnyElement, bool> where E : IIntoElement
{
    sealed class Run
    {
        /// <summary>Time the current animation started.</summary>
        public TimeSpan Start;
        /// <summary>Index of the current animation in the chain.</summary>
        public int Index;
        /// <summary>When the next wake-up is due, if one is armed.</summary>
        public TimeSpan? WakeDue;
        /// <summary>Token that invalidates older wake-ups.</summary>
        public int WakeToken;
    }

    readonly ElementId _id;
    E _element;
    // One animation with its animator as passed in, or a chain: a single animation needs no array and no adapter around its animator.
    readonly Animation? _single;
    readonly Func<E, float, E>? _singleAnimator;
    readonly Animation[]? _chain;
    readonly Func<E, int, float, E>? _chainAnimator;

    internal AnimationElement(ElementId id, E element, Animation animation, Func<E, float, E> animator)
    { _id = id; _element = element; _single = animation; _singleAnimator = animator; }

    internal AnimationElement(ElementId id, E element, Animation[] animations, Func<E, int, float, E> animator)
    { _id = id; _element = element; _chain = animations; _chainAnimator = animator; }

    int Count => _chain is { } chain ? chain.Length : 1;
    Animation At(int index) => _chain is { } chain ? chain[index] : _single!;

    /// <inheritdoc/>
    public override ElementId? ElementId => _id;

    /// <summary>Changes the wrapped element (GPUI: map_element).</summary>
    public AnimationElement<E> MapElement(Func<E, E> f) { _element = f(_element); return this; }

    /// <inheritdoc/>
    public override (LayoutId, AnyElement) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        cx.Core.CheckThread("Window.WithElementState");
        var (ix, value) = window.WithElementState<Run, (AnimationElement<E> Element, App Cx), (int, float)>(id!, (this, cx),
            static (state, w, args) => args.Element.Advance(state, w, args.Cx));
        var child = (_chainAnimator is { } animator ? animator(_element, ix, value) : _singleAnimator!(_element, value)).IntoElement();
        return (child.RequestLayout(window, cx), child);
    }

    ((int Index, float Value) Result, Run State) Advance(Run? state, Window w, App cx)
    {
        var now = cx.Now;
        state ??= new Run { Start = now };
        int ix; float delta; bool done; TimeSpan? nextStep = null;
        if (cx.ReduceMotion)
        {
            ix = Count - 1;
            delta = At(ix).Oneshot ? 1f : 0f;
            done = true;
        }
        else
        {
            // The chain may have become shorter since the frame that advanced the index.
            state.Index = Math.Min(state.Index, Count - 1);
            ix = state.Index;
            var anim = At(ix);
            long durTicks = anim.Duration.Ticks;
            long elapsedTicks = anim.Synced && durTicks > 0
                ? (now - cx.Core.AnimationEpoch).Ticks % durTicks // reduce first: f32 loses sub-second precision after long uptimes
                : (now - state.Start).Ticks;
            if (elapsedTicks < 0) elapsedTicks = 0;
            delta = durTicks == 0 ? float.PositiveInfinity : (float)((double)elapsedTicks / durTicks);
            bool finished = delta > 1f || durTicks == 0;
            if (anim.Steps is int steps && durTicks > 0)
            {
                // Integer step arithmetic so step boundaries land exactly.
                Int128 step = (Int128)elapsedTicks * steps / durTicks;
                delta = (float)(int)(step % steps) / steps;
                finished = anim.Oneshot && step >= steps;
                if (!finished)
                {
                    Int128 boundary = ((step + 1) * durTicks + steps - 1) / steps; // ceil
                    nextStep = now + TimeSpan.FromTicks((long)(boundary - elapsedTicks));
                }
            }
            done = false;
            if (finished)
            {
                if (anim.Oneshot)
                {
                    if (ix >= Count - 1) done = true;
                    else { state.Start = now; state.Index++; state.WakeDue = null; state.WakeToken++; }
                    delta = 1f;
                }
                else delta %= 1f;
            }
        }

        if (nextStep is { } at) RenderAt(state, at, now, w, cx);
        else if (!done)
        {
            // After a hand-off the next animation's fps cap counts from its first render.
            var anim = At(ix);
            bool handedOff = state.Index != ix;
            if (anim.MaxFps is float fps && anim.Steps is null && !handedOff) RenderAt(state, now + TimeSpan.FromSeconds(1.0 / fps), now, w, cx);
            else w.RequestAnimationFrame();
        }
        return ((ix, At(ix).Easing(delta)), state);
    }

    // Schedules a full frame at instant unless an earlier (still pending) wake already covers it.
    static void RenderAt(Run state, TimeSpan instant, TimeSpan now, Window window, App cx)
    {
        if (state.WakeDue is { } due && now < due && due <= instant) return;
        int token = ++state.WakeToken;
        state.WakeDue = instant;
        var dispatcher = cx.Backend.Dispatcher;
        var view = window.CurrentView; // re-render this view (also when it is cached)
        void Fire()
        {
            if (state.WakeToken != token || window.IsClosed) return;
            var left = instant - cx.Now;
            if (left > TimeSpan.Zero) { dispatcher.DispatchAfter(left, Fire); return; } // timers may fire early
            state.WakeDue = null;
            if (view is { } v) window.MarkViewDirty(v);
            window.MarkDirty(InvalidationKind.AnimationFrame, null, "animation step");
        }
        dispatcher.DispatchAfter(instant - now, Fire);
    }

    /// <inheritdoc/>
    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref AnyElement child, Window window, App cx) { child.Prepaint(window, cx); return true; }
    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref AnyElement child, ref bool p, Window window, App cx) => child.Paint(window, cx);
}

/// <summary>Position and velocity of a one-dimensional spring (GPUI: SpringState).</summary>
public readonly record struct SpringState(float Position, float Velocity);

/// <summary>
/// A damped harmonic oscillator (GPUI: SpringConfig). The step math divides by Mass and takes square roots of Stiffness and Mass,
/// so pass Stiffness above zero, Mass above zero and Damping of zero or more, all finite; the record does not check them.
/// <see cref="SpringConfig.Step"/> solves the motion in closed form, so two steps of dt/2 land where one step of dt does, whatever the frame rate.
/// </summary>
public readonly record struct SpringConfig(float Stiffness, float Damping, float Mass)
{
    const float CriticalTolerance = 1e-4f;

    /// <summary>A responsive spring with no overshoot (critically damped, stiffness 170, mass 1).</summary>
    public static SpringConfig Default => new(170, 2 * MathF.Sqrt(170), 1);

    /// <summary>Natural angular frequency ω₀ and damping ratio ζ.</summary>
    public (float NaturalFrequency, float DampingRatio) Canonical()
        => (MathF.Sqrt(Stiffness / Mass), Damping / (2 * MathF.Sqrt(Stiffness * Mass)));

    /// <summary>Advances state toward a fixed target by dt seconds.</summary>
    public SpringState Step(SpringState state, float target, float dt)
    {
        var (a, b, c, d) = Propagator(dt);
        float x = state.Position - target, v = state.Velocity;
        return new SpringState(target + a * x + b * v, c * x + d * v);
    }

    /// <summary>
    /// The 2×2 matrix [[a, b], [c, d]] mapping (displacement, velocity) now to their values dt seconds later, solved in
    /// closed form for the under-, over- and critically damped cases.
    /// </summary>
    public (float A, float B, float C, float D) Propagator(float dt)
    {
        var (w0, z) = Canonical();
        if (z < 1 - CriticalTolerance)
        {
            float decay = z * w0, wd = w0 * MathF.Sqrt(1 - z * z);
            float e = MathF.Exp(-decay * dt), s = MathF.Sin(wd * dt), co = MathF.Cos(wd * dt), sw = s / wd;
            return (e * (co + decay * sw), e * sw, -e * w0 * w0 * sw, e * (co - decay * sw));
        }
        if (z > 1 + CriticalTolerance)
        {
            float r = MathF.Sqrt(z * z - 1);
            float slow = -w0 / (z + r), fast = -w0 * (z + r), den = slow - fast;
            float es = MathF.Exp(slow * dt), ef = MathF.Exp(fast * dt);
            return ((-fast * es + slow * ef) / den, (es - ef) / den, slow * fast * (ef - es) / den, (slow * es - fast * ef) / den);
        }
        float ex = MathF.Exp(-w0 * dt);
        return (ex * (1 + w0 * dt), ex * dt, -ex * w0 * w0 * dt, ex * (1 - w0 * dt));
    }

    /// <summary>True when both the distance to target and the velocity are within epsilon (velocity scaled by ω₀).</summary>
    public bool IsSettled(SpringState state, float target, float epsilon)
        => float.IsFinite(epsilon) && epsilon >= 0 && MathF.Abs(state.Position - target) <= epsilon
           && MathF.Abs(state.Velocity) <= epsilon * MathF.Sqrt(Stiffness / Mass);
}

/// <summary>What a spring does this frame (GPUI: SpringPlayback).</summary>
public enum SpringPlayback
{
    /** <summary>Move toward the target.</summary> */ Running,
    /** <summary>Hold position and velocity.</summary> */ Paused,
    /** <summary>Hold position, drop velocity.</summary> */ Stopped,
    /** <summary>Jump to the target.</summary> */ Completed,
    /** <summary>Jump back to the initial value.</summary> */ Cancelled,
}

/// <summary>
/// A spring animation toward Target (GPUI: SpringAnimation). Immutable; builder methods return copies.
/// <code>Ui.Div().WithSpring("panel", new SpringAnimation(SpringConfig.Default).To(open ? 240 : 0), (d, x) => d.W(Length.Px(x)))</code>
/// </summary>
public sealed record SpringAnimation(SpringConfig Config)
{
    /// <summary>The value the spring moves to.</summary>
    public float Target { get; init; }
    /// <summary>Settling tolerance in the animated unit (default 0.001).</summary>
    public float Epsilon { get; init; } = 0.001f;
    /// <summary>Start value when the element first mounts; null = start at the target (no motion).</summary>
    public float? Initial { get; init; }
    /// <summary>Playback state.</summary>
    public SpringPlayback Playback { get; init; } = SpringPlayback.Running;

    /// <summary>Sets the target.</summary>
    public SpringAnimation To(float target) => this with { Target = target };
    /// <summary>Sets the value used when the element first mounts.</summary>
    public SpringAnimation From(float initial) => this with { Initial = initial };
}

/// <summary>An element driven by a spring; create it with <see cref="AnimationExtensions.WithSpring"/>.</summary>
public sealed class SpringAnimationElement<E> : Element<AnyElement, bool> where E : IIntoElement
{
    sealed class Run
    {
        /// <summary>Current spring position and velocity.</summary>
        public SpringState Spring;
        /// <summary>Target and starting value.</summary>
        public float Target, Initial;
        /// <summary>Spring parameters.</summary>
        public SpringConfig Config;
        /// <summary>How the spring is played back.</summary>
        public SpringPlayback Playback;
        /// <summary>Time of the last spring step.</summary>
        public TimeSpan UpdatedAt;
    }

    readonly ElementId _id;
    E _element;
    readonly SpringAnimation _anim;
    readonly Func<E, float, E> _animator;

    internal SpringAnimationElement(ElementId id, E element, SpringAnimation anim, Func<E, float, E> animator)
    { _id = id; _element = element; _anim = anim; _animator = animator; }

    /// <inheritdoc/>
    public override ElementId? ElementId => _id;

    /// <summary>Changes the wrapped element (GPUI: map_element).</summary>
    public SpringAnimationElement<E> MapElement(Func<E, E> f) { _element = f(_element); return this; }

    /// <inheritdoc/>
    public override (LayoutId, AnyElement) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        cx.Core.CheckThread("Window.WithElementState");
        float value = window.WithElementState<Run, (SpringAnimationElement<E> Element, App Cx), float>(id!, (this, cx),
            static (state, w, args) => args.Element.Advance(state, w, args.Cx));
        var child = _animator(_element, value).IntoElement();
        return (child.RequestLayout(window, cx), child);
    }

    (float Result, Run State) Advance(Run? s, Window w, App cx)
    {
        var now = cx.Now;
        float initial = _anim.Initial ?? _anim.Target;
        s ??= new Run { Spring = new SpringState(initial, 0), Target = _anim.Target, Config = _anim.Config, Initial = initial, Playback = _anim.Playback, UpdatedAt = now };
        float dt = (float)(now - s.UpdatedAt).TotalSeconds;
        if (s.Playback == SpringPlayback.Running && dt > 0) s.Spring = s.Config.Step(s.Spring, s.Target, dt);
        s.Config = _anim.Config;
        s.Target = _anim.Target;
        bool done;
        switch (_anim.Playback)
        {
            case SpringPlayback.Running:
                done = cx.ReduceMotion || s.Config.IsSettled(s.Spring, s.Target, _anim.Epsilon);
                if (done) s.Spring = new SpringState(s.Target, 0);
                break;
            case SpringPlayback.Stopped: s.Spring = s.Spring with { Velocity = 0 }; done = true; break;
            case SpringPlayback.Completed: s.Spring = new SpringState(s.Target, 0); done = true; break;
            case SpringPlayback.Cancelled: s.Spring = new SpringState(s.Initial, 0); done = true; break;
            default: done = true; break; // Paused
        }
        s.Playback = _anim.Playback;
        s.UpdatedAt = now;
        if (!done) w.RequestAnimationFrame();
        return (s.Spring.Position, s);
    }

    /// <inheritdoc/>
    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref AnyElement child, Window window, App cx) { child.Prepaint(window, cx); return true; }
    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref AnyElement child, ref bool p, Window window, App cx) => child.Paint(window, cx);
}
