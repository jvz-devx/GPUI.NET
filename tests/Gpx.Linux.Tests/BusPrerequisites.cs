using Gpx.Platform.Linux.DBus;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class BusPrerequisites
{
    public static DBusConnection Connect(string address, string bus)
    {
        var sockets = DBusAddressEntry.Parse(address).Select(entry => entry.UnixSocket).OfType<string>().ToArray();
        if (sockets.Length > 0 && sockets.All(path => path.StartsWith('/') && !File.Exists(path) && !Directory.Exists(path)))
            throw new TestSkippedException($"no {bus} bus socket at {string.Join(", ", sockets)}");
        return DBusConnection.Connect(address, timeout: TimeSpan.FromSeconds(3));
    }
}
