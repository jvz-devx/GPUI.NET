// NumericUpDown: a number field with step buttons (the WAI-ARIA spin button keyboard). Typing edits the text; Enter, Tab
// away or a step commits it. App-owned value: the field only reports values inside the range, rounded to its decimals.
using System.Globalization;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Styling;

namespace Gpx.ComponentKit;

/// <summary>Spin button actions, bound in the "KitNumericUpDown &gt; TextInput" context.</summary>
public static class NumericUpDownActions
{
    /// <summary>Add one step.</summary>
    public sealed record Increment : IAction { /// <inheritdoc/>
        public string Name => "kit::NumericIncrement"; }
    /// <summary>Subtract one step.</summary>
    public sealed record Decrement : IAction { /// <inheritdoc/>
        public string Name => "kit::NumericDecrement"; }
    /// <summary>Add one page step.</summary>
    public sealed record IncrementPage : IAction { /// <inheritdoc/>
        public string Name => "kit::NumericIncrementPage"; }
    /// <summary>Subtract one page step.</summary>
    public sealed record DecrementPage : IAction { /// <inheritdoc/>
        public string Name => "kit::NumericDecrementPage"; }
    /// <summary>Set the minimum of the range (with no range set, the key moves the caret instead).</summary>
    public sealed record ToMinimum : IAction { /// <inheritdoc/>
        public string Name => "kit::NumericToMinimum"; }
    /// <summary>Set the maximum of the range (with no range set, the key moves the caret instead).</summary>
    public sealed record ToMaximum : IAction { /// <inheritdoc/>
        public string Name => "kit::NumericToMaximum"; }
    /// <summary>Commit the typed text.</summary>
    public sealed record Commit : IAction { /// <inheritdoc/>
        public string Name => "kit::NumericCommit"; }
    /// <summary>Throw the typed text away and show the value again.</summary>
    public sealed record Revert : IAction { /// <inheritdoc/>
        public string Name => "kit::NumericRevert"; }

    sealed class Marker;

    const string Ctx = "KitNumericUpDown > TextInput";

    /// <summary>The default bindings: up, down, pageup, pagedown, home, end, enter and escape in the "KitNumericUpDown &gt; TextInput"
    /// context.</summary>
    public static IReadOnlyList<KeyBinding> DefaultBindings { get; } =
    [
        new("up", new Increment(), Ctx), new("down", new Decrement(), Ctx),
        new("pageup", new IncrementPage(), Ctx), new("pagedown", new DecrementPage(), Ctx),
        new("home", new ToMinimum(), Ctx), new("end", new ToMaximum(), Ctx),
        new("enter", new Commit(), Ctx), new("escape", new Revert(), Ctx),
    ];

    /// <summary>Always binds <paramref name="bindings"/> (after TextInput's own bindings, so they win) and marks the defaults as
    /// installed, so <see cref="EnsureBindings"/> does not add <see cref="DefaultBindings"/> on top.</summary>
    /// <param name="cx">The app.</param>
    /// <param name="bindings">The bindings to use instead of <see cref="DefaultBindings"/>.</param>
    public static void UseBindings(App cx, IReadOnlyList<KeyBinding> bindings)
    {
        TextInputActions.EnsureBindings(cx);
        cx.SetGlobal(new Marker());
        cx.BindKeys(bindings);
    }

    /// <summary>Binds <see cref="DefaultBindings"/> once per app (after TextInput's own bindings, so they win).</summary>
    /// <param name="cx">The app.</param>
    public static void EnsureBindings(App cx)
    {
        if (cx.HasGlobal<Marker>()) return;
        UseBindings(cx, DefaultBindings);
    }
}

