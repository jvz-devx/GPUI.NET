using System.Xml.Linq;
using Gpx.Platform.Linux.Accessibility;
using Gpx.Platform.Linux.DBus;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static partial class AtspiTests
{
    static void RegisterMetadata(TestRegistry t)
    {
        t.Test("metadata/hyperlink anchors and lifetime", () =>
        {
            using var rig = new Rig(false);
            var bus = rig.A11y;
            const string iface = "org.a11y.atspi.Hyperlink";
            const string url = "https://example.test/猫?x=1#here";
            var node = N(0, -1, "item", AccessibilityRole.Button, "Visit", default);
            void Set(AccessibilityNode item) => rig.Source.Set(new([item], -1));
            bool Advertised() => ((object[])bus.Call(P(0), Atspi.IAccessible, "GetInterfaces")[0]).Contains(iface);
            XElement? Description() => XDocument.Parse((string)bus.Call(P(0), Atspi.Introspectable, "Introspect")[0])
                .Root!.Elements("interface").SingleOrDefault(e => (string?)e.Attribute("name") == iface);
            Set(node with { Role = AccessibilityRole.Link });
            Assert.False(Advertised());
            Assert.True(Description() is null);
            Set(node with { Url = url });
            Assert.True(Advertised());
            var xml = Description()!;
            var props = xml.Elements("property").ToDictionary(e => (string)e.Attribute("name")!);
            var all = (Dictionary<object, object>)bus.Call(P(0), Atspi.Properties, "GetAll", "s", iface)[0];
            foreach (var (name, value) in new[] { ("NAnchors", 1), ("StartIndex", -1), ("EndIndex", -1) })
            {
                Assert.Equal("i", (string?)props[name].Attribute("type"));
                Assert.Equal("read", (string?)props[name].Attribute("access"));
                Assert.Equal(value, (int)((DBusVariant)all[name]).Value);
                Assert.Equal(value, (int)bus.Get(P(0), iface, name));
            }
            var methods = xml.Elements("method").ToDictionary(e => (string)e.Attribute("name")!,
                e => string.Join(" ", e.Elements("arg").Select(a => $"{a.Attribute("direction")!.Value}:{a.Attribute("type")!.Value}")));
            Assert.Equal("in:i out:(so)", methods["GetObject"]);
            Assert.Equal("in:i out:s", methods["GetURI"]);
            Assert.Equal("out:b", methods["IsValid"]);
            Assert.True((bool)bus.Call(P(0), iface, "IsValid")[0]);
            Assert.Equal(Ref(0), R(bus.Call(P(0), iface, "GetObject", "i", 0)[0]));
            Assert.Equal(url, (string)bus.Call(P(0), iface, "GetURI", "i", 0)[0]);
            foreach (int index in new[] { -1, 1 })
            {
                Assert.Equal($"(,{Atspi.NullPath})", R(bus.Call(P(0), iface, "GetObject", "i", index)[0]));
                Assert.Equal("", (string)bus.Call(P(0), iface, "GetURI", "i", index)[0]);
            }
            Set(node with { Url = "" });
            Assert.False(Advertised());
            Assert.Equal(Atspi.ErrorUnknownInterface, bus.CallRaw(P(0), iface, "IsValid").ErrorName);
            Set(node with { Url = url });
            rig.Source.Set(new([], -1));
            Assert.Equal(DBusNames.ErrorUnknownObject, bus.CallRaw(P(0), iface, "IsValid").ErrorName);
        });

        t.Test("metadata/controller targets follow the current tree", () =>
        {
            using var rig = new Rig(false);
            var source = N(0, -1, "controller", AccessibilityRole.Button, "Open", default) with
            { AuthorId = "self", Controls = ["self", "missing", "collision", "other", "path", "collision", "controller"] };
            var fallback = N(1, -1, "collision", AccessibilityRole.Group, null, default);
            var other = fallback with { Index = 2, Id = "other" };
            var author = fallback with { Index = 3, Id = "path", AuthorId = "collision" };
            object[] Relations()
            {
                var reply = rig.A11y.CallRaw(P(0), Atspi.IAccessible, "GetRelationSet");
                Assert.Equal("a(ua(so))", reply.Signature);
                return (object[])reply.ReadBody()[0];
            }
            void Check(params int[] targets)
            {
                var relation = (object[])Relations().Single();
                Assert.Equal(3u, (uint)relation[0]);
                Assert.SequenceEqual(targets.Select(Ref), ((object[])relation[1]).Select(R));
            }
            rig.Source.Set(new([source], -1));
            Assert.Equal(0, Relations().Length);
            rig.Source.Set(new([source, fallback, other], -1));
            Check(1, 2);
            rig.Source.Set(new([source, fallback, other, author], -1));
            Check(3, 2);
            rig.Source.Set(new([source, fallback, other], -1));
            Check(1, 2);
            rig.Source.Set(new([source], -1));
            Assert.Equal(0, Relations().Length);
        });

        t.Test("metadata/live announcements on addition and rename", () =>
        {
            using var rig = new Rig(false);
            var root = N(0, -1, "region", AccessibilityRole.Group, "Results", default) with { Live = AccessibilityLive.Polite };
            var nested = N(1, 0, "nested", AccessibilityRole.Group, null, default);
            var child = N(2, 1, "count", AccessibilityRole.StaticText, null, default) with { Value = "Four" };
            var secure = N(3, 1, "password", AccessibilityRole.TextInput, "PIN", default) with
            { IsSecure = true, Live = AccessibilityLive.Assertive, ValueLength = 4 };
            var ordinary = N(4, -1, "ordinary", AccessibilityRole.Label, "Idle", default);
            void Update(params (int Index, int Priority, string Name)[] expected)
            {
                rig.Source.Set(new([root, nested, child, secure, ordinary], -1));
                var bus = rig.A11y;
                bus.Sync();
                lock (bus.Signals)
                {
                    var announcements = bus.Signals.Where(m => m.Interface == "org.a11y.atspi.Event.Object" && m.Member == "Announcement").ToArray();
                    Assert.Equal(expected.Length, announcements.Length);
                    for (int i = 0; i < expected.Length; i++)
                    {
                        var m = announcements[i];
                        Assert.Equal(rig.Window.PathOf(rig.Source.Tree.Nodes[expected[i].Index].Id), m.Path!.Value.Value);
                        Assert.Equal("siiva{sv}", m.Signature);
                        var body = m.ReadBody();
                        Assert.Equal("", (string)body[0]);
                        Assert.Equal(expected[i].Priority, (int)body[1]);
                        Assert.Equal(0, (int)body[2]);
                        var text = (DBusVariant)body[3];
                        Assert.Equal("s", text.Signature);
                        Assert.Equal(expected[i].Name, (string)text.Value);
                    }
                    bus.Signals.Clear();
                }
            }
            Update((0, 1, "Results"), (2, 1, "Four"));
            Update();
            nested = nested with { Live = AccessibilityLive.Assertive, Label = "Alert" };
            child = child with { Value = "Five" };
            secure = secure with { Label = "New PIN" };
            ordinary = ordinary with { Label = "Ready" };
            Update((1, 2, "Alert"), (2, 2, "Five"));
            child = child with { Value = null };
            Update((2, 2, ""));
            nested = nested with { Live = AccessibilityLive.Off, Label = "Muted" };
            child = child with { Value = "Six" };
            root = root with { Label = "More results" };
            Update((0, 1, "More results"));
            rig.Source.Set(new([root], -1));
            nested = nested with { Live = AccessibilityLive.Assertive };
            Update((1, 2, "Muted"), (2, 2, "Six"));
        });
    }
}
