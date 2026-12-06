using Gpx.Platform.Linux.Accessibility;
using Gpx.Platform.Linux.DBus;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static partial class AtspiTests
{
    static void RegisterCompleteness(TestRegistry t)
    {
        t.Test("cache/snapshot agrees with the accessible tree and registry parent", () =>
        {
            using var rig = new Rig();
            var bus = rig.A11y;
            var reply = bus.CallRaw(Atspi.CachePath, Atspi.ICache, "GetItems");
            Assert.Equal("a((so)(so)(so)iiassusau)", reply.Signature);
            var items = ((object[])reply.ReadBody()[0]).Cast<object[]>().ToArray();
            Assert.Equal(20, items.Length);
            Assert.Equal($"(:1.0,{Atspi.RootPath})", R(items[0][2]));
            Assert.Equal($"({Me},{Atspi.RootPath})", R(items[1][2]));
            foreach (var item in items)
            {
                string path = ((ObjectPath)((object[])item[0])[1]).Value;
                Assert.Equal(Me, (string)((object[])item[0])[0]);
                Assert.Equal($"({Me},{Atspi.RootPath})", R(item[1]));
                Assert.Equal(R(bus.Get(path, Atspi.IAccessible, "Parent")), R(item[2]));
                Assert.Equal((int)bus.Call(path, Atspi.IAccessible, "GetIndexInParent")[0], (int)item[3]);
                Assert.Equal((int)bus.Get(path, Atspi.IAccessible, "ChildCount"), (int)item[4]);
                Assert.SequenceEqual((object[])bus.Call(path, Atspi.IAccessible, "GetInterfaces")[0], (object[])item[5]);
                Assert.Equal((string)bus.Get(path, Atspi.IAccessible, "Name"), (string)item[6]);
                Assert.Equal((uint)bus.Call(path, Atspi.IAccessible, "GetRole")[0], (uint)item[7]);
                Assert.Equal((string)bus.Get(path, Atspi.IAccessible, "Description"), (string)item[8]);
                Assert.SequenceEqual(U(bus.Call(path, Atspi.IAccessible, "GetState")[0]), U(item[9]));
            }
            Assert.Equal(Atspi.ErrorInvalidArgs, bus.CallRaw(Atspi.CachePath, Atspi.ICache, "GetItems", "i", 1).ErrorName);
        });

        t.Test("cache/window and subtree changes send typed add and remove signals", () =>
        {
            using var rig = new Rig();
            var bus = rig.A11y;
            var source = new FakeSource();
            using var window = new AtspiWindow(rig.Bridge, new FakeHost(), source);
            var nodes = Nodes()[..2];
            source.Set(new(nodes, 1));
            string parent = window.PathOf("form")!, child = window.PathOf("name")!;
            source.Set(new([nodes[0]], -1));
            source.Set(new(nodes, 1));
            string replacement = window.PathOf("name")!;
            Assert.True(child != replacement);
            window.Dispose();
            bus.Sync();
            DBusMessage[] signals;
            lock (bus.Signals) signals = bus.Signals.Where(m => m.Interface == Atspi.ICache).ToArray();
            var changes = new List<string>();
            foreach (var msg in signals)
            {
                Assert.Equal(Atspi.CachePath, msg.Path!.Value.Value);
                var value = (object[])msg.ReadBody()[0];
                if (msg.Member == "AddAccessible")
                {
                    Assert.Equal("((so)(so)(so)iiassusau)", msg.Signature);
                    changes.Add("add " + ((object[])value[0])[1]);
                }
                else
                {
                    Assert.Equal("RemoveAccessible", msg.Member);
                    Assert.Equal("(so)", msg.Signature);
                    changes.Add("remove " + value[1]);
                }
            }
            Assert.SequenceEqual(new[] { "add " + window.FramePath, "add " + parent, "add " + child,
                "remove " + child, "add " + replacement, "remove " + replacement, "remove " + parent, "remove " + window.FramePath }, changes);
        });

        t.Test("editable/UTF-8 insertion length and consecutive edits use live scalar positions", () =>
        {
            using var rig = new Rig();
            var input = new FakeInput("a😀c", new(new(0, 0), false));
            rig.Host.InputHandler = input;
            var bus = rig.A11y;
            var xml = System.Xml.Linq.XElement.Parse((string)bus.Call(P(1), Atspi.Introspectable, "Introspect")[0]);
            var editable = xml.Elements("interface").Single(e => (string?)e.Attribute("name") == Atspi.IEditableText);
            Assert.Equal(6, editable.Elements("method").Count());
            var copy = editable.Elements("method").Single(e => (string?)e.Attribute("name") == "CopyText");
            Assert.SequenceEqual(new[] { "in:i", "in:i" }, copy.Elements("arg").Select(e => $"{e.Attribute("direction")?.Value}:{e.Attribute("type")?.Value}"));
            bool Edit(string member, string sig, params object[] args) =>
                (bool)bus.Call(P(1), Atspi.IEditableText, member, sig, args)[0];
            var initial = Nodes();
            initial[1] = initial[1] with { Value = input.Text };
            rig.Source.Set(new(initial, 1));
            rig.Window.AfterFrame();
            bus.TakeEvents();
            Assert.True(Edit("InsertText", "isi", 2, "é🌱x", 6));
            Assert.Equal("a😀é🌱c", input.Text);
            var edited = (AccessibilityNode[])initial.Clone();
            edited[1] = edited[1] with { Value = input.Text };
            rig.Source.Set(new(edited, 1));
            rig.Window.AfterFrame();
            Assert.SequenceEqual(new[] { $"{P(1)} Object:TextChanged insert 2 2 \"é🌱\"" }, bus.TakeEvents());
            Assert.False(Edit("InsertText", "isi", 1, "🌱", 2), "partial UTF-8 scalar");
            Assert.True(Edit("DeleteText", "ii", 1, 3));
            Assert.Equal("a🌱c", input.Text);
            Assert.Equal(0, bus.Call(P(1), Atspi.IEditableText, "CopyText", "ii", 1, 2).Length);
            Assert.Equal("🌱", rig.Host.Clipboard);
            Assert.True(Edit("CutText", "ii", 0, 2));
            Assert.Equal("c", input.Text);
            Assert.Equal("a🌱", rig.Host.Clipboard);
            Assert.True(Edit("PasteText", "i", 1));
            Assert.Equal("ca🌱", input.Text);
            Assert.True(Edit("SetTextContents", "s", "done"));
            Assert.Equal("done", input.Text);
            Assert.False(Edit("DeleteText", "ii", -1, 2));
            Assert.False(Edit("DeleteText", "ii", 2, 1));
            Assert.False(Edit("PasteText", "i", 5));
            Assert.Equal("done", input.Text);
        });

        t.Test("editable/unfocused read-only disabled and secure targets reject edits and copies", () =>
        {
            using var rig = new Rig();
            var input = new FakeInput("private", new(new(0, 0), false)) { IsSecure = true };
            rig.Host.InputHandler = input;
            var bus = rig.A11y;
            bool Edit() => (bool)bus.Call(P(1), Atspi.IEditableText, "SetTextContents", "s", "changed")[0];
            Assert.False(Edit());
            Assert.Equal(Atspi.ErrorInvalidArgs, bus.CallRaw(P(1), Atspi.IEditableText, "CopyText", "ii", 0, 3).ErrorName);
            input.IsSecure = false;
            input.AcceptsTextInput = false;
            Assert.False(Edit());
            input.AcceptsTextInput = true;
            var nodes = Nodes();
            nodes[1] = nodes[1] with { Focused = false };
            rig.Source.Set(new(nodes, 3));
            Assert.False(Edit());
            nodes = Nodes();
            nodes[1] = nodes[1] with { IsSecure = true, Value = null };
            rig.Source.Set(new(nodes, 1));
            Assert.Equal(Atspi.ErrorUnknownInterface, bus.CallRaw(P(1), Atspi.IEditableText, "CopyText", "ii", 0, 3).ErrorName);
            nodes = Nodes();
            nodes[1] = nodes[1] with { Disabled = true };
            rig.Source.Set(new(nodes, 1));
            Assert.Equal(Atspi.ErrorUnknownInterface, bus.CallRaw(P(1), Atspi.IEditableText, "DeleteText", "ii", 0, 1).ErrorName);
            Assert.Equal(0, input.TextReads);
            Assert.Equal("private", input.Text);
            Assert.True(rig.Host.Clipboard is null);
        });

        t.Test("text/Unicode graphemes words sentences and hard lines return scalar ranges", () =>
        {
            using var rig = new Rig();
            var nodes = Nodes();
            string Unit(string text, int offset, uint kind)
            {
                nodes = (AccessibilityNode[])nodes.Clone();
                nodes[1] = nodes[1] with { Value = text };
                rig.Source.Set(new(nodes, 1));
                return string.Join("|", rig.A11y.Call(P(1), Atspi.IText, "GetStringAtOffset", "iu", offset, kind));
            }
            Assert.Equal("é|0|2", Unit("é!", 1, 0));
            Assert.Equal("👨‍👩‍👧|1|6", Unit("a👨‍👩‍👧!", 4, 0));
            Assert.Equal("🇳🇱|0|2", Unit("🇳🇱🇧🇪", 1, 0));
            Assert.Equal("can't|0|5", Unit("can't go", 3, 1));
            Assert.Equal("3.14|0|4", Unit("3.14 is pi", 1, 1));
            Assert.Equal("3.14 is pi!|0|11", Unit("3.14 is pi! Next.", 4, 2));
            Assert.Equal("次。|3|5", Unit("猫だ。次。", 3, 2));
            Assert.Equal("B|3|4", Unit("A\r\nB\u2028C\u2029D", 3, 3));
            Assert.Equal("A|0|1", Unit("A\r\nB", 2, 3));
            Assert.Equal("B\u2028C|3|6", Unit("A\r\nB\u2028C\u2029D", 5, 4));
            Assert.Equal("|0|0", Unit("", 0, 1));
        });
    }
}
