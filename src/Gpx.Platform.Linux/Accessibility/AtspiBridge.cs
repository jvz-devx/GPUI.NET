// AT-SPI2 bridge, process side (lane L2, PARITY 3.4 Linux, acceptance AX4). Upstream GPUI gets AT-SPI from AccessKit's Unix adapter
// (accesskit_unix over zbus); this is a clean-room implementation on lane L1's D-Bus client (DBus/*).
//
// Flow, as the AT-SPI2 architecture defines it: the session bus hosts org.a11y.Bus (at-spi-bus-launcher). Its org.a11y.Status
// properties IsEnabled / ScreenReaderEnabled say whether an assistive technology wants applications to expose themselves. While
// either is true the bridge asks org.a11y.Bus.GetAddress for the accessibility bus, connects to it, serves every object below
// /org/a11y/atspi/accessible (application root, one frame per window, one object per accessibility node) and embeds the
// application root into the registry (org.a11y.atspi.Socket.Embed on org.a11y.atspi.Registry). Only then do windows switch tree
// collection on (IPlatformAccessibility.Active), so an app with no assistive technology pays nothing, like Mac/Windows.
// GPX_LINUX_A11Y=0 or NO_AT_BRIDGE=1 turn the bridge off; GPX_LINUX_A11Y=1 enables it without waiting for org.a11y.Status.
using System.Globalization;
using System.Text;
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux.Accessibility;

/// <summary>Where the bridge gets its buses and how it posts work to the UI thread (tests pass fakes).</summary>
internal sealed class AtspiBridgeOptions
{
    /// <summary>The session bus (null: none). Called once, off the UI thread.</summary>
    public Func<DBusConnection?> SessionBus { get; init; } = () => null;
    /// <summary>Opens a connection to the accessibility bus address.</summary>
    public Func<string, DBusConnection> Connect { get; init; } = address => DBusConnection.Connect(address);
    /// <summary>Runs an action on the UI thread (inline when null).</summary>
    public Action<Action> Post { get; init; } = a => a();
    /// <summary>GPX_LINUX_A11Y: "0" off, "1" on without asking org.a11y.Status, anything else: follow org.a11y.Status.</summary>
    public string? Mode { get; init; }
    /// <summary>NO_AT_BRIDGE=1 (the GTK/Qt convention to keep the AT-SPI bridge out of a process).</summary>
    public bool NoAtBridge { get; init; }
    /// <summary>AT_SPI_BUS_ADDRESS: use this accessibility bus instead of asking org.a11y.Bus.</summary>
    public string? BusAddress { get; init; }
    /// <summary>Name of the application root (the process name).</summary>
    public string AppName { get; init; } = "gpx";

    public static AtspiBridgeOptions FromEnvironment(Func<DBusConnection?> sessionBus, Func<string, DBusConnection> connect, Action<Action> post) => new()
    {
        SessionBus = sessionBus, Connect = connect, Post = post,
        Mode = Environment.GetEnvironmentVariable("GPX_LINUX_A11Y"),
        NoAtBridge = Environment.GetEnvironmentVariable("NO_AT_BRIDGE") == "1",
        BusAddress = Environment.GetEnvironmentVariable("AT_SPI_BUS_ADDRESS") is { Length: > 0 } a ? a : null,
        AppName = AppNameFromProcess(),
    };

    static string AppNameFromProcess()
    {
        var n = AppDomain.CurrentDomain.FriendlyName;
        return string.IsNullOrEmpty(n) ? "gpx" : n;
    }
}

/// <summary>One per process (per LinuxPlatform): the application root on the accessibility bus and the windows below it.</summary>
internal sealed partial class AtspiBridge : IDisposable
{
    readonly AtspiBridgeOptions _o;
    readonly object _lock = new();
    readonly List<AtspiWindow> _windows = [];
    int _nextWindowId = 1;
    bool _started, _disposed, _enabling;
    bool _isEnabled, _screenReader;
    string _reason = "";
    int _generation;
    IDisposable? _statusWatch, _tree, _cache;
    DBusConnection? _session, _bus;
    object[]? _desktop;
    Task _last = Task.CompletedTask;

    public AtspiBridge(AtspiBridgeOptions options) => _o = options;

