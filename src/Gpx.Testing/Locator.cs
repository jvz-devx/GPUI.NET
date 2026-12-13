// Locators: lazy, re-resolved on every attempt against the current frame's accessibility tree.
using System.Text.RegularExpressions;

namespace Gpx.Testing;

/// <summary>Which state <see cref="Locator.WaitFor"/> waits for.</summary>
public enum LocatorState
{
    /// <summary>Exactly one element matches.</summary>
    Attached,
    /// <summary>No element matches.</summary>
    Detached,
    /// <summary>Exactly one element matches and part of it is visible.</summary>
    Visible,
    /// <summary>No element matches, or the one match is not visible.</summary>
    Hidden,
}

/// <summary>
/// Finds elements in the window's accessibility tree, like a Playwright locator but over Gpx semantics (role, accessible name,
/// value, test id). A locator is a query, not a handle: it resolves again on every attempt, so it follows the UI as it changes.
/// Scope with chaining (<c>dialog.GetByRole(...)</c>), pick with <see cref="Nth"/>/<see cref="First"/>/<see cref="Last"/>,
/// narrow with <see cref="Filter"/>. Actions and assertions are strict: they need exactly one match and otherwise fail with
/// the candidates listed.
/// <code>
/// var palette = ui.GetByRole(AccessibilityRole.Dialog, "Command palette");
/// palette.GetByRole(AccessibilityRole.ListItem, "Show orders").Click();
/// ui.Expect(palette).ToBeHidden();
/// </code>
/// Only elements with both <c>.Id(...)</c> and <c>.Role(...)</c> are in the tree (see docs/TESTING.md).
/// </summary>
public sealed class Locator
{
    readonly Locator? _parent;
    readonly string _step;
    readonly string? _testId;
    readonly Func<UiFrame, List<int>?, List<int>> _apply;

    // role: the role every match has (a GetByRole step), or narrows: the step keeps a subset of its parent's matches (Nth, Filter).
    internal Locator(UiSession session, Locator? parent, string step, Func<UiFrame, List<int>?, List<int>> apply, string? testId = null,
        AccessibilityRole? role = null, bool narrows = false)
    {
        session.ThrowIfDisposed();
        Session = session; _parent = parent; _step = step; _apply = apply; _testId = testId;
        Role = narrows ? parent?.Role : role;
    }

    /// <summary>The role every match has, when the query fixes one (diagnostics list near misses with it).</summary>
    internal AccessibilityRole? Role { get; }

    internal IEnumerable<string> RequestedTestIds()
    {
        for (Locator? step = this; step is not null; step = step._parent)
            if (step._testId is { } testId) yield return testId;
    }

    /// <summary>The session the locator belongs to.</summary>
    public UiSession Session { get; }

    /// <summary>Readable query, e.g. <c>GetByRole(Dialog, "Command palette") &gt;&gt; GetByRole(ListItem, "Show orders")</c>.</summary>
    public string Description => _parent is null ? _step : _parent.Description + " >> " + _step;

    /// <inheritdoc/>
    public override string ToString() => Description;

    /// <summary>Node indices matched in frame (tree order). rootScope replaces the document root (used by Filter(has:)).</summary>
    internal List<int> Resolve(UiFrame frame, List<int>? rootScope = null)
        => _apply(frame, _parent is null ? rootScope : _parent.Resolve(frame, rootScope));

    /// <summary>All matches in the current frame (no waiting).</summary>
    /// <returns>The matches in tree order; empty when none match.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public IReadOnlyList<UiElement> All()
    {
        var f = Session.Frame();
        return Resolve(f).Select(f.Element).ToArray();
    }

    /// <summary>Number of matches in the current frame (no waiting).</summary>
    /// <returns>The number of matches in a freshly drawn frame.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public int Count() => Resolve(Session.Frame()).Count;

