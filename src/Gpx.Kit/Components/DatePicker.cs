// Calendar and DatePicker. Calendar is a month grid of days with the WAI-ARIA date grid keys: arrows by day and week, Home/End
// to the week's ends, PageUp/PageDown by month (with Shift by year), Enter/Space choose. The grid is one tab stop; the day
// with the keyboard cursor is its active descendant. DatePicker is a trigger button that opens a Calendar in a popover.
// Dates are Gregorian DateOnly values; day and month names and the first day of the week come from the current culture.
using System.Globalization;
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

// Date arithmetic that never throws: DateOnly.AddDays/AddMonths throw past 0001-01-01 and 9999-12-31, and every result is
// clamped to the calendar's range.
internal static class CalendarMath
{
    public static DateOnly Clamp(DateOnly d, DateOnly min, DateOnly max) => d < min ? min : d > max ? max : d;

    public static DateOnly AddDays(DateOnly d, long days, DateOnly min, DateOnly max) =>
        DateOnly.FromDayNumber((int)Math.Clamp(d.DayNumber + days, min.DayNumber, max.DayNumber));

    // The same day of the month months later (the month's last day when it is shorter), clamped to the range.
    public static DateOnly AddMonths(DateOnly d, int months, DateOnly min, DateOnly max)
    {
        long m = Math.Clamp((long)d.Year * 12 + d.Month - 1 + months, 12, 9999L * 12 + 11);
        int year = (int)(m / 12), month = (int)(m % 12) + 1;
        return Clamp(new DateOnly(year, month, Math.Min(d.Day, DateTime.DaysInMonth(year, month))), min, max);
    }

    // The day's column: 0 for firstDay.
    public static int Column(DateOnly d, DayOfWeek firstDay) => ((int)d.DayOfWeek - (int)firstDay + 7) % 7;

    public static DateOnly WeekStart(DateOnly d, DayOfWeek firstDay, DateOnly min, DateOnly max) => AddDays(d, -Column(d, firstDay), min, max);
    public static DateOnly WeekEnd(DateOnly d, DayOfWeek firstDay, DateOnly min, DateOnly max) => AddDays(d, 6 - Column(d, firstDay), min, max);

    // Names and formats from the current culture, with its Gregorian calendar when its default is another one (th-TH shows
    // Buddhist years otherwise, which would not match the grid); the invariant culture when it has none.
    [ThreadStatic] static (CultureInfo Culture, DateTimeFormatInfo Format)? t_format;
    public static DateTimeFormatInfo Format()
    {
        var culture = CultureInfo.CurrentCulture;
        if (t_format is { } f && ReferenceEquals(f.Culture, culture)) return f.Format;
        DateTimeFormatInfo format = culture.DateTimeFormat;
        if (format.Calendar is not GregorianCalendar)
        {
            var gregorian = culture.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault();
            if (gregorian is null) format = CultureInfo.InvariantCulture.DateTimeFormat;
            else { format = (DateTimeFormatInfo)format.Clone(); format.Calendar = gregorian; }
        }
        t_format = (culture, format);
        return format;
    }
}

/// <summary>
/// A month grid for choosing a day: <c>Kit.Calendar("due", due).Range(min, max).OnChange((d, w, cx) =&gt; ...)</c>.
/// The grid is one tab stop. Arrows move by day and week (Left and Right swap under <see cref="RightToLeft"/>), Home/End go to
/// the week's first and last day, PageUp/PageDown move a month and Shift+PageUp/PageDown a year, Enter or Space chooses the day.
/// The shown month is always the month of the day with the keyboard cursor.
/// </summary>
public sealed class Calendar : IRenderOnce
{
    sealed class CalendarState { public DateOnly Cursor; public bool Synced; public DateOnly? LastValue; }

