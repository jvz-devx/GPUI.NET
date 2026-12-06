using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux.Accessibility;

internal sealed partial class AtspiBridge
{
    DBusMessage HandleCache(DBusMessage m)
    {
        if (m.Interface == Atspi.Introspectable && m.Member == "Introspect")
            return m.CreateReply("s", $"""
                <node><interface name="{Atspi.ICache}">
                <method name="GetItems"><arg direction="out" type="a{Atspi.CacheItem}"/></method>
                <signal name="AddAccessible"><arg type="{Atspi.CacheItem}"/></signal>
                <signal name="RemoveAccessible"><arg type="(so)"/></signal>
                </interface></node>
                """);
        if (m.Interface is not (null or Atspi.ICache) || m.Member != "GetItems")
            return m.CreateError(DBusNames.ErrorUnknownMethod, $"{m.Interface}.{m.Member}");
        if (m.Signature.Length != 0) return m.CreateError(Atspi.ErrorInvalidArgs, "GetItems takes no arguments");

        var windows = Windows;
        var app = Ref(Atspi.RootPath);
        var items = new List<object> { new object[] { app, app, Desktop ?? Atspi.Null, -1, windows.Length,
            new[] { Atspi.IAccessible, Atspi.IApplication }, AppName, (uint)AtspiRole.Application, "", new AtspiStateSet(0).ToWire() } };
        for (int i = 0; i < windows.Length; i++) items.AddRange(windows[i].CacheItems(i));
        return Atspi.Reply(m, "a" + Atspi.CacheItem, items.ToArray());
    }

    internal void CacheSignal(string member, string signature, object[] value, DBusConnection? via = null)
    {
        var bus = via ?? (Enabled ? _bus : null);
        if (bus is not { IsConnected: true }) return;
        try
        {
            bus.Send(DBusMessage.Signal(Atspi.CachePath, Atspi.ICache, member, signature, new object[] { value }));
            Interlocked.Increment(ref _events);
        }
        catch (DBusErrorException) { }
    }
}

internal sealed partial class AtspiWindow
{
    internal IEnumerable<object[]> CacheItems(int frameIndex)
    {
        var s = _s;
        var app = _bridge.Ref(Atspi.RootPath);
        yield return [_bridge.Ref(FramePath), app, app, frameIndex, s.Top.Count, FrameInterfaces, Title,
            (uint)AtspiRole.Frame, "", FrameStates().ToWire()];
        for (int i = 0; i < s.Keys.Length; i++) yield return NodeCacheItem(s, i);
    }

    object[] NodeCacheItem(Served s, int i)
    {
        var n = s.Tree.Nodes[i];
        return [_bridge.Ref(NodePath(s.Keys[i])), _bridge.Ref(Atspi.RootPath), _bridge.Ref(ParentPath(s, i)),
            s.IndexInParent(i), s.Children[i].Count, Interfaces(s, i).ToArray(), AtspiMap.Name(n),
            (uint)AtspiMap.Role(n), n.Description ?? "", AtspiMap.States(n).ToWire()];
    }
}