    /// <summary>The single match in the current frame, without waiting. Throws <see cref="LocatorException"/> on 0 or &gt;1 matches.</summary>
    /// <returns>A snapshot of the one matching element; it does not update.</returns>
    /// <exception cref="LocatorException">No element or more than one element matches; the message lists the candidates.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public UiElement Element()
    {
        var f = Session.Frame();
        var m = Resolve(f);
        if (m.Count != 1) throw new LocatorException(Diagnostics.Strict(this, f, m, "Element()"));
        return f.Element(m[0]);
    }

    /// <summary>True when exactly one element matches and part of it is visible (no waiting).</summary>
    /// <returns>True when exactly one element matches and part of it is inside the viewport and its clip.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public bool IsVisible() { var f = Session.Frame(); var m = Resolve(f); return m.Count == 1 && f.Element(m[0]).IsVisible; }

    /// <summary>Descendants with this role, optionally with this accessible name (exact by default; see <see cref="TextMatch"/>).</summary>
    /// <param name="role">The accessibility role every match has.</param>
    /// <param name="name">Matched against the accessible name (the label, or the placeholder of an unlabeled text field or combo
    /// box); null matches any name.</param>
    /// <returns>A new locator scoped to this locator's matches.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator GetByRole(AccessibilityRole role, TextMatch? name = null) => Query(this, Session, Queries.Role(role, name), role: role);
    /// <summary>Descendants whose label (accessible name) matches.</summary>
    /// <param name="label">Matched against the node's label only (not the placeholder).</param>
    /// <returns>A new locator scoped to this locator's matches.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator GetByLabel(TextMatch label) => Query(this, Session, Queries.Label(label));
    /// <summary>Innermost descendants whose name or value matches (default: case-insensitive substring for strings).</summary>
    /// <param name="text">The text to look for in each node's label or value.</param>
    /// <param name="exact">True: the whole label or value must equal <paramref name="text"/> (ordinal, case-sensitive). False
    /// (default): an ordinal, case-insensitive substring match.</param>
    /// <returns>A new locator scoped to this locator's matches.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator GetByText(string text, bool exact = false) => Query(this, Session, Queries.Text(exact ? TextMatch.Exact(text) : TextMatch.Contains(text)));
    /// <summary>Innermost descendants whose name or value matches the pattern.</summary>
    /// <param name="pattern">Tested with <see cref="Regex.IsMatch(string)"/> against each node's label and value.</param>
    /// <returns>A new locator scoped to this locator's matches.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator GetByText(Regex pattern) => Query(this, Session, Queries.Text(TextMatch.Pattern(pattern)));
    /// <summary>Descendants with this test id (<c>.AccessibilityId("...")</c>, exact).</summary>
    /// <param name="testId">Compared ordinally with the node's automation id.</param>
    /// <returns>A new locator scoped to this locator's matches.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator GetByTestId(string testId) => Query(this, Session, Queries.TestId(testId), testId);
    /// <summary>Descendants whose placeholder matches.</summary>
    /// <param name="placeholder">Matched against the node's placeholder text.</param>
    /// <returns>A new locator scoped to this locator's matches.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator GetByPlaceholder(TextMatch placeholder) => Query(this, Session, Queries.Placeholder(placeholder));
    /// <summary>Descendants matching a custom predicate; description shows in diagnostics.</summary>
    /// <param name="predicate">Called for every descendant node of each frame the locator resolves against.</param>
    /// <param name="description">Shown as the locator step in diagnostics and failure messages.</param>
    /// <returns>A new locator scoped to this locator's matches.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator Where(Func<AccessibilityNode, bool> predicate, string description) =>
        Query(this, Session, (description, (f, n) => predicate(n), false));

