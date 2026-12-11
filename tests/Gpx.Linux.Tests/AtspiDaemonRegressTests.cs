using Gpx.Platform.Linux.Accessibility;
using Gpx.Platform.Linux.DBus;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Regression tests for the AT-SPI bridge on a real dbus-daemon (fixture in AtspiDaemonTests.cs).</summary>
static partial class AtspiTests
{
    /// <summary>Regression tests over the real daemon (top level, regress/...).</summary>
    public static void RegisterRegress(TestRegistry t)
    {
        const string nul = "regress/atspi: a NUL in a label, value, title or field text goes out as U+FFFD; events, the cache and leaving the bus keep working";
        const string action = "regress/atspi: an action whose handler closes the last window still answers the client, then the bridge leaves the bus";
        if (!Env.IsLinux) { t.Skip(nul, "Linux only"); t.Skip(action, "Linux only"); return; }

        // fix "R11-HAZ: Send a NUL in accessible text as U+FFFD instead of failing the D-Bus message"
        t.Test(nul, () =>
        {
            using var rig = new DaemonRig();
            using var mon = rig.Monitor();
            var n = Nodes();
            n[3] = n[3] with { Label = "Sa\0ve", Description = "De\0sc", KeyShortcuts = "ctrl-\0s", AuthorId = "sa\0ve", Url = "https://x/\0y" };
            n[13] = n[13] with { Value = "5\00" }; n[1] = n[1] with { Value = null, Placeholder = "Your\0name" };
            var input = new FakeInput("a\0b", new Utf16Selection(new Utf16Range(3, 3), false));
            rig.Ui.Run(() => { rig.Host.InputHandler = input; rig.Source.Set(new AccessibilityTree(n, 1)); rig.Window.AfterFrame(); });
            mon.WaitFor("rename with a NUL", $"{P(3)} {Atspi.EventObject}.PropertyChange", "string \"accessible-name\" int32 0 int32 0 variant string \"Sa\uFFFDve\"");
            Assert.Equal("variant string \"Sa\uFFFDve\"", rig.Prop(P(3), Atspi.IAccessible, "Name"));
            var items = rig.Call(Atspi.CachePath, Atspi.ICache + ".GetItems");
            Assert.True(items.Error is null, "GetItems answers: " + items.Error);
            Assert.True(items.Body!.Contains("string \"Sa\uFFFDve\"", StringComparison.Ordinal) && items.Body.Contains("string \"5\uFFFD0\"", StringComparison.Ordinal)
                && items.Body.Contains($"object path \"{P(17)}\"", StringComparison.Ordinal), "GetItems lists every node with cleaned names");
            Assert.Equal("string \"a\uFFFDb\"", rig.Q(P(1), Atspi.IText + ".GetText", "int32:0", "int32:-1"), "the field's text from the input handler");
            Assert.Equal("variant int32 3", rig.Prop(P(1), Atspi.IText, "CharacterCount"), "U+FFFD keeps code-point offsets");
            Assert.Equal("variant string \"De\uFFFDsc\"", rig.Prop(P(3), Atspi.IAccessible, "Description"));
            Assert.Equal("variant string \"sa\uFFFDve\"", rig.Prop(P(3), Atspi.IAccessible, "AccessibleId"));
            Assert.Equal("string \"ctrl-\uFFFDs\"", rig.Q(P(3), Atspi.IAction + ".GetKeyBinding", "int32:0"));
            Assert.Equal("string \"https://x/\uFFFDy\"", rig.Q(P(3), Atspi.IHyperlink + ".GetURI", "int32:0"));
            string attrs = rig.Q(P(1), Atspi.IAccessible + ".GetAttributes");
            Assert.True(attrs.Contains("string \"Your\uFFFDname\"", StringComparison.Ordinal), "the placeholder attribute: " + attrs);
            rig.Host.Title = "Orders\0draft";
            rig.Ui.Run(rig.Window.AfterFrame);
            mon.WaitFor("title with a NUL", $"{F} {Atspi.EventObject}.PropertyChange", "variant string \"Orders\uFFFDdraft\"");
            Assert.Equal("variant string \"Orders\uFFFDdraft\"", rig.Prop(F, Atspi.IAccessible, "Name"));
            rig.Ui.Run(() => rig.Source.Perform("save", AccessibilityAction.Click)); // ids are untouched: actions still find the node
            Assert.SequenceEqual(new[] { "save:Click" }, rig.Source.Performed);
            rig.Ui.Run(rig.Window.Dispose);
            mon.WaitFor("Window:Destroy with the cleaned title", $"{F} {Atspi.EventWindow}.Destroy", "variant string \"Orders\uFFFDdraft\"");
            Until(() => rig.Registry.Taken.Contains("Unembed((so))"), "Unembed after the last window closed (" + rig.Bridge.State + ")");
            rig.AssertNoEscapes();
        });

        // fix "R11-HAZ: Leave the accessibility bus after the handler that closed the last window has answered"
        t.Test(action, () =>
        {
            // Each entry point an assistive technology can use to act on a node; the app closes its only window in response.
            foreach (var (path, call, args) in new[]
            {
                (P(3), Atspi.IAction + ".DoAction", new[] { "int32:0" }),
                (P(1), Atspi.IComponent + ".GrabFocus", Array.Empty<string>()),
                (P(5), Atspi.ISelection + ".SelectChild", new[] { "int32:1" }),
            })
            {
                using var rig = new DaemonRig();
                rig.Source.OnPerform = (_, _) => rig.Window.Dispose();
                var r = rig.Call(path, call, args);
                Assert.Equal("boolean true", r.Body ?? r.Error, $"{call}: the client gets the result although the window closed while handling it");
                Until(() => !rig.Bridge.Enabled, $"{call}: the bridge to leave after the last window ({rig.Bridge.State})");
                Until(() => rig.Registry.Taken.Contains("Unembed((so))"), $"{call}: Unembed at the registry");
                rig.AssertNoEscapes();
            }

            // The handler closes the only window and opens another (re-handing a window's accessibility source does the same): the
            // bridge keeps its connection and serves the new frame.
            using (var rig = new DaemonRig())
            {
                AtspiWindow? next = null;
                rig.Source.OnPerform = (_, _) => { rig.Window.Dispose(); next = new AtspiWindow(rig.Bridge, new LoopHost(rig.Ui) { Title = "Next" }, new FakeSource()); };
                var r = rig.Call(P(3), Atspi.IAction + ".DoAction", "int32:0");
                Assert.Equal("boolean true", r.Body ?? r.Error, "DoAction answers when the handler replaced the window");
                rig.Ui.Drain();
                Assert.True(rig.Bridge.Enabled, "the bridge stays on the bus for the new window (" + rig.Bridge.State + ")");
                Assert.Equal(rig.App, rig.Bridge.BusName, "the same connection");
                Assert.Equal($"array [ {RefText(rig.App, next!.FramePath)} ]", rig.Q(Atspi.RootPath, Atspi.IAccessible + ".GetChildren"));
                Assert.False(rig.Registry.Taken.Contains("Unembed((so))"), "no Unembed: " + string.Join(", ", rig.Registry.Taken));
                rig.Ui.Run(next.Dispose);
                Until(() => !rig.Bridge.Enabled, "leave after the new window closes too (" + rig.Bridge.State + ")");
                rig.AssertNoEscapes();
            }
        });
    }
}