/// <summary>
/// A number field with − and + buttons and an app-owned value: <c>Kit.NumericUpDown("qty", qty).Range(1, 99).AriaLabel("Quantity")
/// .OnChange((v, w, cx) =&gt; ...)</c>. Up and Down add and subtract a step, Page Up and Page Down a page step, and with a
/// <see cref="Range"/> set, Home and End go to its minimum and maximum. Holding a step button repeats the step. Typed text is
/// committed by Enter, by leaving the field and before a step; text that is not a number is thrown away, and Escape throws
/// the typing away.
/// </summary>
public sealed class NumericUpDown : IRenderOnce
{
    // Kit disposes this state after the first frame that omits the field. A late timer or deferred update must not touch
    // the released input.
    sealed class NumericState : IDisposable
    {
        public Entity<TextInput>? Input;
        public App? Owner;
        public IDisposable? FocusOut, Activation;
        public double Value = double.NaN;
        // The text the field last wrote to the input; a different text is the user's typing.
        public string Synced = "";
        public Action<Window, App>? CommitTyped;
        public bool Disposed;
        // Hold-to-repeat on a step button: the step of the current render (null while disabled), and a counter that ends a
        // running repeat when it changes (release, a new press, a bound reached, dispose).
        public Func<bool, Window, App, bool>? RepeatStep;
        public int RepeatEpoch;

        public void Dispose()
        {
            if (Disposed) return;
            Disposed = true;
            RepeatEpoch++;
            CommitTyped = null;
            RepeatStep = null;
            FocusOut?.Dispose();
            FocusOut = null;
            Activation?.Dispose();
            Activation = null;
            if (Input is { IsReleased: false } input && Owner is { } owner) input.Release(owner);
        }
    }

    readonly ElementId _id;
    readonly double _value;
    double _min = double.MinValue, _max = double.MaxValue, _step = 1;
    bool _hasRange;
    double? _pageStep;
    int? _decimals;
    bool _disabled;
    string? _ariaLabel;
    Length? _width;
    Action<double, Window, App>? _onChange;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Element id; keys the retained text input, so it must be unique among the Kit controls of the rendering
    /// view (two fields with one id would share their text).</param>
    /// <param name="value">The current value, owned by the app. A value outside the range shows clamped; NaN shows the minimum
    /// of the range, or 0 when 0 is inside it.</param>
    public NumericUpDown(ElementId id, double value) { _id = id; _value = value; }