    /// <summary>The n-th match (0-based; negative counts from the end: -1 is the last). Out of range: no match.</summary>
    /// <param name="index">0-based position in tree order; negative counts from the end.</param>
    /// <returns>A new locator with at most one match.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator Nth(int index) => new(Session, this, $"Nth({index})", (f, s) =>
    {
        var l = s ?? [];
        int i = index < 0 ? l.Count + index : index;
        return i >= 0 && i < l.Count ? [l[i]] : [];
    }, narrows: true);
    /// <summary>The first match in tree order.</summary>
    /// <returns>A new locator with at most one match.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator First() => Nth(0);
    /// <summary>The last match in tree order.</summary>
    /// <returns>A new locator with at most one match.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator Last() => Nth(-1);

    /// <summary>
    /// Keeps matches that satisfy every given condition: hasText (own or a descendant's name/value), has (a descendant matching
    /// the locator, resolved inside each match), hasNot, visible, or a predicate.
    /// <code>ui.GetByRole(AccessibilityRole.Row).Filter(hasText: "Contoso Labs 4").GetByRole(AccessibilityRole.Cell).Nth(1)</code>
    /// </summary>
    /// <param name="hasText">Keeps matches whose own or a descendant's label or value matches; null skips the condition.</param>
    /// <param name="has">Keeps matches that contain an element this locator finds, resolved inside each match; null skips it.</param>
    /// <param name="hasNot">Keeps matches that contain no element this locator finds; null skips it.</param>
    /// <param name="visible">True keeps visible matches, false hidden ones; null skips the condition.</param>
    /// <param name="predicate">Keeps matches for which it returns true; null skips it.</param>
    /// <param name="predicateDescription">Names <paramref name="predicate"/> in diagnostics; null shows "predicate".</param>
    /// <returns>A new locator with the matches that meet every given condition.</returns>
    /// <exception cref="ArgumentException"><paramref name="has"/> or <paramref name="hasNot"/> belongs to a different
    /// <see cref="UiSession"/>.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Locator Filter(TextMatch? hasText = null, Locator? has = null, Locator? hasNot = null, bool? visible = null,
        Func<UiElement, bool>? predicate = null, string? predicateDescription = null)
    {
        Session.ThrowIfDisposed();
        var parts = new List<string>();
        if (hasText is { } ht) parts.Add("hasText: " + ht);
        if (has is not null)
        {
            Session.CheckLocator(has, nameof(has), nameof(Filter));
            parts.Add("has: " + has.Description);
        }
        if (hasNot is not null)
        {
            Session.CheckLocator(hasNot, nameof(hasNot), nameof(Filter));
            parts.Add("hasNot: " + hasNot.Description);
        }
        if (visible is { } v) parts.Add("visible: " + (v ? "true" : "false"));
        if (predicate is not null) parts.Add(predicateDescription ?? "predicate");
        return new(Session, this, "Filter(" + string.Join(", ", parts) + ")", (f, s) =>
        {
            var r = new List<int>();
            foreach (var i in s ?? [])
            {
                if (hasText is { } t && !Queries.TextInSubtree(f, i, t)) continue;
                if (has is not null && has.Resolve(f, [i]).Count == 0) continue;
                if (hasNot is not null && hasNot.Resolve(f, [i]).Count > 0) continue;
                var el = f.Element(i);
                if (visible is { } vis && el.IsVisible != vis) continue;
                if (predicate is not null && !predicate(el)) continue;
                r.Add(i);
            }
            return r;
        }, narrows: true);
    }

    internal static Locator Query(Locator? parent, UiSession session, (string Desc, Func<UiFrame, AccessibilityNode, bool> Pred, bool Innermost) q,
        string? testId = null, AccessibilityRole? role = null)
        => new(session, parent, q.Desc, (f, scope) =>
        {
            var nodes = f.Nodes;
            HashSet<int>? scopeSet = scope is null ? null : [.. scope];
            var r = new List<int>();
            for (int i = 0; i < nodes.Count; i++)
            {
                if (scopeSet is not null)
                {
                    bool inside = false;
                    for (int p = nodes[i].Parent; p >= 0; p = nodes[p].Parent) if (scopeSet.Contains(p)) { inside = true; break; }
                    if (!inside) continue;
                }
                if (q.Pred(f, nodes[i])) r.Add(i);
            }
            if (q.Innermost && r.Count > 1) r = r.Where(i => !r.Any(j => j != i && f.IsDescendant(j, i))).ToList();
            return r;
        }, testId, role);

    /// <summary>Waits until the element is attached, visible, stable, enabled and receives pointer events at its center, then
    /// clicks it (mouse move, down, up). Options: modifiers, button, click count, offset, force (skip the checks).</summary>
    /// <remarks>Auto-waits (Playwright parity): each attempt resolves the locator on a freshly drawn frame; between attempts
    /// the headless virtual clock advances by <see cref="UiTestOptions.FrameStep"/>. The budget is
    /// <see cref="UiTestOptions.TimeoutFrames"/> retry frames and, in headless mode, <see cref="UiTestOptions.Timeout"/> of
    /// virtual time. With <see cref="ClickOptions.Force"/>, nothing is waited for or checked except that exactly one element matches
    /// now.</remarks>
    /// <param name="options">Button, modifiers, click count, position and <see cref="ClickOptions.Force"/>; null is a plain
    /// left click at the center of the visible part.</param>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once). With Force: no element or more than one matches now.</exception>
    /// <exception cref="ActionabilityTimeoutException">The checks did not all hold within the budget (including no match); the message names the condition that never
    /// held.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    /// <example>
    /// Clicking a button found by role and accessible name, then waiting for the result:
    /// <code>
    /// using var ui = UiSession.OpenHeadless&lt;CounterView&gt;((window, cx) =&gt; new CounterView(), out var view);
    /// ui.GetByRole(AccessibilityRole.Button, "Increment").Click();
    /// ui.Expect(ui.GetByRole(AccessibilityRole.StaticText)).ToHaveText("Count: 1");
    /// </code>
    /// </example>
    public void Click(ClickOptions? options = null) => Session.ClickCore(this, options ?? new ClickOptions(), "Click");
    /// <summary>Double click: two presses with click counts 1 and 2.</summary>
    /// <remarks>Waits and checks as <see cref="Click"/> does; the options' click count is replaced with 2.</remarks>
    /// <param name="options">Button, modifiers, click count, position and <see cref="ClickOptions.Force"/>; null is a plain
    /// left click at the center of the visible part.</param>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once). With Force: no element or more than one matches now.</exception>
    /// <exception cref="ActionabilityTimeoutException">The checks did not all hold within the budget.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public void DoubleClick(ClickOptions? options = null) => Session.ClickCore(this, (options ?? new ClickOptions()) with { ClickCount = 2 }, "DoubleClick");
    /// <summary>Waits until attached, visible, stable and receiving pointer events, then moves the pointer to its center.</summary>
    /// <remarks>Auto-waits (Playwright parity): each attempt resolves the locator on a freshly drawn frame; between attempts
    /// the headless virtual clock advances by <see cref="UiTestOptions.FrameStep"/>. The budget is
    /// <see cref="UiTestOptions.TimeoutFrames"/> retry frames and, in headless mode, <see cref="UiTestOptions.Timeout"/> of
    /// virtual time. With <see cref="ClickOptions.Force"/>, nothing is waited for or checked except that exactly one element matches
    /// now.</remarks>
    /// <param name="options">Position, modifiers and <see cref="ClickOptions.Force"/>; the button and click count are not
    /// used. Null hovers the center of the visible part.</param>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once). With Force: no element or more than one matches now.</exception>
    /// <exception cref="ActionabilityTimeoutException">The checks did not all hold within the budget.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public void Hover(ClickOptions? options = null) => Session.HoverCore(this, options ?? new ClickOptions());
    /// <summary>Waits until attached, visible and enabled, then focuses it through its accessibility Focus action (its tracked focus handle).</summary>
    /// <remarks>Auto-waits (Playwright parity): each attempt resolves the locator on a freshly drawn frame; between attempts
    /// the headless virtual clock advances by <see cref="UiTestOptions.FrameStep"/>. The budget is
    /// <see cref="UiTestOptions.TimeoutFrames"/> retry frames and, in headless mode, <see cref="UiTestOptions.Timeout"/> of
    /// virtual time. The action never clicks: an element without a tracked focus handle fails instead.</remarks>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once). Also thrown when the element has no focus handle (no Focus accessibility
    /// action), or its Focus action disappeared.</exception>
    /// <exception cref="ActionabilityTimeoutException">The element did not become attached, visible and enabled, or did not take focus, within the budget.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public void Focus() => Session.FocusCore(this, "Focus");
    /// <summary>Removes keyboard focus from the element if it has it.</summary>
    /// <remarks>Resolves the locator once, without waiting. When the element has focus, the window's focus is cleared
    /// (recorded as a blur event).</remarks>
    /// <exception cref="LocatorException">No element or more than one element matches now.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public void Blur() => Session.BlurCore(this);
    /// <summary>Waits until the text field is editable, focuses it and replaces its whole text through the input handler (an IME-style commit).</summary>
    /// <remarks>Auto-waits (Playwright parity): each attempt resolves the locator on a freshly drawn frame; between attempts
    /// the headless virtual clock advances by <see cref="UiTestOptions.FrameStep"/>. The budget is
    /// <see cref="UiTestOptions.TimeoutFrames"/> retry frames and, in headless mode, <see cref="UiTestOptions.Timeout"/> of
    /// virtual time. The field is focused through its focus handle; a text field without one is clicked once at its
    /// center when the hit test reaches it.</remarks>
    /// <param name="text">Replaces the field's whole text in one input-method commit.</param>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once). Also thrown when the element is not a TextInput, cannot take focus,
    /// or no input handler accepts text once it is focused.</exception>
    /// <exception cref="ActionabilityTimeoutException">The field did not become attached, visible, enabled and stable, or did not take focus, within the budget.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    /// <example>
    /// Filling a text input found by its accessible label; the setup binds the text input keys.
    /// <code>
    /// using var ui = UiSession.OpenHeadless&lt;EmailForm&gt;((window, cx) =&gt; new EmailForm(cx), out var form,
    ///     setup: TextInputActions.EnsureBindings);
    /// ui.GetByLabel("Email").Fill("ada@example.com");
    /// ui.Expect(ui.GetByLabel("Email")).ToHaveValue("ada@example.com");
    /// </code>
    /// </example>
    public void Fill(string text) => Session.FillCore(this, text);
    /// <summary>Fill with an empty string.</summary>
    /// <remarks>Waits, checks and focuses as <see cref="Fill(string)"/> does.</remarks>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once). Also thrown when the element is not a TextInput, cannot take focus,
    /// or no input handler accepts text.</exception>
    /// <exception cref="ActionabilityTimeoutException">The field did not become actionable or take focus within the budget.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public void Clear() => Session.FillCore(this, "");
    /// <summary>Focuses the text field and types text one character at a time (ASCII as keystrokes through key dispatch; other text as IME commits).</summary>
    /// <remarks>Auto-waits (Playwright parity): each attempt resolves the locator on a freshly drawn frame; between attempts
    /// the headless virtual clock advances by <see cref="UiTestOptions.FrameStep"/>. The budget is
    /// <see cref="UiTestOptions.TimeoutFrames"/> retry frames and, in headless mode, <see cref="UiTestOptions.Timeout"/> of
    /// virtual time. The field is focused through its focus handle; a text field without one is clicked once at its
    /// center when the hit test reaches it. Typing starts at the field's caret.</remarks>
    /// <param name="text">The text to type (the headless driver sends it one grapheme at a time).</param>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once). Also thrown when the element is not a TextInput or cannot take focus.</exception>
    /// <exception cref="ActionabilityTimeoutException">The field did not become attached, visible, enabled and stable, or did not take focus, within the budget.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public void Type(string text) => Session.TypeCore(this, text);
    /// <summary>Focuses the element (if needed) and sends keystrokes in keymap syntax: "enter", "cmd-a", "shift-down shift-down".</summary>
    /// <remarks>Auto-waits (Playwright parity): each attempt resolves the locator on a freshly drawn frame; between attempts
    /// the headless virtual clock advances by <see cref="UiTestOptions.FrameStep"/>. The budget is
    /// <see cref="UiTestOptions.TimeoutFrames"/> retry frames and, in headless mode, <see cref="UiTestOptions.Timeout"/> of
    /// virtual time. Needs the element attached, visible and enabled (not stable or editable). An element that has no
    /// focus yet is focused through its focus handle; a text field without one is clicked once.</remarks>
    /// <param name="keystrokes">One or more keystrokes separated by spaces; each is parsed with
    /// <see cref="Keystroke.Parse(string)"/>.</param>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once). Also thrown when the element cannot take focus.</exception>
    /// <exception cref="ActionabilityTimeoutException">The element did not become attached, visible and enabled, or did not take focus, within the budget.</exception>
    /// <exception cref="FormatException">A keystroke has an unknown modifier or key (headless driver).</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public void Press(string keystrokes) => Session.PressCore(this, keystrokes);
    /// <summary>Waits until the element receives pointer events, then sends a wheel scroll at its center. Positive deltaY scrolls
    /// down (shows content further down), positive deltaX scrolls right, in logical px.</summary>
    /// <remarks>Auto-waits (Playwright parity): each attempt resolves the locator on a freshly drawn frame; between attempts
    /// the headless virtual clock advances by <see cref="UiTestOptions.FrameStep"/>. The budget is
    /// <see cref="UiTestOptions.TimeoutFrames"/> retry frames and, in headless mode, <see cref="UiTestOptions.Timeout"/> of
    /// virtual time. Needs the element attached, visible, stable and receiving pointer events at its center.</remarks>
    /// <param name="deltaX">Horizontal distance in logical px; positive scrolls right.</param>
    /// <param name="deltaY">Vertical distance in logical px; positive scrolls down.</param>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once).</exception>
    /// <exception cref="ActionabilityTimeoutException">The checks did not all hold within the budget.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public void Wheel(float deltaX, float deltaY) => Session.WheelCore(this, deltaX, deltaY);
    /// <summary>Runs an accessibility action (Click, Focus, Increment, Expand...) the way an assistive technology would. Fails if
    /// the node does not offer it.</summary>
    /// <remarks>Auto-waits (Playwright parity): each attempt resolves the locator on a freshly drawn frame; between attempts
    /// the headless virtual clock advances by <see cref="UiTestOptions.FrameStep"/>. The budget is
    /// <see cref="UiTestOptions.TimeoutFrames"/> retry frames and, in headless mode, <see cref="UiTestOptions.Timeout"/> of
    /// virtual time. Click waits until the element is attached, visible and enabled; other actions only until exactly
    /// one element matches. The step is not in the input recording, so a replay does not repeat it (see
    /// <see cref="UiSession.NotRecordedSteps"/>).</remarks>
    /// <param name="action">The accessibility action to run on the element.</param>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once). Also thrown when the element does not offer the action, or the action
    /// disappeared before it ran.</exception>
    /// <exception cref="ActionabilityTimeoutException">The element did not become actionable within the budget.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public void Perform(AccessibilityAction action) => Session.PerformCore(this, action);
    /// <summary>Waits (virtual clock / frames) until the locator reaches state. Strict: two or more matches fail at once with
    /// <see cref="LocatorException"/>, in every state.</summary>
    /// <remarks>Auto-waits (Playwright parity): each attempt resolves the locator on a freshly drawn frame; between attempts
    /// the headless virtual clock advances by <see cref="UiTestOptions.FrameStep"/>. The budget is
    /// <see cref="UiTestOptions.TimeoutFrames"/> retry frames and, in headless mode, <see cref="UiTestOptions.Timeout"/> of
    /// virtual time.</remarks>
    /// <param name="state">The state to wait for (default <see cref="LocatorState.Visible"/>).</param>
    /// <exception cref="LocatorException">The locator matches more than one element (strict mode; fails at once).</exception>
    /// <exception cref="ActionabilityTimeoutException">The state was not reached within the budget.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public void WaitFor(LocatorState state = LocatorState.Visible) => Session.WaitForState(this, state);
}