    /// <summary>True while connected to the accessibility bus and embedded in the registry.</summary>
    public bool Enabled { get; private set; }
    /// <summary>Human-readable state ("off: ...", "on (...): embedded as :1.42 under :1.0 /org/a11y/atspi/accessible/root").</summary>
    public string State { get; private set; } = "not started";
    /// <summary>Our unique name on the accessibility bus (the bus part of every reference we hand out).</summary>
    public string BusName => _bus?.UniqueName ?? "";
    /// <summary>The registry's desktop object we were embedded under, (so); null before embedding.</summary>
    public object[]? Desktop => _desktop;
    /// <summary>Application.Id as set by the registry.</summary>
    public int AppId { get; private set; }
    /// <summary>org.a11y.Status as last read (diagnostics/tests).</summary>
    public (bool IsEnabled, bool ScreenReaderEnabled) Status => (_isEnabled, _screenReader);
    /// <summary>AT-SPI event signals sent since start.</summary>
    public int EventsEmitted => _events;
    int _events;
    /// <summary>Method calls answered on the accessibility bus since start.</summary>
    public int CallsHandled => _calls;
    int _calls;
    /// <summary>The last asynchronous step (status read, enable); tests wait on it.</summary>
    public Task LastTask { get { lock (_lock) return _last; } }
    internal Action<Action> Post => _o.Post;
    internal string AppName => _o.AppName;

    // ---- windows ------------------------------------------------------------------------------------------------------------
    internal int NewWindowId() { lock (_lock) return _nextWindowId++; }

