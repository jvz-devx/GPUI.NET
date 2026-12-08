// D-Bus core types (lane L1). Written from the D-Bus specification (dbus.freedesktop.org/doc/dbus-specification.html, "Type System",
// "Message Protocol"); no code from any D-Bus library. Pure managed code: runs on every OS, so the wire format is tested on macOS too.
namespace Gpx.Platform.Linux.DBus;

/// <summary>A D-Bus object path ('o'), e.g. <c>/org/freedesktop/portal/desktop</c>.</summary>
internal readonly record struct ObjectPath(string Value)
{
    /// <summary>The path text.</summary>
    public override string ToString() => Value;
    /// <summary>Whether s is a valid object path: "/" or "/"-separated non-empty elements of [A-Za-z0-9_], no trailing "/".</summary>
    public static bool IsValid(string s)
    {
        if (string.IsNullOrEmpty(s) || s[0] != '/') return false;
        if (s.Length == 1) return true;
        if (s[^1] == '/') return false;
        bool prevSlash = true;
        for (int i = 1; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '/') { if (prevSlash) return false; prevSlash = true; continue; }
            if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_')) return false;
            prevSlash = false;
        }
        return true;
    }
}

/// <summary>A D-Bus type signature ('g'), e.g. <c>a{sv}</c>.</summary>
internal readonly record struct Signature(string Value)
{
    /// <summary>The signature text.</summary>
    public override string ToString() => Value;
}

/// <summary>A variant ('v'): a value together with its single complete type signature.</summary>
internal sealed record DBusVariant(string Signature, object Value)
{
    /// <summary>Variant holding a string.</summary>
    public static DBusVariant Of(string s) => new("s", s);
    /// <summary>Variant holding a boolean.</summary>
    public static DBusVariant Of(bool b) => new("b", b);
    /// <summary>Variant holding a uint32.</summary>
    public static DBusVariant Of(uint u) => new("u", u);
    /// <summary>Variant holding an int32.</summary>
    public static DBusVariant Of(int i) => new("i", i);
    /// <summary>Variant holding a byte array ('ay').</summary>
    public static DBusVariant Of(byte[] bytes) => new("ay", bytes);
    /// <summary>Variant holding an object path.</summary>
    public static DBusVariant Of(ObjectPath o) => new("o", o);
    /// <summary>Unwraps nested variants (some services wrap a value twice, e.g. the old Settings.Read).</summary>
    public object Innermost() { object v = Value; while (v is DBusVariant inner) v = inner.Value; return v; }
}

/// <summary>Message types (header byte 1).</summary>
internal enum DBusMessageType : byte
{
    /// <summary>Not a valid type.</summary>
    Invalid = 0,
    /// <summary>Method call.</summary>
    MethodCall = 1,
    /// <summary>Method reply with returned data.</summary>
    MethodReturn = 2,
    /// <summary>Error reply.</summary>
    Error = 3,
    /// <summary>Signal emission.</summary>
    Signal = 4,
}

/// <summary>Message flags (header byte 2).</summary>
[Flags]
internal enum DBusMessageFlags : byte
{
    /// <summary>No flags.</summary>
    None = 0,
    /// <summary>The caller does not want a reply.</summary>
    NoReplyExpected = 0x1,
    /// <summary>The bus must not launch an owner for the destination name.</summary>
    NoAutoStart = 0x2,
    /// <summary>The caller is prepared to wait for interactive authorization.</summary>
    AllowInteractiveAuthorization = 0x4,
}

/// <summary>An error reply received for a method call (or a local failure reported with a D-Bus style error name).</summary>
internal sealed class DBusErrorException : Exception
{
    /// <summary>Creates the exception.</summary>
    public DBusErrorException(string errorName, string? message) : base(string.IsNullOrEmpty(message) ? errorName : errorName + ": " + message)
    { ErrorName = errorName; ErrorMessage = message; }
    /// <summary>The D-Bus error name, e.g. <c>org.freedesktop.DBus.Error.ServiceUnknown</c>.</summary>
    public string ErrorName { get; }
    /// <summary>The error's first string argument, if any.</summary>
    public string? ErrorMessage { get; }
}

/// <summary>Malformed data on the wire or a value that does not match its signature.</summary>
internal sealed class DBusProtocolException(string message) : Exception(message);

/// <summary>Well-known names and error names used by the client.</summary>
internal static class DBusNames
{
    /// <summary>The message bus itself.</summary>
    public const string Bus = "org.freedesktop.DBus";
    /// <summary>Object path of the message bus.</summary>
    public const string BusPath = "/org/freedesktop/DBus";
    /// <summary>Error: the destination name has no owner and cannot be activated.</summary>
    public const string ErrorServiceUnknown = "org.freedesktop.DBus.Error.ServiceUnknown";
    /// <summary>Error: the destination left the bus before replying.</summary>
    public const string ErrorNoReply = "org.freedesktop.DBus.Error.NoReply";
    /// <summary>Error: unknown method.</summary>
    public const string ErrorUnknownMethod = "org.freedesktop.DBus.Error.UnknownMethod";
    /// <summary>Error: unknown object.</summary>
    public const string ErrorUnknownObject = "org.freedesktop.DBus.Error.UnknownObject";
    /// <summary>Error: generic failure.</summary>
    public const string ErrorFailed = "org.freedesktop.DBus.Error.Failed";
    /// <summary>Local error name used when a call times out on our side.</summary>
    public const string ErrorTimeout = "org.freedesktop.DBus.Error.Timeout";
    /// <summary>Local error name used when the connection closes with calls in flight.</summary>
    public const string ErrorDisconnected = "org.freedesktop.DBus.Error.Disconnected";
}