/// <summary>Options for pointer actions.</summary>
public sealed record ClickOptions
{
    /// <summary>Held modifier keys. Build from keymap names with <see cref="Keys.Modifiers(string)"/> ("cmd", "shift-alt").</summary>
    public Modifiers Modifiers { get; init; }
    /// <summary>Mouse button (default left).</summary>
    public MouseButton Button { get; init; } = MouseButton.Left;
    /// <summary>Number of presses (2: double click).</summary>
    public int ClickCount { get; init; } = 1;
    /// <summary>Point inside the element relative to its top-left corner (default: center of its visible part).</summary>
    public Point? Position { get; init; }
    /// <summary>Skip the actionability checks (still needs exactly one match).</summary>
    public bool Force { get; init; }
}

/// <summary>Keymap-syntax helpers.</summary>
public static class Keys
{
    /// <summary>Parses modifier names in keymap syntax ("cmd", "shift-alt", "ctrl-cmd"; also "platform", "fn", and "secondary" = cmd on
    /// macOS, ctrl elsewhere, as in <see cref="Keystroke.Parse(string)"/>).</summary>
    /// <remarks>Names are case-insensitive and separated by "-"; "control", "option"/"opt", "command"/"super"/"win" and
    /// "function" are accepted aliases.</remarks>
    /// <param name="modifiers">Modifier names joined with "-", without a key.</param>
    /// <returns>The parsed modifier set; an empty string gives no modifiers.</returns>
    /// <exception cref="ArgumentException">A name is not a known modifier.</exception>
    public static Modifiers Modifiers(string modifiers)
    {
        bool ctrl = false, alt = false, shift = false, cmd = false, fn = false;
        foreach (var p in modifiers.Split('-', StringSplitOptions.RemoveEmptyEntries))
            switch (p.ToLowerInvariant())
            {
                case "ctrl" or "control": ctrl = true; break;
                case "alt" or "option" or "opt": alt = true; break;
                case "shift": shift = true; break;
                case "cmd" or "command" or "platform" or "super" or "win": cmd = true; break;
                case "fn" or "function": fn = true; break;
                case "secondary": if (OperatingSystem.IsMacOS()) cmd = true; else ctrl = true; break;
                default: throw new ArgumentException($"unknown modifier '{p}' in '{modifiers}' (use ctrl, alt, shift, cmd, fn)");
            }
        return new Modifiers(ctrl, alt, shift, cmd, fn);
    }
}