    internal void Register(AtspiWindow w)
    {
        bool start, enabled;
        lock (_lock)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(AtspiBridge));
            _windows.Add(w);
            start = !_started; _started = true;
            enabled = Enabled;
        }
        if (start) Start();
        if (enabled) { WindowAdded(w); w.Activate(); }
    }

    internal void Unregister(AtspiWindow w)
    {
        int index; bool last;
        lock (_lock)
        {
            index = _windows.IndexOf(w);
            if (index < 0) return;
            _windows.RemoveAt(index);
            last = _windows.Count == 0;
        }
        if (Enabled)
        {
            Emit(Atspi.RootPath, Atspi.EventObject, "ChildrenChanged", "remove", index, 0, new DBusVariant("(so)", Ref(w.FramePath)));
            w.EmitAllDefunct();
            Emit(w.FramePath, Atspi.EventWindow, "Destroy", "", 0, 0, DBusVariant.Of(w.Title));
        }
        if (last) Shutdown("the last window closed");
    }

    void WindowAdded(AtspiWindow w)
    {
        int index;
        lock (_lock) index = _windows.IndexOf(w);
        Emit(Atspi.RootPath, Atspi.EventObject, "ChildrenChanged", "add", index, 0, new DBusVariant("(so)", Ref(w.FramePath)));
        Emit(w.FramePath, Atspi.EventWindow, "Create", "", 0, 0, DBusVariant.Of(w.Title));
    }

    internal AtspiWindow[] Windows { get { lock (_lock) return [.. _windows]; } }
    internal int IndexOf(AtspiWindow w) { lock (_lock) return _windows.IndexOf(w); }

    /// <summary>A reference (so) to one of our objects.</summary>
    internal object[] Ref(string path) => Atspi.Ref(BusName, path);

    // ---- activation -----------------------------------------------------------------------------------------------------------
    void Start()
    {
        if (_o.NoAtBridge) { State = "off: disabled by NO_AT_BRIDGE=1"; return; }
        if (_o.Mode == "0") { State = "off: disabled by GPX_LINUX_A11Y=0"; return; }
        if (_o.Mode == "1") { Chain(() => Task.Run(() => SetStatus(true, null, "forced by GPX_LINUX_A11Y=1"))); return; }
        State = "waiting for org.a11y.Status";
        Chain(() => Task.Run(WatchStatusAsync));
    }

    void Chain(Func<Task> next) { lock (_lock) _last = _last.ContinueWith(_ => next(), TaskScheduler.Default).Unwrap(); }

    async Task WatchStatusAsync()
    {
        var session = _o.SessionBus();
        if (session is null) { State = "off: no session bus"; return; }
        _session = session;
        try
        {
            _statusWatch = session.Subscribe(new DBusMatchRule
            {
                Interface = Atspi.Properties, Member = "PropertiesChanged", Path = Atspi.BusPath,
                Args = new Dictionary<int, string> { [0] = Atspi.StatusInterface },
            }, OnStatusChanged);
        }
        catch (Exception e) when (e is DBusErrorException or DBusProtocolException) { State = "off: cannot watch org.a11y.Status: " + e.Message; return; }
        bool? enabled = null, reader = null;
        string? error = null;
        try { enabled = (bool)((DBusVariant)(await session.CallAsync(GetStatus("IsEnabled")).ConfigureAwait(false))[0]).Innermost(); }
        catch (Exception e) when (e is DBusErrorException or DBusProtocolException or InvalidCastException) { error = e.Message; }
        try { reader = (bool)((DBusVariant)(await session.CallAsync(GetStatus("ScreenReaderEnabled")).ConfigureAwait(false))[0]).Innermost(); }
        catch (Exception e) when (e is DBusErrorException or DBusProtocolException or InvalidCastException) { error ??= e.Message; }
        if (enabled is null && reader is null) { State = "off: org.a11y.Bus is not available (" + error + ")"; return; }
        await SetStatus(enabled, reader, "org.a11y.Status").ConfigureAwait(false);
    }

    static DBusMessage GetStatus(string property) =>
        DBusMessage.MethodCall(Atspi.BusName, Atspi.BusPath, Atspi.Properties, "Get", "ss", Atspi.StatusInterface, property);

    void OnStatusChanged(DBusMessage m)
    {
        try
        {
            var body = m.ReadBody();
            var changed = (Dictionary<object, object>)body[1];
            bool? e = changed.TryGetValue("IsEnabled", out var v1) ? (bool)((DBusVariant)v1).Innermost() : null;
            bool? r = changed.TryGetValue("ScreenReaderEnabled", out var v2) ? (bool)((DBusVariant)v2).Innermost() : null;
            if (e is null && r is null) return;
            Chain(() => Task.Run(() => SetStatus(e, r, "org.a11y.Status changed")));
        }
        catch (Exception ex) when (ex is DBusProtocolException or InvalidCastException or IndexOutOfRangeException) { }
    }

    Task SetStatus(bool? isEnabled, bool? screenReader, string reason)
    {
        bool want;
        lock (_lock)
        {
            if (_disposed) return Task.CompletedTask;
            if (isEnabled is { } a) _isEnabled = a;
            if (screenReader is { } b) _screenReader = b;
            want = _o.Mode == "1" || _isEnabled || _screenReader;
            _reason = _o.Mode == "1" ? "forced by GPX_LINUX_A11Y=1" : $"IsEnabled={_isEnabled}, ScreenReaderEnabled={_screenReader}";
            if (want && (Enabled || _enabling)) return Task.CompletedTask;
            if (!want && !Enabled && !_enabling) { State = "off: no assistive technology (" + _reason + ")"; return Task.CompletedTask; }
        }
        if (want) return EnableAsync();
        Disable("assistive technology gone (" + _reason + ")");
        return Task.CompletedTask;
    }

    async Task EnableAsync()
    {
        int gen;
        lock (_lock) { _enabling = true; gen = ++_generation; }
        DBusConnection? bus = null;
        try
        {
            string address;
            if (_o.BusAddress is { } a) address = a;
            else
            {
                var session = _session ?? _o.SessionBus() ?? throw new DBusErrorException(DBusNames.ErrorDisconnected, "no session bus to ask org.a11y.Bus for the accessibility bus");
                _session = session;
                address = (string)(await session.CallAsync(DBusMessage.MethodCall(Atspi.BusName, Atspi.BusPath, Atspi.BusInterface, "GetAddress")).ConfigureAwait(false))[0];
            }
            bus = _o.Connect(address);
            lock (_lock)
            {
                if (gen != _generation || _disposed) { bus.Dispose(); return; }
                _bus = bus;
                _tree = bus.RegisterObjectTree(Atspi.AccessiblePrefix, HandleCall);
                _cache = bus.RegisterObject(Atspi.CachePath, HandleCache);
            }
            bus.Closed += _ => { if (ReferenceEquals(_bus, bus)) Disable("the accessibility bus closed"); };
            var reply = await bus.CallAsync(DBusMessage.MethodCall(Atspi.Registry, Atspi.RootPath, Atspi.ISocket, "Embed", "(so)",
                new object[] { new object[] { bus.UniqueName ?? "", new ObjectPath(Atspi.RootPath) } })).ConfigureAwait(false);
            var desktop = (object[])reply[0];
            AtspiWindow[] windows;
            lock (_lock)
            {
                if (gen != _generation || _disposed) return;
                _desktop = desktop;
                Enabled = true; _enabling = false;
                State = $"on ({_reason}): embedded as {bus.UniqueName} under {desktop[0]} {desktop[1]}";
                windows = [.. _windows];
            }
            foreach (var w in windows) w.Activate();
        }
        catch (Exception e) when (e is DBusErrorException or DBusAuthException or DBusProtocolException or IOException or InvalidCastException or IndexOutOfRangeException)
        {
            lock (_lock)
            {
                if (gen != _generation) return;
                _enabling = false;
                _tree?.Dispose(); _tree = null;
                _cache?.Dispose(); _cache = null;
                if (ReferenceEquals(_bus, bus)) _bus = null;
                State = "off: cannot join the accessibility bus: " + e.Message;
            }
            bus?.Dispose();
        }
    }

    void Disable(string reason)
    {
        DBusConnection? bus;
        AtspiWindow[] windows;
        bool wasEnabled;
        lock (_lock)
        {
            _generation++;
            wasEnabled = Enabled;
            Enabled = false; _enabling = false;
            bus = _bus; _bus = null;
            _tree?.Dispose(); _tree = null;
            _cache?.Dispose(); _cache = null;
            _desktop = null;
            windows = [.. _windows];
            State = "off: " + reason;
        }
        foreach (var w in windows) w.Deactivate(bus is { IsConnected: true } && wasEnabled ? bus : null);
        if (bus is null) return;
        if (bus.IsConnected && wasEnabled)
        {
            try
            {
                bus.Send(new DBusMessage { Type = DBusMessageType.MethodCall, Destination = Atspi.Registry, Path = new ObjectPath(Atspi.RootPath),
                    Interface = Atspi.ISocket, Member = "Unembed", Flags = DBusMessageFlags.NoReplyExpected }
                    .WithBody("(so)", new object[] { new object[] { bus.UniqueName ?? "", new ObjectPath(Atspi.RootPath) } }));
            }
            catch (DBusErrorException) { }
        }
        bus.Dispose();
    }

    void Shutdown(string reason)
    {
        Disable(reason);
        lock (_lock) { _statusWatch?.Dispose(); _statusWatch = null; _started = false; }
    }

    /// <summary>Leaves the accessibility bus (Unembed) and stops watching org.a11y.Status.</summary>
    public void Dispose()
    {
        lock (_lock) { if (_disposed) return; }
        Shutdown("bridge disposed");
        lock (_lock) _disposed = true;
    }

    // ---- events -------------------------------------------------------------------------------------------------------------
    /// <summary>Sends an AT-SPI event signal (siiva{sv}) from one of our objects while enabled; returns false when not sent.</summary>
    internal bool Emit(string path, string iface, string member, string detail, int detail1, int detail2, DBusVariant anyData, DBusConnection? via = null)
    {
        var bus = via ?? (Enabled ? _bus : null);
        if (bus is null || !bus.IsConnected) return false;
        try
        {
            bus.Send(DBusMessage.Signal(path, iface, member, Atspi.EventSignature, detail, detail1, detail2, anyData, new Dictionary<string, DBusVariant>()));
            Interlocked.Increment(ref _events);
            return true;
        }
        catch (DBusErrorException) { return false; }
    }

    // ---- calls --------------------------------------------------------------------------------------------------------------
    DBusMessage? HandleCall(DBusMessage m)
    {
        Interlocked.Increment(ref _calls);
        try
        {
            string path = m.Path!.Value.Value;
            if (path == Atspi.RootPath) return HandleRoot(m);
            if (path.Length > Atspi.AccessiblePrefix.Length + 2 && path[Atspi.AccessiblePrefix.Length + 1] == 'w')
            {
                var rest = path[(Atspi.AccessiblePrefix.Length + 2)..];
                int slash = rest.IndexOf('/');
                var idText = slash < 0 ? rest : rest[..slash];
                if (int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out int wid))
                {
                    int key = -1;
                    bool ok = slash < 0 || (rest.Length > slash + 2 && rest[slash + 1] == 'n'
                        && int.TryParse(rest.AsSpan(slash + 2), NumberStyles.None, CultureInfo.InvariantCulture, out key));
                    if (ok)
                    {
                        foreach (var w in Windows) if (w.Id == wid) return w.Handle(key, m);
                        return AtspiWindow.HandleGone(m);
                    }
                }
            }
            return m.CreateError(DBusNames.ErrorUnknownObject, $"no accessible object at {path}");
        }
        catch (Exception e) when (e is InvalidCastException or IndexOutOfRangeException or NullReferenceException or DBusProtocolException or ArgumentException)
        {
            return m.CreateError(Atspi.ErrorInvalidArgs, $"{m.Interface}.{m.Member}({m.Signature}): {e.Message}");
        }
    }

    DBusMessage? HandleRoot(DBusMessage m)
    {
        var windows = Windows;
        switch (m.Interface)
        {
            case Atspi.Properties: return AtspiProps.Handle(m, [Atspi.IAccessible, Atspi.IApplication], RootProperty, SetRootProperty);
            case Atspi.Introspectable: return AtspiProps.Introspect(m, [Atspi.IAccessible, Atspi.IApplication]);
            case Atspi.IApplication when m.Member == "GetLocale": return m.CreateReply("s", "");
            case Atspi.IAccessible or null:
                switch (m.Member)
                {
                    case "GetChildAtIndex":
                    {
                        int i = (int)m.ReadBody()[0];
                        return Atspi.Reply(m, "(so)", i >= 0 && i < windows.Length ? Ref(windows[i].FramePath) : Atspi.Null);
                    }
                    case "GetChildren": return Atspi.Reply(m, "a(so)", windows.Select(w => (object)Ref(w.FramePath)).ToArray());
                    case "GetIndexInParent": return m.CreateReply("i", -1);
                    case "GetRelationSet": return Atspi.Reply(m, "a(ua(so))", Array.Empty<object>());
                    case "GetRole": return m.CreateReply("u", (uint)AtspiRole.Application);
                    case "GetRoleName" or "GetLocalizedRoleName": return m.CreateReply("s", "application");
                    case "GetState": return m.CreateReply("au", new AtspiStateSet(0).ToWire());
                    case "GetAttributes": return m.CreateReply("a{ss}", new Dictionary<string, string> { ["toolkit"] = "Gpx" });
                    case "GetApplication": return Atspi.Reply(m, "(so)", Ref(Atspi.RootPath));
                    case "GetInterfaces": return Atspi.Reply(m, "as", new[] { Atspi.IAccessible, Atspi.IApplication });
                }
                break;
        }
        return m.CreateError(DBusNames.ErrorUnknownMethod, $"{m.Interface}.{m.Member} is not implemented by the application root");
    }

    DBusVariant? RootProperty(string iface, string name) => (iface, name) switch
    {
        (Atspi.IAccessible, "Name") => DBusVariant.Of(_o.AppName),
        (Atspi.IAccessible, "Description" or "Locale" or "AccessibleId" or "HelpText") => DBusVariant.Of(""),
        (Atspi.IAccessible, "Parent") => new DBusVariant("(so)", _desktop ?? Atspi.Null),
        (Atspi.IAccessible, "ChildCount") => DBusVariant.Of(Windows.Length),
        (Atspi.IApplication, "ToolkitName") => DBusVariant.Of("Gpx"),
        (Atspi.IApplication, "Version") => DBusVariant.Of(typeof(AtspiBridge).Assembly.GetName().Version?.ToString() ?? "0"),
        (Atspi.IApplication, "AtspiVersion") => DBusVariant.Of(Atspi.ProtocolVersion),
        (Atspi.IApplication, "Id") => DBusVariant.Of(AppId),
        _ => null,
    };

    DBusMessage SetRootProperty(DBusMessage m, string iface, string name, DBusVariant value)
    {
        if (iface == Atspi.IApplication && name == "Id") { AppId = Convert.ToInt32(value.Innermost(), CultureInfo.InvariantCulture); return m.CreateReply(); }
        return m.CreateError(Atspi.ErrorPropertyReadOnly, $"{iface}.{name} is read-only");
    }
}

