// Slider: a value in [min, max] on a step grid, horizontal or vertical, left-to-right or right-to-left. Keyboard follows the
// WAI-ARIA slider practice (arrows step, Page Up/Down jump, Home/End go to the ends); the track takes clicks and drags.
// App-owned value: the slider only reports values that are inside the range and on a step.
using System.Globalization;
using Gpx.ComponentKit.Base;
using Gpx.Styling;

namespace Gpx.ComponentKit;

/// <summary>
/// A slider with an app-owned value: <c>Kit.Slider("volume", volume).Range(0, 100).Step(5).AriaLabel("Volume")
/// .OnChange((v, w, cx) =&gt; ...)</c>. Right and Up step up, Left and Down step down (Left and Right swap with
/// <see cref="RightToLeft"/>), Page Up and Page Down jump by <see cref="PageStep"/>, Home and End go to the ends. A click on the
/// track moves the thumb there, and dragging follows the pointer.
/// </summary>
public sealed class Slider : IRenderOnce
{
    readonly ElementId _id;
    readonly double _value;
    double _min, _max = 100, _step = 1;
    double? _pageStep;
    bool _vertical, _rtl, _disabled;
    Length? _length;
    string? _ariaLabel;
    Func<double, string>? _valueText;
    Action<double, Window, App>? _onChange;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Element id; keys the retained focus and drag state, so it must be unique among the Kit controls of the
    /// rendering view (a duplicate makes the render throw <see cref="InvalidOperationException"/>).</param>
    /// <param name="value">The current value, owned by the app. A value outside the range or between steps is shown at the
    /// nearest allowed value; NaN shows the minimum.</param>
    public Slider(ElementId id, double value) { _id = id; _value = value; }

    /// <summary>The range of values (default 0 to 100).</summary>
    /// <param name="min">The smallest value.</param>
    /// <param name="max">The largest value; equal to <paramref name="min"/> makes a slider with one value.</param>
    /// <returns>This slider, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A bound is NaN or infinite, or <paramref name="max"/> is below
    /// <paramref name="min"/>.</exception>
    public Slider Range(double min, double max)
    {
        if (!double.IsFinite(min)) throw new ArgumentOutOfRangeException(nameof(min), min, "Slider.Range needs a finite minimum.");
        if (!double.IsFinite(max) || max < min)
            throw new ArgumentOutOfRangeException(nameof(max), max, $"Slider.Range needs a finite maximum of at least the minimum ({min}).");
        _min = min; _max = max; return this;
    }

    /// <summary>The distance between allowed values, counted from the minimum (default 1).</summary>
    /// <remarks>When the range is not a whole number of steps, the largest value the slider reports is the last step below the
    /// maximum, as in an HTML range input.</remarks>
    /// <param name="step">A positive step, or 0 for a continuous slider (the arrow keys then move by a hundredth of the range).</param>
    /// <returns>This slider, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is negative, NaN or infinite.</exception>
    public Slider Step(double step)
    {
        if (!double.IsFinite(step) || step < 0) throw new ArgumentOutOfRangeException(nameof(step), step, "Slider.Step needs 0 (continuous) or a positive finite step.");
        _step = step; return this;
    }

    /// <summary>How far Page Up and Page Down move (default: a tenth of the range, rounded to whole steps).</summary>
    /// <param name="step">A positive distance; it is rounded to whole steps.</param>
    /// <returns>This slider, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is not positive and finite.</exception>
    public Slider PageStep(double step)
    {
        if (!double.IsFinite(step) || step <= 0) throw new ArgumentOutOfRangeException(nameof(step), step, "Slider.PageStep needs a positive finite step.");
        _pageStep = step; return this;
    }

