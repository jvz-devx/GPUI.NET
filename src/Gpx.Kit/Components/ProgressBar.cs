// ProgressBar: determinate (a value in [min, max]) or indeterminate (null value: a segment sweeps along the track).
// The indeterminate sweep is drawn by a canvas from App.Now and advanced with Window.RefreshPaint, so each animation frame is
// a paint-only frame: no view renders and no layout runs. It honors App.ReduceMotion and stops when the bar is not painted.
using System.Globalization;
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>
/// A progress bar: <c>Kit.ProgressBar("upload", percent).AriaLabel("Uploading")</c> shows a value in the range (default 0 to
/// 100); <c>Kit.ProgressBar("sync", null)</c> shows an indeterminate bar for work of unknown length. It is not focusable and
/// takes no input.
/// </summary>
public sealed class ProgressBar : IRenderOnce
{
    readonly ElementId _id;
    readonly double? _value;
    double _min, _max = 100;
    bool _rtl;
    Length? _width;
    string? _ariaLabel;
    Func<double, string>? _valueText;

    /// <summary>How long one sweep of the indeterminate segment takes.</summary>
    internal static readonly TimeSpan SweepDuration = TimeSpan.FromSeconds(1.5);
    /// <summary>Delay between indeterminate animation frames (60 per second).</summary>
    internal static readonly TimeSpan FrameInterval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Element id of the bar's accessibility node and animation state, unique within the rendering view.</param>
    /// <param name="value">The progress, owned by the app: a value in the range (clamped to it; NaN counts as the minimum), or null
    /// for an indeterminate bar.</param>
    public ProgressBar(ElementId id, double? value) { _id = id; _value = value; }

    /// <summary>The range the value is in (default 0 to 100).</summary>
    /// <param name="min">The value of an empty bar.</param>
    /// <param name="max">The value of a full bar; equal to <paramref name="min"/> shows a full bar.</param>
    /// <returns>This bar, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A bound is NaN or infinite, or <paramref name="max"/> is below
    /// <paramref name="min"/>.</exception>
    public ProgressBar Range(double min, double max)
    {
        if (!double.IsFinite(min)) throw new ArgumentOutOfRangeException(nameof(min), min, "ProgressBar.Range needs a finite minimum.");
        if (!double.IsFinite(max) || max < min)
            throw new ArgumentOutOfRangeException(nameof(max), max, $"ProgressBar.Range needs a finite maximum of at least the minimum ({min}).");
        _min = min; _max = max; return this;
    }

    /// <summary>Fills the bar from the right, and sweeps the indeterminate segment right to left, for right-to-left layouts.</summary>
    /// <param name="rtl">True for right-to-left; false (the default) for left-to-right.</param>
    /// <returns>This bar, for chaining.</returns>
    public ProgressBar RightToLeft(bool rtl = true) { _rtl = rtl; return this; }
    /// <summary>The bar's width (default: the parent's full width).</summary>
    /// <param name="width">The width of the track.</param>
    /// <returns>This bar, for chaining.</returns>
    public ProgressBar Width(Length width) { _width = width; return this; }
    /// <summary>Name read by screen readers ("Uploading report.pdf").</summary>
    /// <param name="label">The accessible name.</param>
    /// <returns>This bar, for chaining.</returns>
    public ProgressBar AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>The value as screen readers announce it ("3 of 8 files"); default: the percentage of the range.</summary>
    /// <param name="format">Turns the clamped value into text. Not called for an indeterminate bar.</param>
    /// <returns>This bar, for chaining.</returns>
    public ProgressBar ValueText(Func<double, string> format) { _valueText = format; return this; }

    // Fraction of the track a determinate bar fills: 0..1, NaN as empty, an empty range as full.
    internal static double Fraction(double value, double min, double max)
    {
        if (double.IsNaN(value)) return 0;
        if (max <= min) return 1;
        return Math.Clamp((value - min) / (max - min), 0, 1);
    }

    // The indeterminate segment at a phase 0..1 of the sweep, as start and end fractions of the track (may extend past it).
    internal static (float Start, float End) Segment(double phase)
    {
        const float width = 0.4f;
        float start = (float)(phase * (1 + width)) - width;
        return (start, start + width);
    }

    sealed class SweepState { public bool Armed; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        bool rtl = _rtl;
        var track = Ui.Div().Id(_id).Relative().H(8).W(_width ?? Length.Full).FlexShrink0().RoundedFull().Bg(c.Secondary).OverflowHidden()
            .Role(AccessibilityRole.ProgressIndicator);
        if (_ariaLabel is not null) track.AriaLabel(_ariaLabel);
        if (_value is { } raw)
        {
            double v = double.IsNaN(raw) ? _min : Math.Clamp(raw, _min, _max);
            float f = (float)Fraction(raw, _min, _max);
            track.AriaNumericValue(v, _min, _max)
                .AriaValue(_valueText?.Invoke(v) ?? (f * 100).ToString("0", CultureInfo.CurrentCulture) + "%");
            var fill = Ui.Div().Absolute().Top(0).Bottom(0).W(Length.Fraction(f)).RoundedFull().Bg(c.Primary);
            if (rtl) fill.Right(0); else fill.Left(0);
            return track.Child(fill);
        }
        if (cx.ReduceMotion)
            return track.Child(Ui.Div().Absolute().Inset(0).RoundedFull().Bg(KitColor.Fade(c.Primary, 0.4f)));

        var st = KitState.Get(window, new ElementId(_id.ToString() + ":sweep"), () => new SweepState());
        var color = c.Primary;
        var sweep = Ui.Canvas<bool>((_, _, _) => true, (b, _, w, app) =>
        {
            double phase = app.Now.Ticks % SweepDuration.Ticks / (double)SweepDuration.Ticks;
            var (s, e) = Segment(phase);
            if (rtl) (s, e) = (1 - e, 1 - s);
            var seg = new Bounds(new Point(b.Left + s * b.Width, b.Top), new Size((e - s) * b.Width, b.Height));
            w.PaintQuad(new PaintQuad(seg, Corners.All(b.Height / 2), color, default, default));
            // Next frame: paint only. One pending timer per bar; it is not re-armed once the bar stops being painted.
            if (st.Armed || app.ReduceMotion) return;
            st.Armed = true;
            app.Spawn(async a =>
            {
                await a.BackgroundExecutor.Timer(FrameInterval);
                st.Armed = false;
                if (!w.IsClosed) w.RefreshPaint();
            });
        });
        sweep.Absolute().Inset(0);
        return track.Child(sweep);
    }
}