/// <summary>org.freedesktop.DBus.Properties and Introspectable for our objects.</summary>
internal static class AtspiProps
{
    public static readonly Dictionary<string, string[]> Names = new()
    {
        [Atspi.IAccessible] = ["Name", "Description", "Parent", "ChildCount", "Locale", "AccessibleId", "HelpText"],
        [Atspi.IApplication] = ["ToolkitName", "Version", "AtspiVersion", "Id"],
        [Atspi.IComponent] = [],
        [Atspi.IHyperlink] = ["NAnchors", "StartIndex", "EndIndex"],
        [Atspi.IAction] = ["NActions"],
        [Atspi.IText] = ["CharacterCount", "CaretOffset"],
        [Atspi.IValue] = ["MinimumValue", "MaximumValue", "MinimumIncrement", "CurrentValue", "Text"],
        [Atspi.ISelection] = ["NSelectedChildren"],
        [Atspi.ITable] = ["NRows", "NColumns", "Caption", "Summary", "NSelectedRows", "NSelectedColumns"],
        [Atspi.ITableCell] = ["ColumnSpan", "Position", "RowSpan", "Table"],
    };

    public static DBusMessage Handle(DBusMessage m, IReadOnlyList<string> interfaces, Func<string, string, DBusVariant?> get,
        Func<DBusMessage, string, string, DBusVariant, DBusMessage>? set)
    {
        var body = m.ReadBody();
        string iface = (string)body[0];
        switch (m.Member)
        {
            case "Get":
            {
                string name = (string)body[1];
                if (!interfaces.Contains(iface)) return m.CreateError(Atspi.ErrorUnknownInterface, $"no interface {iface} on {m.Path}");
                return get(iface, name) is { } v ? m.CreateReply("v", v) : m.CreateError(Atspi.ErrorUnknownProperty, $"no property {iface}.{name}");
            }
            case "GetAll":
            {
                var d = new Dictionary<string, DBusVariant>();
                if (interfaces.Contains(iface) && Names.TryGetValue(iface, out var names))
                    foreach (var n in names) if (get(iface, n) is { } v) d[n] = v;
                return m.CreateReply("a{sv}", d);
            }
            case "Set":
            {
                string name = (string)body[1];
                if (!interfaces.Contains(iface)) return m.CreateError(Atspi.ErrorUnknownInterface, $"no interface {iface} on {m.Path}");
                if (set is null) return m.CreateError(Atspi.ErrorPropertyReadOnly, $"{iface}.{name} is read-only");
                return set(m, iface, name, (DBusVariant)body[2]);
            }
            default: return m.CreateError(DBusNames.ErrorUnknownMethod, $"{Atspi.Properties}.{m.Member}");
        }
    }

