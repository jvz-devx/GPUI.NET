using System.Net.Sockets;
using Gpx.Platform.Linux.DBus;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class BusPrerequisites
{
    public static DBusConnection Connect(string address, string bus, Action<Action>? post = null)
    {
        var sockets = ReadUnixSockets(address);
        if (sockets.All(SocketIsMissing))
            throw new TestSkippedException($"no {bus} bus socket at {string.Join(", ", sockets)}");
        return DBusConnection.Connect(address, post, TimeSpan.FromSeconds(3));
    }

    public static string[] ReadUnixSockets(string address)
    {
        var sockets = new List<string>();
        foreach (var entry in DBusAddressEntry.Parse(address))
        {
            if (entry.UnixSocket is not { } path) continue;
            int prefixLength = entry.Keys.ContainsKey("path") ? 0 : 1;
            if (path.Length <= prefixLength || path.AsSpan(prefixLength).Contains('\0'))
                throw new FormatException("D-Bus address has an empty or invalid Unix socket name");
            try { _ = new UnixDomainSocketEndPoint(path); }
            catch (ArgumentException error) { throw new FormatException("D-Bus address has an invalid Unix socket name", error); }
            sockets.Add(path);
        }
        if (sockets.Count == 0) throw new FormatException("D-Bus address has no connectable Unix socket");
        return sockets.ToArray();
    }

    static bool SocketIsMissing(string path)
    {
        if (path.StartsWith('\0')) return false;
        try { File.GetAttributes(path); return false; }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException) { return true; }
    }
}