/// <summary>Built-in queries.</summary>
internal static class Queries
{
    public static (string, Func<UiFrame, AccessibilityNode, bool>, bool) Role(AccessibilityRole role, TextMatch? name) =>
        (name is { } n ? $"GetByRole({role}, {n})" : $"GetByRole({role})",
         (f, node) => node.Role == role && (name is not { } nm || nm.IsMatch(UiFrame.AccessibleName(node))), false);

    public static (string, Func<UiFrame, AccessibilityNode, bool>, bool) Label(TextMatch label) =>
        // A StaticText node's name is its own text, not a label: a field's visible label must not match next to the field.
        ($"GetByLabel({label})", (f, node) => node.Role != AccessibilityRole.StaticText && label.IsMatch(node.Label), false);

    public static (string, Func<UiFrame, AccessibilityNode, bool>, bool) Text(TextMatch text) =>
        ($"GetByText({text})", (f, node) => text.IsMatch(node.Label) || text.IsMatch(node.Value), true);

    public static (string, Func<UiFrame, AccessibilityNode, bool>, bool) TestId(string id) =>
        ($"GetByTestId({TextMatch.Quote(id)})", (f, node) => node.AuthorId == id, false);

    public static (string, Func<UiFrame, AccessibilityNode, bool>, bool) Placeholder(TextMatch p) =>
        ($"GetByPlaceholder({p})", (f, node) => p.IsMatch(node.Placeholder), false);

    public static bool TextInSubtree(UiFrame f, int index, TextMatch t)
    {
        var n = f.Nodes[index];
        if (t.IsMatch(n.Label) || t.IsMatch(n.Value)) return true;
        foreach (var c in f.ChildrenOf(index)) if (TextInSubtree(f, c, t)) return true;
        return false;
    }
}
