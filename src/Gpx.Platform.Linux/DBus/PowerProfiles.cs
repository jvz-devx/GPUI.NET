// System power mode from power-profiles-daemon (lane L4, N1). Behaviour follows upstream gpui_linux power.rs monitor_power_mode @7c643f45:
// both bus names are watched (org.freedesktop.UPower.PowerProfiles, the name since daemon 0.20, preferred; net.hadess.PowerProfiles for
// older daemons); the watch is set up before the first read; every PropertiesChanged on either object and every owner change of either
// name re-reads ActiveProfile without a property cache, first answer wins; the mode is reported when it differs from the last report
// (the first read is always reported, Unknown included); the connection closing reports Unknown. Profile names: power-saver = LowPower,
// balanced = Balanced, performance = HighPower, anything else = Unknown. Upstream uses zbus; this is an original implementation over
// Gpx's own D-Bus client (tested on every OS against the in-process fake bus).
using System.Globalization;

namespace Gpx.Platform.Linux.DBus;

/// <summary>Names and rules of power-profiles-daemon.</summary>
internal static class PowerProfiles
{
    /// <summary>(bus name = interface name, object path), in the order they are asked.</summary>
    public static readonly (string Service, string Path)[] Services =
    [
        ("org.freedesktop.UPower.PowerProfiles", "/org/freedesktop/UPower/PowerProfiles"),
        ("net.hadess.PowerProfiles", "/net/hadess/PowerProfiles"),
    ];
    /// <summary>The property holding the active profile name.</summary>
    public const string ActiveProfile = "ActiveProfile";
    /// <summary>org.freedesktop.DBus.Properties.</summary>
    public const string PropertiesInterface = "org.freedesktop.DBus.Properties";
    /// <summary>The system bus address when DBUS_SYSTEM_BUS_ADDRESS is not set (D-Bus specification, "Well-known Message Bus Instances").</summary>
    public const string DefaultSystemBusAddress = "unix:path=/var/run/dbus/system_bus_socket";

    /// <summary>Maps a profile name to a power mode without guessing: unknown names are Unknown.</summary>
    public static PowerMode ModeFromProfile(string? profile) => profile switch
    {
        "power-saver" => PowerMode.LowPower,
        "balanced" => PowerMode.Balanced,
        "performance" => PowerMode.HighPower,
        _ => PowerMode.Unknown,
    };

    /// <summary>DBUS_SYSTEM_BUS_ADDRESS, else the specification's default socket.</summary>
    public static string SystemBusAddress(Func<string, string?>? env = null)
    {
        var a = (env ?? Environment.GetEnvironmentVariable)("DBUS_SYSTEM_BUS_ADDRESS");
        return string.IsNullOrWhiteSpace(a) ? DefaultSystemBusAddress : a;
    }
}

/// <summary>Watches power-profiles-daemon on a bus connection and reports the power mode (see the file header for the rules). onChange
/// runs on a thread-pool thread, one call at a time, never after Dispose. The connection should not post handlers to the UI thread
/// (post: null): re-reads are blocking calls made off the connection's reader thread.</summary>
internal sealed class PowerProfilesMonitor(DBusConnection connection, Action<PowerMode> onChange, TimeSpan? callTimeout = null) : IDisposable
{
    readonly TimeSpan _timeout = callTimeout ?? TimeSpan.FromSeconds(2);
    readonly List<IDisposable> _subscriptions = [];
    readonly object _gate = new(), _publish = new();
    bool _running, _again, _disposed, _closed, _started;
    PowerMode? _previous;
    int _reads;

    /// <summary>Re-reads done so far.</summary>
    public int Reads => Volatile.Read(ref _reads);
    /// <summary>Which name answered the last read and with what ("org.freedesktop.UPower.PowerProfiles ActiveProfile=balanced"), or why
    /// none did.</summary>
    public string LastSource { get; private set; } = "not read yet";

    /// <summary>Subscribes to PropertiesChanged and NameOwnerChanged for both names (AddMatch, blocking with the call timeout), then
    /// starts the first read. Call once, off the UI thread.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed) return;
            _started = true;
        }
        connection.Closed += OnClosed;
        foreach (var (service, path) in PowerProfiles.Services)
        {
            var args = new Dictionary<int, string> { [0] = service };
            _subscriptions.Add(connection.Subscribe(new DBusMatchRule
            {
                Interface = PowerProfiles.PropertiesInterface, Member = "PropertiesChanged", Path = path, Args = args,
            }, _ => Refresh(), _timeout));
            _subscriptions.Add(connection.Subscribe(new DBusMatchRule
            {
                Sender = DBusNames.Bus, Interface = DBusNames.Bus, Member = "NameOwnerChanged", Path = DBusNames.BusPath, Args = args,
            }, _ => Refresh(), _timeout));
        }
        if (!connection.IsConnected) OnClosed(connection.CloseReason);
        else Refresh();
    }

    /// <summary>Queues a re-read. Reads never overlap; a request during a read makes one more read after it.</summary>
    void Refresh()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_running) { _again = true; return; }
            _running = true;
        }
        ThreadPool.UnsafeQueueUserWorkItem(_ => ReadLoop(), null);
    }

    void ReadLoop()
    {
        while (true)
        {
            lock (_gate) _again = false;
            var mode = Read(out var source);
            Interlocked.Increment(ref _reads);
            LastSource = source;
            lock (_publish)
            {
                if (!_closed && _previous != mode)
                {
                    _previous = mode;
                    onChange(mode);
                }
            }
            lock (_gate)
            {
                if (!_again || _disposed) { _running = false; return; }
            }
        }
    }

    PowerMode Read(out string source)
    {
        var errors = new List<string>();
        foreach (var (service, path) in PowerProfiles.Services)
        {
            try
            {
                var reply = connection.Call(DBusMessage.MethodCall(service, path, PowerProfiles.PropertiesInterface, "Get", "ss", service, PowerProfiles.ActiveProfile), _timeout);
                if (reply is [DBusVariant v] && v.Innermost() is string profile)
                {
                    source = service + " " + PowerProfiles.ActiveProfile + "=" + profile;
                    return PowerProfiles.ModeFromProfile(profile);
                }
                errors.Add(service + ": ActiveProfile is not a string");
            }
            catch (DBusErrorException e) { errors.Add(service + ": " + e.ErrorName); }
            catch (DBusProtocolException e) { errors.Add(service + ": " + e.Message); }
        }
        source = "no power-profiles-daemon (" + string.Join("; ", errors) + ")";
        return PowerMode.Unknown;
    }

    void OnClosed(Exception? reason)
    {
        lock (_publish)
        {
            if (_closed) return;
            _closed = true;
            LastSource = "the bus connection closed" + (reason is null ? "" : ": " + reason.Message);
            onChange(PowerMode.Unknown); // upstream: the notification streams ending report Unknown
        }
    }

    /// <summary>Stops watching (RemoveMatch); no onChange call starts after this returns.</summary>
    public void Dispose()
    {
        lock (_gate) _disposed = true;
        lock (_publish) _closed = true;
        connection.Closed -= OnClosed;
        foreach (var s in _subscriptions) s.Dispose();
        _subscriptions.Clear();
    }

    /// <summary>For logs: the last read's source and the number of reads.</summary>
    public override string ToString() => LastSource + " (" + Reads.ToString(CultureInfo.InvariantCulture) + " reads)";
}
