using Gpx.Platform.Mac;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Render.Tests;

/// <summary>PARITY 3.4 end to end on the real core: Div().Role()/Aria*() elements in a Gpx window on MacPlatform → C's
/// WindowAccessibility adapter → NSAccessibility elements; a press through NSAccessibility runs the element's OnClick.
/// Not in the Standalone harness (needs the core).</summary>
static class AccessibilityCoreTests
{
    sealed class Form : IRender<Form>
    {
        public bool Agreed; public int Saves; public Entity<Form>? Self;
        public IIntoElement Render(Window window, Context<Form> cx) =>
            Div().Id("form").Role(AccessibilityRole.Group).AriaLabel("Profile").W(300).H(200).Flex().FlexCol().Gap(4)
                .Child(Div().Id("plain").W(50).H(10))
                .Child(Div().Id("agree").Role(AccessibilityRole.CheckBox).AriaLabel("I agree").AriaToggled(Agreed).W(120).H(20)
                    .OnClick((_, _, app) => { Agreed = !Agreed; Self!.Notify(app); }))
                .Child(Div().Id("save").Role(AccessibilityRole.Button).AriaLabel("Save").W(80).H(28).OnClick((_, _, _) => Saves++));
    }

    // Kit-shaped tree row and virtualized grid built with the real Aria* builders (K2-a11y-export-for-A).
    sealed class Outline : IRender<Outline>
    {
        public bool Open; public int Menus; public Entity<Outline>? Self;
        public IIntoElement Render(Window window, Context<Outline> cx) =>
            Div().Id("outline").W(300).H(200).Flex().FlexCol()
                .Child(Div().Id("docs").Role(AccessibilityRole.ListItem).AriaLabel("Docs").AriaLevel(2).AriaPositionInSet(1, 3)
                    .AriaExpanded(Open).AriaKeyShortcuts("cmd-shift-d").W(120).H(20)
                    .OnAccessibilityAction(AccessibilityAction.Expand, (_, app) => { Open = true; Self!.Notify(app); })
                    .OnAccessibilityAction(AccessibilityAction.Collapse, (_, app) => { Open = false; Self!.Notify(app); }))
                .Child(Div().Id("grid").Role(AccessibilityRole.Grid).AriaLabel("People").AriaGridSize(100_001, 4).W(280).H(60)
                    .OnAccessibilityAction(AccessibilityAction.ShowMenu, (_, _) => Menus++)
                    .Child(Div().Id("r").Role(AccessibilityRole.Row).AriaLabel("Row 5001").AriaGridPosition(row: 5001).H(20)
                        .Child(Div().Id("c").Role(AccessibilityRole.Cell).AriaLabel("Ada").AriaGridPosition(5001, 1).W(60).H(20))));
    }

    public static void Register(TestRegistry t) => t.Group("a11y-core", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }
        var P = WindowTests.P;

        t.Test("real elements reach NSAccessibility; press runs OnClick and the new value comes back", () =>
        {
            var app = Gpx.Application.New(P).App;
            var form = new Form();
            app.OpenWindow(new WindowOptions { Title = "a11y-core", Bounds = new Bounds(320, 320, 300, 200) },
                (w, cx) => form.Self = cx.New<Form>(_ => form));
            var mw = P.Windows[^1];
            try
            {
                string d = "";
                for (int i = 0; i < 100 && !d.Contains("label=I agree "); i++) { P.PumpEvents(0.01); d = mw.AccessibilityDump(); }
                Assert.True(mw.Accessibility is not null, "core set IPlatformWindow.Accessibility");
                Assert.True(d.Contains("AXGroup label=Profile ") && d.Contains("AXCheckBox label=I agree value=0") && d.Contains("AXButton label=Save "), d);
                Assert.True(!d.Contains("plain"), "elements without a role are not exported");
                Assert.Equal(1, mw.AccessibilityPerform("I agree", AccessibilityAction.Click), "press handled by the core");
                Assert.True(form.Agreed, "OnClick ran");
                for (int i = 0; i < 100 && !d.Contains("label=I agree value=1"); i++) { P.PumpEvents(0.01); d = mw.AccessibilityDump(); }
                Assert.True(d.Contains("AXCheckBox label=I agree value=1"), "new toggled value mirrored:\n" + d);
                Assert.Equal(1, mw.AccessibilityPerform("Save", AccessibilityAction.Click));
                Assert.Equal(1, form.Saves);
            }
            finally { mw.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("Kit properties from Aria* builders reach NSAccessibility; Expand and ShowMenu run the element's handlers", () =>
        {
            var app = Gpx.Application.New(P).App;
            var view = new Outline();
            app.OpenWindow(new WindowOptions { Title = "a11y-core-kit", Bounds = new Bounds(330, 330, 300, 200) },
                (w, cx) => view.Self = cx.New<Outline>(_ => view));
            var mw = P.Windows[^1];
            try
            {
                string d = "";
                for (int i = 0; i < 100 && !d.Contains("label=Ada "); i++) { P.PumpEvents(0.01); d = mw.AccessibilityDump(); }
                string L(string label) => d.Split('\n').FirstOrDefault(l => l.Contains(" label=" + label + " ")) ?? throw new AssertionException("no " + label + ":\n" + d);
                Assert.True(L("Docs").Contains("level=1") && L("Docs").Contains("disclosing=0") && L("Docs").Contains("pos=1/3")
                    && L("Docs").Contains("keys=⇧⌘D") && L("Docs").Contains("expand,collapse"), L("Docs"));
                Assert.True(L("People").Contains("rows=100001 cols=4") && L("People").Contains("showmenu"), L("People"));
                Assert.True(L("Row 5001").Contains("index=5001") && L("Ada").Contains("cell=5001,1"), L("Row 5001") + "\n" + L("Ada"));
                Assert.Equal(1, mw.AccessibilityPerform("Docs", AccessibilityAction.Expand));
                Assert.True(view.Open, "Expand handler ran");
                for (int i = 0; i < 100 && !L("Docs").Contains("disclosing=1"); i++) { P.PumpEvents(0.01); d = mw.AccessibilityDump(); }
                Assert.True(L("Docs").Contains("disclosing=1"), "expanded state mirrored:\n" + L("Docs"));
                Assert.Equal(1, mw.AccessibilityPerform("People", AccessibilityAction.ShowMenu));
                Assert.Equal(1, view.Menus);
            }
            finally { mw.Dispose(); P.PumpEvents(0.02); }
        });
    });
}
