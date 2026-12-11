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
        if (!Env.IsLinux) { t.Skip(nul, "Linux only"); return; }

        // fix "R11-HAZ: Send a NUL in accessible text as U+FFFD instead of failing the D-Bus message"
        t.Test(nul, () =>
        {
            using var rig = new DaemonRig();
            using var mon = rig.Monitor();
            var n = Nodes(); n[3] = n[3] with { Label = "Sa\0ve" }; n[13] = n[13] with { Value = "5\00" }; n[1] = n[1] with { Value = null };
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

    }
}