    readonly ElementId _id;
    readonly DateOnly? _value;
    DateOnly _min = DateOnly.MinValue, _max = DateOnly.MaxValue;
    DateOnly? _today;
    DayOfWeek? _firstDay;
    bool _disabled, _rtl;
    string? _ariaLabel;
    Action<DateOnly, Window, App>? _onChange;
    FocusHandle? _focus;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Keys the retained cursor and the grid's focus; it must be unique within the rendering view.</param>
    /// <param name="value">The chosen day, owned by the app, or null for none. The cursor starts on it (or on today) and moves
    /// to it whenever the app passes a different value.</param>
    public Calendar(ElementId id, DateOnly? value) { _id = id; _value = value; }

    /// <summary>The days that can be chosen; the cursor never leaves them.</summary>
    /// <param name="min">The first day that can be chosen.</param>
    /// <param name="max">The last day that can be chosen.</param>
    /// <returns>This calendar, for chaining.</returns>
    /// <exception cref="ArgumentException">min is after max.</exception>
    public Calendar Range(DateOnly min, DateOnly max)
    {
        if (min > max) throw new ArgumentException($"The first day ({min:O}) is after the last ({max:O}).", nameof(min));
        _min = min; _max = max; return this;
    }
    /// <summary>The day marked as today, where the cursor starts without a value (default: the local date).</summary>
    /// <param name="today">Today's date; pass it to keep tests and snapshots stable.</param>
    /// <returns>This calendar, for chaining.</returns>
    public Calendar Today(DateOnly today) { _today = today; return this; }
    /// <summary>The weekday of the first column (default: the current culture's).</summary>
    /// <param name="day">The first day of the week.</param>
    /// <returns>This calendar, for chaining.</returns>
    public Calendar FirstDayOfWeek(DayOfWeek day) { _firstDay = day; return this; }
    /// <summary>Disables the calendar.</summary>
    /// <param name="disabled">True to dim it, drop the grid from the Tab order and ignore input; false re-enables it.</param>
    /// <returns>This calendar, for chaining.</returns>
    public Calendar Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Lays the week out right to left.</summary>
    /// <param name="rtl">True to put the first day of the week on the right, swap the month buttons and swap Left and Right.</param>
    /// <returns>This calendar, for chaining.</returns>
    public Calendar RightToLeft(bool rtl = true) { _rtl = rtl; return this; }
    /// <summary>Name read by screen readers for the calendar group ("Due date").</summary>
    /// <param name="label">The accessible name of the calendar; the grid is named after the shown month.</param>
    /// <returns>This calendar, for chaining.</returns>
    public Calendar AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Calendar OnChange(Func<DateOnly, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with the chosen day.</summary>
    /// <remarks>The value does not change by itself: store the day and pass it to the next render.</remarks>
    /// <param name="handler">Runs on the UI thread when a day in the range is clicked or chosen with Enter or Space (also the
    /// day already chosen), with the day, the window and the app. Not called while disabled. A later call replaces it.</param>
    /// <returns>This calendar, for chaining.</returns>
    public Calendar OnChange(Action<DateOnly, Window, App> handler) { _onChange = handler; return this; }

    // DatePicker passes the grid's handle so its popover can focus the grid when it opens.
    internal Calendar GridFocus(FocusHandle handle) { _focus = handle; return this; }

    sealed class ThemeStyles(KitTheme theme)
    {
        public readonly KitTheme Theme = theme;
        public readonly StyleRefinement FocusRing = KitStyle.FocusRing(theme)(new StyleRefinement());
        public readonly StyleRefinement Hover = new StyleRefinement().Bg(KitColor.Fade(theme.Colors.Accent, 0.6f));
    }

    [ThreadStatic] static ThemeStyles? t_styles;

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var st = KitState.Get(window, _id, () => new CalendarState());
        DateOnly min = _min, max = _max;
        var today = _today ?? DateOnly.FromDateTime(DateTime.Now);
        if (!st.Synced || st.LastValue != _value)
        {
            st.Synced = true;
            st.LastValue = _value;
            st.Cursor = _value ?? today;
        }
        st.Cursor = CalendarMath.Clamp(st.Cursor, min, max);
        var fmt = CalendarMath.Format();
        var firstDay = _firstDay ?? fmt.FirstDayOfWeek;
        bool disabled = _disabled, rtl = _rtl;
        var value = _value;
        var onChange = _onChange;
        string id = GlobalElementId.FromPath(_id).ToString();
        var focus = _focus ?? KitState.FocusHandle(window, cx, new ElementId(id + ":grid"), "calendar grid");
        if (_focus is not null) KitState.RegisterFocusable(focus);
        focus.TabStop(!disabled);
        bool focused = focus.IsFocused(window);
        var styles = t_styles is { } cached && ReferenceEquals(cached.Theme, t) ? cached : t_styles = new ThemeStyles(t);

        var cursor = st.Cursor;
        int year = cursor.Year, month = cursor.Month;
        var first = new DateOnly(year, month, 1);
        int days = DateTime.DaysInMonth(year, month);
        var monthName = first.ToString(fmt.YearMonthPattern, fmt);

        void Move(DateOnly to, Window w) { st.Cursor = CalendarMath.Clamp(to, min, max); w.Refresh(); }
        void Choose(DateOnly d, Window w, App app)
        {
            if (disabled || d < min || d > max) return;
            st.Cursor = d;
            w.Refresh();
            onChange?.Invoke(d, w, app);
        }

        // Header: previous month, the month's name, next month (mirrored right to left).
        bool hasPrev = first > min, hasNext = new DateOnly(year, month, days) < max;
        var prev = Kit.Button(rtl ? "›" : "‹").Id(new ElementId(id + ":prev")).Ghost().Small().AriaLabel("Previous month")
            .Disabled(disabled || !hasPrev).OnClick((_, w, _) => Move(CalendarMath.AddMonths(st.Cursor, -1, min, max), w));
        var next = Kit.Button(rtl ? "‹" : "›").Id(new ElementId(id + ":next")).Ghost().Small().AriaLabel("Next month")
            .Disabled(disabled || !hasNext).OnClick((_, w, _) => Move(CalendarMath.AddMonths(st.Cursor, 1, min, max), w));
        var title = Ui.Div().Id(new ElementId(id + ":month")).Role(AccessibilityRole.Heading).AriaLevel(2).AriaLabel(monthName)
            .AriaLive(AccessibilityLive.Polite).FontWeight(t.Typography.Medium).Child(monthName);
        var header = Ui.Div().Flex().ItemsCenter().JustifyBetween().Child(prev).Child(title).Child(next);
        if (rtl) header.FlexRowReverse(); else header.FlexRow();

        Div Row(int index)
        {
            var r = Ui.Div().Id(index).Flex().Role(AccessibilityRole.Row).AriaGridPosition(row: index);
            return rtl ? r.FlexRowReverse() : r.FlexRow();
        }
        var cell = Length.Rems(2.25f);

        var weekdays = Row(0);
        for (int col = 0; col < 7; col++)
        {
            var day = (DayOfWeek)(((int)firstDay + col) % 7);
            weekdays.Child(Ui.Div().Id(new ElementId(id + ":wd", col)).Role(AccessibilityRole.ColumnHeader).AriaLabel(fmt.GetDayName(day))
                .AriaGridPosition(row: 0, column: col).W(cell).H(Length.Rems(1.75f)).Flex().ItemsCenter().JustifyCenter()
                .TextSize(t.Typography.Xs).TextColor(c.MutedForeground).Child(fmt.GetShortestDayName(day)));
        }

        var grid = Ui.Div().Id(new ElementId(id + ":grid")).TrackFocus(focus).Role(AccessibilityRole.Grid).AriaLabel(monthName)
            .AriaDisabled(disabled).AriaGridSize(7, 7).Flex().FlexCol().Rounded(t.Radius.Md).Child(weekdays);
        // Six week rows for every month, so the calendar keeps its size; days of other months stay empty.
        int lead = CalendarMath.Column(first, firstDay);
        for (int week = 0; week < 6; week++)
        {
            var row = Row(week + 1);
            for (int col = 0; col < 7; col++)
            {
                int dayOfMonth = week * 7 + col - lead + 1;
                var box = Ui.Div().W(cell).H(cell).Flex().ItemsCenter().JustifyCenter();
                if (dayOfMonth < 1 || dayOfMonth > days) { row.Child(box); continue; }
                var d = new DateOnly(year, month, dayOfMonth);
                bool inRange = d >= min && d <= max;
                bool chosen = value == d, isCursor = d == cursor;
                box.Id(new ElementId(id + ":day", d.DayNumber)).Role(AccessibilityRole.Cell).AriaLabel(d.ToString(fmt.LongDatePattern, fmt))
                    .AriaSelected(chosen).AriaDisabled(disabled || !inRange).AriaActiveDescendantFor(focus, isCursor)
                    .AriaGridPosition(row: week + 1, column: col).Rounded(t.Radius.Md).TextSize(t.Typography.Sm)
                    .Border(2).BorderColor(Rgba.Transparent).Child(dayOfMonth.ToString(fmt));
                if (chosen) box.Bg(c.Primary).TextColor(c.PrimaryForeground);
                else if (d == today) box.Bg(c.Accent).TextColor(c.AccentForeground);
                if (!inRange) box.TextColor(c.MutedForeground).Opacity(0.5f);
                else if (!disabled)
                {
                    if (!chosen) box.Hover(styles.Hover);
                    box.CursorPointer()
                        .OnMouseDown(MouseButton.Left, (_, w, app) => { w.Focus(focus); Choose(d, w, app); })
                        .OnAccessibilityAction(AccessibilityAction.Click, (w, app) => { w.Focus(focus); Choose(d, w, app); });
                }
                if (isCursor && focused && window.LastInputWasKeyboard) box.BorderColor(c.Ring);
                row.Child(box);
            }
            grid.Child(row);
        }

        var root = Ui.Div().Id(_id).Role(AccessibilityRole.Group).AriaLabel(_ariaLabel ?? monthName).Flex().FlexCol().Gap(Length.Rems(0.5f))
            .SelfStart().Child(header).Child(grid);
        if (disabled) return root.Opacity(0.5f).CursorNotAllowed();
        grid.FocusVisible(styles.FocusRing).OnKeyDown((e, w, app) =>
        {
            var k = e.Keystroke;
            var m = k.Modifiers;
            if (m.Control || m.Alt || m.Platform || m.Function) return;
            bool paging = k.Key is "pageup" or "pagedown";
            if (m.Shift && !paging) return;
            var at = st.Cursor;
            DateOnly? to = k.Key switch
            {
                "left" => CalendarMath.AddDays(at, rtl ? 1 : -1, min, max),
                "right" => CalendarMath.AddDays(at, rtl ? -1 : 1, min, max),
                "up" => CalendarMath.AddDays(at, -7, min, max),
                "down" => CalendarMath.AddDays(at, 7, min, max),
                "home" => CalendarMath.WeekStart(at, firstDay, min, max),
                "end" => CalendarMath.WeekEnd(at, firstDay, min, max),
                "pageup" => CalendarMath.AddMonths(at, m.Shift ? -12 : -1, min, max),
                "pagedown" => CalendarMath.AddMonths(at, m.Shift ? 12 : 1, min, max),
                _ => null,
            };
            if (to is { } dest) { app.StopPropagation(); Move(dest, w); return; }
            if (k.Key is "enter" or "space") { app.StopPropagation(); Choose(at, w, app); }
        });
        return root;
    }
}