    /// <summary>The range of values (default: any finite number).</summary>
    /// <param name="min">The smallest value.</param>
    /// <param name="max">The largest value.</param>
    /// <returns>This field, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A bound is NaN or infinite, or <paramref name="max"/> is below
    /// <paramref name="min"/>.</exception>
    public NumericUpDown Range(double min, double max)
    {
        if (!double.IsFinite(min)) throw new ArgumentOutOfRangeException(nameof(min), min, "The minimum must be a finite number.");
        if (!double.IsFinite(max) || max < min) throw new ArgumentOutOfRangeException(nameof(max), max, "The maximum must be a finite number not below the minimum.");
        _min = min; _max = max; _hasRange = true; return this;
    }
    /// <summary>How much Up, Down and the buttons change the value (default 1). Unless <see cref="Decimals"/> is set, the field
    /// shows as many decimals as the step and the range bounds have: a step of 0.25 shows two.</summary>
    /// <param name="step">A positive finite number.</param>
    /// <returns>This field, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is not a positive finite number.</exception>
    public NumericUpDown Step(double step)
    {
        if (!(step > 0) || !double.IsFinite(step)) throw new ArgumentOutOfRangeException(nameof(step), step, "The step must be a positive finite number.");
        _step = step; return this;
    }
    /// <summary>How much Page Up and Page Down change the value (default ten steps).</summary>
    /// <param name="step">A positive finite number.</param>
    /// <returns>This field, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is not a positive finite number.</exception>
    public NumericUpDown PageStep(double step)
    {
        if (!(step > 0) || !double.IsFinite(step)) throw new ArgumentOutOfRangeException(nameof(step), step, "The page step must be a positive finite number.");
        _pageStep = step; return this;
    }
    /// <summary>Number of decimals shown and kept (default: as many as the step and the range bounds have). Typed values are
    /// rounded to it, staying inside the range.</summary>
    /// <param name="decimals">0 to 10.</param>
    /// <returns>This field, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="decimals"/> is outside 0 to 10.</exception>
    public NumericUpDown Decimals(int decimals)
    {
        if (decimals is < 0 or > 10) throw new ArgumentOutOfRangeException(nameof(decimals), decimals, "Decimals must be 0 to 10.");
        _decimals = decimals; return this;
    }
    /// <summary>Width of the field (default 8 rem).</summary>
    /// <param name="width">The width, buttons included.</param>
    /// <returns>This field, for chaining.</returns>
    public NumericUpDown Width(Length width) { _width = width; return this; }
    /// <summary>Disabled: ignores input, skipped by Tab, dimmed.</summary>
    /// <param name="disabled">True to disable; false re-enables.</param>
    /// <returns>This field, for chaining.</returns>
    public NumericUpDown Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>The accessible name of the field; the buttons are named "Increase …" and "Decrease …" after it.</summary>
    /// <param name="label">The name, such as "Quantity".</param>
    /// <returns>This field, for chaining.</returns>
    public NumericUpDown AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public NumericUpDown OnChange(Func<double, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with a new value.</summary>
    /// <remarks>The field does not change by itself: store the value the handler receives and pass it to the next render.</remarks>
    /// <param name="handler">Runs on the UI thread with the new value (inside the range, rounded to the decimals), the window
    /// and the app, after a step key, a button click, or committed text that changes the value. Not called while disabled.
    /// A later call replaces it.</param>
    /// <returns>This field, for chaining.</returns>
    public NumericUpDown OnChange(Action<double, Window, App> handler) { _onChange = handler; return this; }

    internal static int StepDecimals(double step)
    {
        for (int d = 0; d <= 10; d++)
            if (Math.Abs(step * Math.Pow(10, d) - Math.Round(step * Math.Pow(10, d))) < 1e-9 * Math.Max(1, step * Math.Pow(10, d))) return d;
        return 10;
    }

    /// <summary>Decimals shown when <see cref="Decimals"/> is not set: enough for the step and both bounds.</summary>
    internal static int DefaultDecimals(double step, double min, double max) =>
        Math.Max(StepDecimals(step), Math.Max(StepDecimals(Math.Abs(min)), StepDecimals(Math.Abs(max))));

    /// <summary>The value the field shows and reports for v: inside [min, max] and rounded to the decimals. NaN gives the
    /// value nearest 0.</summary>
    internal static double Normalize(double v, double min, double max, int decimals)
    {
        if (double.IsNaN(v)) v = 0;
        v = Math.Clamp(v, min, max);
        double r = Math.Round(v, decimals, MidpointRounding.AwayFromZero);
        // Rounding may step past a bound that has more decimals than shown: take the nearest shown value inside instead,
        // and the bound itself when there is none.
        double p = Math.Pow(10, decimals);
        if (r < min) r = Math.Ceiling(Math.Round(min * p, 6)) / p;
        if (r > max) r = Math.Floor(Math.Round(max * p, 6)) / p;
        if (r < min || r > max) r = v;
        return r == 0 ? 0 : r;   // no "-0"
    }

    internal static string Format(double v, int decimals) => v.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentCulture);