    /// <summary>Lays the slider out vertically, minimum at the bottom.</summary>
    /// <param name="vertical">True for vertical; false (the default) for horizontal.</param>
    /// <returns>This slider, for chaining.</returns>
    public Slider Vertical(bool vertical = true) { _vertical = vertical; return this; }
    /// <summary>Puts the minimum on the right of a horizontal slider, for right-to-left layouts; Left steps up and Right steps
    /// down. A vertical slider ignores it.</summary>
    /// <param name="rtl">True for right-to-left; false (the default) for left-to-right.</param>
    /// <returns>This slider, for chaining.</returns>
    public Slider RightToLeft(bool rtl = true) { _rtl = rtl; return this; }
    /// <summary>The length along the slider's axis: its width, or its height when vertical.</summary>
    /// <param name="length">Default: the parent's full width when horizontal, 10rem when vertical.</param>
    /// <returns>This slider, for chaining.</returns>
    public Slider TrackLength(Length length) { _length = length; return this; }
    /// <summary>Disabled: ignores input, skipped by Tab, dimmed.</summary>
    /// <param name="disabled">True to disable; false re-enables.</param>
    /// <returns>This slider, for chaining.</returns>
    public Slider Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Name read by screen readers ("Volume").</summary>
    /// <param name="label">The accessible name.</param>
    /// <returns>This slider, for chaining.</returns>
    public Slider AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>The value as screen readers announce it ("40 %", "Medium"); default: the number in the current culture.</summary>
    /// <param name="format">Turns the shown value into text.</param>
    /// <returns>This slider, for chaining.</returns>
    public Slider ValueText(Func<double, string> format) { _valueText = format; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Slider OnChange(Func<double, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with each new value while the user drags, clicks or presses keys.</summary>
    /// <remarks>The slider does not move by itself: store the value and pass it to the next render. The value is always inside
    /// the range and on a step, and differs from the last one the slider reported.</remarks>
    /// <param name="handler">Runs on the UI thread with the new value, the window and the app. Not called while disabled. A
    /// later call replaces it.</param>
    /// <returns>This slider, for chaining.</returns>
    public Slider OnChange(Action<double, Window, App> handler) { _onChange = handler; return this; }

    // The value the slider shows for value: clamped to [min, max], snapped to the nearest step from min, and never above the
    // last whole step (a range of 0..10 with step 3 tops out at 9). NaN shows min. step 0 = continuous.
    internal static double Normalize(double value, double min, double max, double step)
    {
        if (double.IsNaN(value)) return min;
        value = Math.Clamp(value, min, max);
        if (step <= 0 || max == min) return value;
        double top = Math.Floor((max - min) / step + 1e-9);
        double n = Math.Clamp(Math.Round((value - min) / step), 0, top);
        // Round to the step's decimals so 0.1 * 3 is 0.3, not 0.30000000000000004.
        double v = Math.Round(min + n * step, Decimals(step, min));
        return Math.Clamp(v, min, max);
    }

    static int Decimals(double step, double min)
    {
        static int Of(double x)
        {
            for (int d = 0; d < 12; d++, x *= 10) if (Math.Abs(x - Math.Round(x)) < 1e-9 * Math.Max(1, Math.Abs(x))) return d;
            return 12;
        }
        return Math.Max(Of(step), Of(min));
    }

    // The value under a pointer at fraction 0..1 along the track from the minimum end.
    internal static double AtFraction(double fraction, double min, double max, double step)
        => Normalize(min + Math.Clamp(fraction, 0, 1) * (max - min), min, max, step);

    sealed class SliderState
    {
        public readonly KitAnchor Track = new();
        public bool Dragging;
        public double Value;   // the last value shown or reported; keys handled before the next render step from it
    }

    const float Thumb = 16, Rail = 6;

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        double min = _min, max = _max, step = _step;
        bool vertical = _vertical, rtl = _rtl && !_vertical, disabled = _disabled;
        double value = Normalize(_value, min, max, step);
        var st = KitState.Get(window, _id, static () => new SliderState());
        st.Value = value;
        var focus = KitState.FocusHandle(window, cx, _id, "slider");
        focus.TabStop(!disabled);
        double keyStep = step > 0 ? step : (max - min) / 100;
        double page = _pageStep ?? Math.Max(keyStep, (max - min) / 10);
        if (step > 0) page = Math.Max(step, Math.Round(page / step) * step);
        var onChange = _onChange;

        void Set(double v, Window w, App app)
        {
            v = Normalize(v, min, max, step);
            if (v == st.Value) return;
            st.Value = v;
            onChange?.Invoke(v, w, app);
        }
        void FromPointer(Point p, Window w, App app)
        {
            if (st.Track.Bounds is not { } b) return;
            double f = vertical ? (b.Bottom - Thumb / 2 - p.Y) / Math.Max(1, b.Height - Thumb) : (p.X - b.Left - Thumb / 2) / Math.Max(1, b.Width - Thumb);
            if (rtl) f = 1 - f;
            Set(AtFraction(f, min, max, step), w, app);
        }

        // Position of the thumb along the track from its start edge (left, or top when vertical), 0..1.
        double frac = max > min ? (value - min) / (max - min) : 0;
        float along = (float)(vertical || rtl ? 1 - frac : frac);
        // The filled part runs from the minimum end to the thumb: from the start edge for left-to-right, else from the far end.
        bool fillFromStart = !vertical && !rtl;
        var root = Ui.Div().Id(_id).TrackFocus(focus).Relative().FlexShrink0()
            .Role(AccessibilityRole.Slider).AriaNumericValue(value, min, max, step > 0 ? step : null)
            .AriaOrientation(vertical ? AccessibilityOrientation.Vertical : AccessibilityOrientation.Horizontal)
            .AriaValue(_valueText?.Invoke(value) ?? value.ToString("0.###", CultureInfo.CurrentCulture)).AriaDisabled(disabled);
        if (_ariaLabel is not null) root.AriaLabel(_ariaLabel);
        if (vertical) root.W(Thumb + 4).H(_length ?? Length.Rems(10)); else root.H(Thumb + 4).W(_length ?? Length.Full);

        var bar = Ui.Div().Absolute().RoundedFull().Bg(c.Secondary).OverflowHidden();
        if (vertical) bar.Top(0).Bottom(0).W(Rail).Left((Thumb + 4 - Rail) / 2); else bar.Left(0).Right(0).H(Rail).Top((Thumb + 4 - Rail) / 2);
        // The fill lives in a box inset by the thumb's size at one end, so it ends at the thumb's edge.
        var fillBox = Ui.Div().Absolute();
        var fill = Ui.Div().Absolute().Bg(disabled ? c.MutedForeground : c.Primary);
        if (vertical) { fillBox.Left(0).Right(0).Top(Thumb).Bottom(0); fill.Left(0).Right(0).Bottom(0).H(Length.Fraction((float)frac)); }
        else if (fillFromStart) { fillBox.Top(0).Bottom(0).Left(0).Right(Thumb); fill.Top(0).Bottom(0).Left(0).W(Length.Fraction(along)); }
        else { fillBox.Top(0).Bottom(0).Left(Thumb).Right(0); fill.Top(0).Bottom(0).Right(0).W(Length.Fraction((float)frac)); }
        bar.Child(fillBox.Child(fill));

        // The thumb moves inside a box one thumb shorter than the track, so it never sticks out at the ends.
        var thumbBox = Ui.Div().Absolute();
        var thumb = Ui.Div().Absolute().Size(Thumb).RoundedFull().Bg(c.Background).Border(2).BorderColor(disabled ? c.MutedForeground : c.Primary);
        thumb.Style.BoxShadows = s_thumbShadow;
        if (vertical) { thumbBox.Left(2).Right(2).Top(0).Bottom(Thumb); thumb.Left(0).Top(Length.Fraction(along)); }
        else { thumbBox.Top(2).Bottom(2).Left(0).Right(Thumb); thumb.Top(0).Left(Length.Fraction(along)); }
        if (!disabled && focus.IsFocused(window) && window.LastInputWasKeyboard) thumb.Apply(KitStyle.FocusRing(t));
        root.Child(bar).Child(thumbBox.Child(thumb));

        if (disabled) return root.Opacity(0.5f).CursorNotAllowed().AnchoredBy(st.Track);
        root.CursorPointer()
            .OnMouseDown(MouseButton.Left, (e, w, app) =>
            {
                w.Focus(focus);
                st.Dragging = true;
                FromPointer(e.Position, w, app);
            })
            .OnAnyMouseMove((e, w, app) =>
            {
                if (!st.Dragging) return;
                if (e.PressedButton != MouseButton.Left) { st.Dragging = false; return; }
                FromPointer(e.Position, w, app);
            })
            .OnAnyMouseUp((_, _, _) => st.Dragging = false)
            .OnKeyDown((e, w, app) =>
            {
                var k = e.Keystroke;
                if (k.Modifiers.Any) return;
                double cur = st.Value;
                double? next = k.Key switch
                {
                    "up" => cur + keyStep,
                    "down" => cur - keyStep,
                    "right" => rtl ? cur - keyStep : cur + keyStep,
                    "left" => rtl ? cur + keyStep : cur - keyStep,
                    "pageup" => cur + page,
                    "pagedown" => cur - page,
                    "home" => min,
                    "end" => max,
                    _ => null,
                };
                if (next is not { } v) return;
                app.StopPropagation();
                Set(v, w, app);
            })
            .OnAccessibilityAction(AccessibilityAction.Increment, (w, app) => Set(st.Value + keyStep, w, app))
            .OnAccessibilityAction(AccessibilityAction.Decrement, (w, app) => Set(st.Value - keyStep, w, app));
        return root.AnchoredBy(st.Track);
    }

    // The thumb shadow is the same for every slider (elements only read it; never modify it).
    static readonly List<BoxShadow> s_thumbShadow = [new BoxShadow(new Rgba(0, 0, 0, 0.15f), new Point(0, 1), 2, 0)];
}