/// <summary>
/// A date field that opens a <see cref="Calendar"/> in a popover: <c>Kit.DatePicker("due", due).OnChange((d, w, cx) =&gt; ...)</c>.
/// Click, Enter, Space or Down on the trigger opens it with the keyboard cursor on the chosen day; choosing a day closes it and
/// returns focus to the trigger, as do Escape and a click outside. The calendar's keys are those of <see cref="Calendar"/>.
/// </summary>
public sealed class DatePicker : IRenderOnce
{
    sealed class PickerState { public bool Open; public readonly KitAnchor Anchor = new(); public FocusHandle? Grid; }

    readonly ElementId _id;
    readonly DateOnly? _value;
    DateOnly _min = DateOnly.MinValue, _max = DateOnly.MaxValue;
    DateOnly? _today;
    DayOfWeek? _firstDay;
    string _placeholder = "Pick a date";
    string? _format;
    Length? _width;
    bool _disabled, _rtl;
    string? _ariaLabel;
    Action<DateOnly, Window, App>? _onChange;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Keys the retained open state, the overlay and the calendar; the trigger's id is derived from it
    /// (<c>id + ":trigger"</c>), so it must be unique within the rendering view.</param>
    /// <param name="value">The chosen day, owned by the app, or null to show the <see cref="Placeholder"/>.</param>
    public DatePicker(ElementId id, DateOnly? value) { _id = id; _value = value; }

