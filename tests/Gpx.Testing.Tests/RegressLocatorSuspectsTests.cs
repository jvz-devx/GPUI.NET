namespace Gpx.Testing.Tests;

// Property tests for UI test driver suspects settled by R12-SUSPECTS: WaitFor strictness and the near-miss role.
static class RegressLocatorSuspectsTests
{
    internal static Rig MatchingButtons(int count, int timeout, int hidden = 0) => Rig.Open((host, _, _) =>
    {
        var root = V.Root(host);
        for (int i = 0; i < count; i++)
            root.Child(V.Button(host, "b" + i, "Same", 10 + 90 * i, (hidden >> i & 1) != 0 ? -200 : 10));
        return root;
    }, new UiTestOptions { TimeoutFrames = timeout });

    public static void Register(TestRegistry t)
    {
        t.Group("regress/locator", t =>
        {
            // R12-SUSPECTS item 3: WaitFor(Hidden) and WaitFor(Detached) polled until the timeout on duplicate matches
            t.Test("WaitFor is strict in every state: two or more matches fail at once without retrying", () =>
                Prop.ForAll(g => (Count: g.Int(0, 3), State: g.Pick(Enum.GetValues<LocatorState>()), Hidden: g.Int(0, 7)), c =>
                {
                    using var r = MatchingButtons(c.Count, 3, c.Hidden);
                    var loc = r.Ui.GetByRole(AccessibilityRole.Button, "Same");
                    int before = r.Ui.RetryFrames;
                    if (c.Count > 1)
                    {
                        var e = Assert.Throws<LocatorException>(() => loc.WaitFor(c.State));
                        Assert.True(e.Message.Contains($"resolved to {c.Count} elements", StringComparison.Ordinal), e.Message);
                        // Waiting for none of them names the non-strict, retrying alternative; the other states don't.
                        bool none = c.State is LocatorState.Hidden or LocatorState.Detached;
                        Assert.Equal(none, e.Message.Contains("use ui.Expect(locator).ToHaveCount(0): it is not strict and retries", StringComparison.Ordinal), e.Message);
                        Assert.Equal(before, r.Ui.RetryFrames, "a duplicate match fails without retrying");
                        return;
                    }
                    bool visible = c.Count == 1 && (c.Hidden & 1) == 0;
                    bool holds = c.State switch
                    {
                        LocatorState.Attached => c.Count == 1,
                        LocatorState.Detached => c.Count == 0,
                        LocatorState.Visible => visible,
                        _ => !visible,
                    };
                    if (holds) loc.WaitFor(c.State);
                    else Assert.Throws<ActionabilityTimeoutException>(() => loc.WaitFor(c.State));
                }, cases: 120));

            // R12-SUSPECTS item 5: near misses named the last "GetByRole(" anywhere in the description (a Filter(has:) locator,
            // a name or hasText containing it, or a GetByText step after a GetByRole one)
            t.Test("a no-match failure lists near misses by the role the locator's own matches must have", () =>
                Prop.ForAll(g =>
                {
                    var roles = new[] { AccessibilityRole.Button, AccessibilityRole.ListItem, AccessibilityRole.Dialog };
                    string Name() => g.Pick("zz-none", "GetByRole(Dialog", "GetByRole(ListItem, x)", "B0");
                    var first = g.Bool() ? new Step("role", g.Pick(roles), "zz-none") : new Step("text", default, "zz-none");
                    var rest = g.List(0, 3, g => g.Int(0, 4) switch
                    {
                        0 => new Step("role", g.Pick(roles), g.Bool() ? Name() : null),
                        1 => new Step("text", default, Name()),
                        2 => new Step("nth", default, null),
                        3 => new Step("has", g.Pick(roles), null),
                        _ => new Step("hasText", default, Name()),
                    });
                    return (Steps: (List<Step>)[first, .. rest], Unused: 0);
                }, c =>
                {
                    using var r = Rig.Open((h, w, cx) => V.Root(h)
                        .Child(V.Button(h, "b0", "B0", 10, 10)).Child(V.Button(h, "b1", "B1", 100, 10))
                        .Child(Ui.Div().Id("l0").Role(AccessibilityRole.ListItem).AriaLabel("L0").Absolute().Left(Length.Px(10))
                            .Top(Length.Px(60)).W(Length.Px(80)).H(Length.Px(24))));
                    var ui = r.Ui;
                    Locator? loc = null;
                    AccessibilityRole? role = null;
                    foreach (var s in c.Steps)
                    {
                        (loc, role) = s.Kind switch
                        {
                            "role" => (loc is null ? ui.GetByRole(s.Role, Match(s.Name)) : loc.GetByRole(s.Role, Match(s.Name)), s.Role),
                            "text" => (loc is null ? ui.GetByText(s.Name!) : loc.GetByText(s.Name!), (AccessibilityRole?)null),
                            "nth" => (loc!.First(), role),
                            "has" => (loc!.Filter(has: ui.GetByRole(s.Role)), role),
                            _ => (loc!.Filter(hasText: s.Name!), role),
                        };
                    }
                    var e = Assert.Throws<LocatorException>(() => loc!.Element());
                    string msg = e.Message;
                    if (role is { } want)
                    {
                        string expected = want == AccessibilityRole.Dialog ? $"No element has role {want}." : $"Elements with role {want} (";
                        Assert.True(msg.Contains(expected, StringComparison.Ordinal), $"{loc!.Description}: expected \"{expected}\" in:\n{msg}");
                    }
                    else
                        Assert.True(!msg.Contains("Elements with role", StringComparison.Ordinal) && !msg.Contains("No element has role", StringComparison.Ordinal),
                            $"{loc!.Description}: a locator whose matches have no fixed role names none:\n{msg}");
                }, cases: 120));
        });
    }

    internal sealed record Step(string Kind, AccessibilityRole Role, string? Name);

    static TextMatch? Match(string? name) => name is null ? (TextMatch?)null : TextMatch.Exact(name);
}