    /// <summary>Reads typed text in the current culture. Group separators count only in the places the culture puts them
    /// ("1.500,25" in de-DE, "1,000" in en-US). A '.' typed in a culture whose decimal separator is something else, where it
    /// is no valid grouping ("1.5" in de-DE), is the decimal point. A lone separator in another position is no number, so a
    /// misread separator never multiplies the value by 10 or 1000.</summary>
    internal static bool TryParse(string text, out double v)
    {
        var culture = CultureInfo.CurrentCulture;
        var nf = culture.NumberFormat;
        var s = text.Trim();
        if (double.TryParse(s, NumberStyles.Float, culture, out v)) return double.IsFinite(v);
        if (WithoutGroups(s, nf) is { } plain && double.TryParse(plain, NumberStyles.Float, culture, out v)) return double.IsFinite(v);
        if (nf.NumberDecimalSeparator != "." && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return double.IsFinite(v);
        v = 0;
        return false;
    }

    // s with its group separators removed when they sit exactly where nf groups digits (sizes from NumberGroupSizes, the last
    // repeating; a 0 ends grouping), else null. A space-like group separator also matches a typed space or no-break space.
    static string? WithoutGroups(string s, NumberFormatInfo nf)
    {
        string group = nf.NumberGroupSeparator;
        if (group.Length == 0) return null;
        if (group.Length == 1 && char.IsWhiteSpace(group[0]))
            s = s.Replace(' ', group[0]).Replace('\u00A0', group[0]).Replace('\u202F', group[0]);
        if (!s.Contains(group, StringComparison.Ordinal)) return null;
        // The integer part: after an optional sign, up to the decimal separator or the exponent.
        int start = s.StartsWith(nf.NegativeSign, StringComparison.Ordinal) ? nf.NegativeSign.Length
            : s.StartsWith(nf.PositiveSign, StringComparison.Ordinal) ? nf.PositiveSign.Length : 0;
        int end = s.IndexOf(nf.NumberDecimalSeparator, start, StringComparison.Ordinal);
        if (end < 0) end = s.IndexOfAny(['e', 'E'], start);
        if (end < 0) end = s.Length;
        if (s.IndexOf(group, end, StringComparison.Ordinal) >= 0) return null;   // a group separator in the fraction or exponent
        var parts = s[start..end].Split(group);
        var sizes = nf.NumberGroupSizes;
        for (int i = parts.Length - 1, k = 0; i >= 1; i--, k = Math.Min(k + 1, sizes.Length - 1))
            if (sizes.Length == 0 || sizes[k] == 0 || parts[i].Length != sizes[k] || !parts[i].All(char.IsAsciiDigit)) return null;
        int lead = sizes.Length == 0 ? 0 : sizes[Math.Min(parts.Length - 1, sizes.Length - 1)];
        // A terminal zero leaves all remaining digits in a single ungrouped prefix.
        if (parts[0].Length is 0 || (lead != 0 && parts[0].Length > lead) || !parts[0].All(char.IsAsciiDigit)) return null;
        return s[..start] + string.Concat(parts) + s[end..];
    }

    sealed class ThemeStyles(KitTheme theme)
    {
        public readonly KitTheme Theme = theme;
        public readonly StyleRefinement Hover = new StyleRefinement().Bg(theme.Colors.Accent);
    }

    [ThreadStatic] static ThemeStyles? t_styles;

    // Hold-to-repeat timing of the step buttons, close to the usual keyboard repeat defaults.
    static readonly TimeSpan RepeatDelay = TimeSpan.FromMilliseconds(400), RepeatInterval = TimeSpan.FromMilliseconds(60);

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        NumericUpDownActions.EnsureBindings(cx);
        var t = cx.KitTheme();
        var c = t.Colors;
        double min = _min, max = _max, step = _step, page = _pageStep ?? 10 * _step;
        int decimals = _decimals ?? DefaultDecimals(step, min, max);
        bool disabled = _disabled;
        double value = Normalize(_value, min, max, decimals);
        var onChange = _onChange;
        var st = KitState.Get(window, _id, static () => new NumericState());
        if (st.Input is null) { st.Synced = Format(value, decimals); st.Input = TextInput.New(cx, st.Synced); st.Owner = cx; }
        var input = st.Input;
        st.Value = value;
        var ti = input.Read(cx);
        ti.AccessibleLabel = _ariaLabel;
        ti.AccessibleDisabled = disabled;
        var handle = ti.FocusHandle;
        handle.TabStop(!disabled);
        if (disabled && handle.IsFocused(window)) cx.Defer(_ => window.Blur());
        if (!disabled) KitState.RegisterFocusable(handle);
        bool focused = handle.IsFocused(window);
        string text = Format(value, decimals);
        // Show the app's value, unless the user is typing in the field. A value the app did not take is replaced too.
        bool typing = focused && ti.Text != st.Synced;
        if (!typing && ti.Text != text) { st.Synced = text; cx.Defer(app => { if (!st.Disposed) input.Update(app, (x, c2) => x.SetText(text, c2)); }); }

        void Show(string shown, App app)
        {
            st.Synced = shown;
            if (input.Read(app).Text != shown) input.Update(app, (x, c2) => x.SetText(shown, c2));
        }

        void Report(double v, Window w, App app)
        {
            v = Normalize(v, min, max, decimals);
            Show(Format(v, decimals), app);
            if (v == st.Value) return;
            st.Value = v;
            onChange?.Invoke(v, w, app);
        }
        // Commits typed text; returns the value to step from.
        double CommitTyped(Window w, App app)
        {
            var typed = input.Read(app).Text;
            if (typed == st.Synced) return st.Value;
            if (TryParse(typed, out var v)) Report(v, w, app);
            else Show(Format(st.Value, decimals), app);
            return st.Value;
        }
        void StepBy(double delta, Window w, App app)
        {
            if (disabled) return;
            double from = CommitTyped(w, app);
            Report(from + delta, w, app);
        }
        st.CommitTyped = disabled ? null : (w, app) => CommitTyped(w, app);
        st.FocusOut ??= window.OnFocusOut(handle, cx, (_, w, app) => st.CommitTyped?.Invoke(w, app));
        // Use the latest step and bounds even if the app changes them during a press. Rounding can make the last
        // reachable value fall short of the bound, or make a step too small to change the value at all.
        st.RepeatStep = disabled ? null : (increase, w, app) =>
        {
            double delta = increase ? step : -step;
            if (Normalize(st.Value + delta, min, max, decimals) == st.Value) return false;
            StepBy(delta, w, app);
            return true;
        };
        if (disabled) st.RepeatEpoch++;

        // A press steps at once; held, it steps again after RepeatDelay and then every RepeatInterval. The repeat ends on
        // release (anywhere), at the bound it steps toward, when the window deactivates, or when the field is disabled or gone.
        void Press(double delta, Window w, App app)
        {
            // A deactivate/reactivate pair can fit between ticks, with the mouse released in another app.
            st.Activation ??= w.ObserveActivation((win, _) => { if (!win.IsActive) st.RepeatEpoch++; });
            int epoch = ++st.RepeatEpoch;
            StepBy(delta, w, app);
            app.Spawn(async a =>
            {
                await a.BackgroundExecutor.Timer(RepeatDelay);
                while (st.RepeatEpoch == epoch && !w.IsClosed && w.IsActive && st.RepeatStep?.Invoke(delta > 0, w, a) == true)
                    await a.BackgroundExecutor.Timer(RepeatInterval);
            });
        }

        Div Button(string glyph, string name, double delta, bool enabled)
        {
            var b = Ui.Div().Id(new ElementId(_id.ToString() + (delta > 0 ? ":inc" : ":dec")))
                .W(Length.Rems(1.75f)).FlexShrink0().Flex().ItemsCenter().JustifyCenter().BorderL(1).BorderColor(c.Input)
                .TextColor(enabled ? c.Foreground : c.MutedForeground).Child(glyph)
                .Role(AccessibilityRole.Button).AriaLabel(_ariaLabel is { } l ? name + " " + l : name).AriaDisabled(!enabled);
            if (!enabled) return b;
            var styles = t_styles is { } cached && ReferenceEquals(cached.Theme, t) ? cached : t_styles = new ThemeStyles(t);
            // The mouse steps on press (and repeats while held); keyboard and accessibility clicks have no press, so they step on click.
            return b.CursorPointer().Hover(styles.Hover)
                .OnMouseDown(MouseButton.Left, (_, w, app) => Press(delta, w, app))
                .OnClick((e, w, app) => { if (e.Down is null) StepBy(delta, w, app); });
        }

        var field = Ui.Div().Id(new ElementId(_id.ToString() + ":field")).Flex().FlexRow().ItemsCenter().Px(Length.Rems(0.5f))
            .FlexGrow(1).MinW(0).TextSize(t.Typography.Sm).Child(input);
        if (!disabled) field.OnMouseDown(MouseButton.Left, (_, w, _) => handle.Focus(w));
        var root = Ui.Div().Id(_id).KeyContext("KitNumericUpDown").Flex().FlexRow().FlexShrink0().W(_width ?? Length.Rems(8))
            .H(Length.Rems(2.25f)).Rounded(t.Radius.Md).Border(1).BorderColor(c.Input).OverflowHidden().Bg(c.Background)
            // WAI-ARIA spin button: the value, with the range only when one is set (no ±1.8e308 bounds), and Increment/Decrement.
            .Role(AccessibilityRole.SpinButton).AriaLabel(_ariaLabel ?? "Number").AriaValue(Format(value, decimals)).AriaDisabled(disabled)
            .AriaNumericValue(value, _hasRange ? min : null, _hasRange ? max : null, step)
            .Child(field)
            .Child(Button("−", "Decrease", -step, !disabled && value > min))
            .Child(Button("+", "Increase", step, !disabled && value < max));
        if (disabled)
            return root.Relative().Opacity(0.5f).Child(Ui.Div().Id("kit-numeric-block").Absolute().Inset(0).Occlude().CursorNotAllowed());
        if (focused) root.Apply(KitStyle.FocusRing(t));
        bool hasRange = _hasRange;
        return root
            // Any release ends a held step button's repeat: over the field (capture, so no child can stop it) or outside it.
            .CaptureAnyMouseUp((_, _, _) => st.RepeatEpoch++)
            .OnMouseUpOut((_, _, _) => st.RepeatEpoch++)
            .OnAccessibilityAction(AccessibilityAction.Increment, (w, app) => StepBy(step, w, app))
            .OnAccessibilityAction(AccessibilityAction.Decrement, (w, app) => StepBy(-step, w, app))
            .OnAction<NumericUpDownActions.Increment>((_, w, app) => StepBy(step, w, app))
            .OnAction<NumericUpDownActions.Decrement>((_, w, app) => StepBy(-step, w, app))
            .OnAction<NumericUpDownActions.IncrementPage>((_, w, app) => StepBy(page, w, app))
            .OnAction<NumericUpDownActions.DecrementPage>((_, w, app) => StepBy(-page, w, app))
            // WAI-ARIA spin button: Home and End set the minimum and maximum. With no range set they would be ±1.8e308, so the
            // keys go on to the text input and move the caret.
            .OnAction<NumericUpDownActions.ToMinimum>((_, w, app) => { if (hasRange) Report(min, w, app); else app.Propagate(); })
            .OnAction<NumericUpDownActions.ToMaximum>((_, w, app) => { if (hasRange) Report(max, w, app); else app.Propagate(); })
            // With nothing typed, Enter and Escape go on to the enclosing form, dialog or popover.
            .OnAction<NumericUpDownActions.Commit>((_, w, app) => { if (input.Read(app).Text == st.Synced) app.Propagate(); else CommitTyped(w, app); })
            .OnAction<NumericUpDownActions.Revert>((_, _, app) =>
            {
                if (input.Read(app).Text == st.Synced) app.Propagate();
                else Show(Format(st.Value, decimals), app);
            });
    }
}