    /// <summary>The days that can be chosen.</summary>
    /// <param name="min">The first day that can be chosen.</param>
    /// <param name="max">The last day that can be chosen.</param>
    /// <returns>This date picker, for chaining.</returns>
    /// <exception cref="ArgumentException">min is after max.</exception>
    public DatePicker Range(DateOnly min, DateOnly max)
    {
        if (min > max) throw new ArgumentException($"The first day ({min:O}) is after the last ({max:O}).", nameof(min));
        _min = min; _max = max; return this;
    }
    /// <summary>The day marked as today, where the calendar opens without a value (default: the local date).</summary>
    /// <param name="today">Today's date.</param>
    /// <returns>This date picker, for chaining.</returns>
    public DatePicker Today(DateOnly today) { _today = today; return this; }
    /// <summary>The weekday of the calendar's first column (default: the current culture's).</summary>
    /// <param name="day">The first day of the week.</param>
    /// <returns>This date picker, for chaining.</returns>
    public DatePicker FirstDayOfWeek(DayOfWeek day) { _firstDay = day; return this; }
    /// <summary>Text shown when no day is chosen.</summary>
    /// <param name="text">The placeholder (default "Pick a date"), also exported as the accessible placeholder.</param>
    /// <returns>This date picker, for chaining.</returns>
    public DatePicker Placeholder(string text) { _placeholder = text; return this; }
    /// <summary>How the trigger shows the chosen day.</summary>
    /// <param name="format">A <see cref="DateOnly.ToString(string?, IFormatProvider?)"/> format (default: the current culture's
    /// long date pattern), with the current culture's Gregorian names.</param>
    /// <returns>This date picker, for chaining.</returns>
    public DatePicker Format(string format) { _format = format; return this; }
    /// <summary>A fixed trigger width. Without it the trigger is at least 12rem wide and grows to fit the date.</summary>
    /// <param name="width">The trigger's width; a date longer than it is cut off.</param>
    /// <returns>This date picker, for chaining.</returns>
    public DatePicker Width(Length width) { _width = width; return this; }
    /// <summary>Disables the control.</summary>
    /// <param name="disabled">True to dim the trigger, ignore clicks on it and drop it from the Tab order; false re-enables.</param>
    /// <returns>This date picker, for chaining.</returns>
    public DatePicker Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Lays the trigger and the calendar out right to left.</summary>
    /// <param name="rtl">True for a right-to-left calendar (see <see cref="Calendar.RightToLeft"/>) and trigger.</param>
    /// <returns>This date picker, for chaining.</returns>
    public DatePicker RightToLeft(bool rtl = true) { _rtl = rtl; return this; }
    /// <summary>Name read by screen readers ("Due date"); the chosen day is announced as the value.</summary>
    /// <param name="label">The accessible name of the trigger and of the popover.</param>
    /// <returns>This date picker, for chaining.</returns>
    public DatePicker AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public DatePicker OnChange(Func<DateOnly, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with the chosen day.</summary>
    /// <remarks>The value does not change by itself: store the day and pass it to the next render. The popover closes before
    /// the handler runs.</remarks>
    /// <param name="handler">Runs on the UI thread when a day in the range is clicked or chosen with Enter or Space in the open
    /// calendar, with the day, the window and the app. A later call replaces it.</param>
    /// <returns>This date picker, for chaining.</returns>
    public DatePicker OnChange(Action<DateOnly, Window, App> handler) { _onChange = handler; return this; }

    sealed class ThemeStyles(KitTheme theme)
    {
        public readonly KitTheme Theme = theme;
        public readonly StyleRefinement FocusRing = KitStyle.FocusRing(theme)(new StyleRefinement());
    }

    [ThreadStatic] static ThemeStyles? t_styles;

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var st = KitState.Get(window, _id, () => new PickerState());
        st.Grid ??= cx.FocusHandle();
        var fmt = CalendarMath.Format();
        var text = _value is { } v ? v.ToString(_format ?? fmt.LongDatePattern, fmt) : null;
        bool disabled = _disabled;
        if (disabled) st.Open = false;
        void Set(bool open, Window w) { st.Open = open; w.Refresh(); }

        var trigger = Ui.Div().Pressable(window, cx, new ElementId(GlobalElementId.FromPath(_id) + ":trigger"), (_, w, _) => Set(!st.Open, w), disabled)
            .Flex().ItemsCenter().JustifyBetween().Gap(8).H(t.ControlHeight ?? KitStyle.Height(KitSize.Medium)).Px(Length.Rems(0.75f))
            .Rounded(t.Radius.Md).Border(1).BorderColor(c.Input).TextSize(t.Typography.Sm).WhitespaceNowrap().OverflowHidden()
            .TextColor(text is null ? c.MutedForeground : c.Foreground)
            .Child(Ui.Div().MinW(Length.Px(0)).OverflowHidden().Child(text ?? _placeholder))
            .Child(Ui.Div().TextColor(c.MutedForeground).TextSize(Length.Rems(0.625f)).Child("▾"))
            .Role(AccessibilityRole.Button).AriaLabel(_ariaLabel ?? "Date").AriaValue(text ?? "").AriaExpanded(st.Open).AriaDisabled(disabled)
            .OnKeyDown((e, w, app) =>
            {
                if (disabled || st.Open || e.Keystroke.Modifiers.Any || e.Keystroke.Key != "down") return;
                app.StopPropagation();
                Set(true, w);
            });
        if (_rtl) trigger.FlexRowReverse(); else trigger.FlexRow();
        // The long date pattern needs about 16rem; a fixed 12rem would cut it off.
        if (_width is { } width) trigger.W(width); else trigger.MinW(Length.Rems(12)).FlexNone().SelfStart();
        if (text is null) trigger.AriaPlaceholder(_placeholder);
        if (disabled) trigger.Opacity(0.5f).CursorNotAllowed();
        else
        {
            var styles = t_styles is { } cached && ReferenceEquals(cached.Theme, t) ? cached : t_styles = new ThemeStyles(t);
            trigger.FocusVisible(styles.FocusRing);
        }

        if (st.Open)
        {
            var id = _id;
            var label = _ariaLabel ?? "Choose date";
            var calendar = new Calendar(new ElementId(id.ToString() + ":calendar"), _value).Range(_min, _max).RightToLeft(_rtl)
                .AriaLabel(label).GridFocus(st.Grid);
            if (_today is { } today) calendar.Today(today);
            if (_firstDay is { } firstDay) calendar.FirstDayOfWeek(firstDay);
            var onChange = _onChange;
            calendar.OnChange((d, w, app) => { Set(false, w); onChange?.Invoke(d, w, app); });
            OverlayRequest? req = null;
            req = Overlays.Request(window, new OverlayRequest
            {
                Key = id,
                Anchor = st.Anchor,
                Side = OverlaySide.Bottom,
                Align = _rtl ? OverlayAlign.End : OverlayAlign.Start,
                Gap = 6,
                Build = (w, app) =>
                {
                    var panel = KitStyle.PopoverSurface(Ui.Div(), app.KitTheme()).Occlude().P(Length.Rems(0.75f))
                        .Id(new ElementId(id.ToString() + ":popover")).Role(AccessibilityRole.Dialog).AriaLabel(label)
                        .DismissableLayer((_, w2, _) => Set(false, w2), layerIndex: req!.Index, ignore: p => st.Anchor.Bounds?.Contains(p) == true)
                        .Child(calendar);
                    return new FocusScope(new ElementId(id.ToString() + ":scope"), panel).AutoFocus().InitialFocus(st.Grid).Restore();
                },
            });
        }
        return trigger.AnchoredBy(st.Anchor);
    }
}