    public static DBusMessage Introspect(DBusMessage m, IReadOnlyList<string> interfaces)
    {
        var sb = new StringBuilder("<!DOCTYPE node PUBLIC \"-//freedesktop//DTD D-BUS Object Introspection 1.0//EN\" \"http://www.freedesktop.org/standards/dbus/1.0/introspect.dtd\">\n<node>\n");
        foreach (var i in interfaces.Append(Atspi.Properties).Append(Atspi.Introspectable))
        {
            if (i == Atspi.IHyperlink)
            {
                sb.AppendLine("""
                  <interface name="org.a11y.atspi.Hyperlink">
                    <property name="NAnchors" type="i" access="read"/>
                    <property name="StartIndex" type="i" access="read"/>
                    <property name="EndIndex" type="i" access="read"/>
                    <method name="GetObject"><arg direction="in" type="i"/><arg direction="out" type="(so)"/></method>
                    <method name="GetURI"><arg direction="in" type="i"/><arg direction="out" type="s"/></method>
                    <method name="IsValid"><arg direction="out" type="b"/></method>
                  </interface>
                  """);
                continue;
            }
            sb.Append("  <interface name=\"").Append(i);
            if (i != Atspi.IEditableText) { sb.Append("\"/>\n"); continue; }
            sb.Append("\">\n");
            foreach (var (method, signature) in AtspiWindow.EditSignatures)
            {
                sb.Append("<method name=\"").Append(method).Append("\">");
                foreach (char type in signature) sb.Append("<arg direction=\"in\" type=\"").Append(type).Append("\"/>");
                if (method != "CopyText") sb.Append("<arg direction=\"out\" type=\"b\"/>");
                sb.Append("</method>\n");
            }
            sb.Append("</interface>\n");
        }
        sb.Append("</node>\n");
        return m.CreateReply("s", sb.ToString());
    }
}
