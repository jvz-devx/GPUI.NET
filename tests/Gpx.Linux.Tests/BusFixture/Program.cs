using Gpx.Platform.Linux.DBus;

using var bus = DBusConnection.Connect(args[0]);
using var modernPower = bus.RegisterObject("/org/freedesktop/UPower/PowerProfiles", message =>
    message.CreateReply());
using var legacyPower = bus.RegisterObject("/net/hadess/PowerProfiles", message =>
    message.CreateReply("v", DBusVariant.Of("balanced")));
using var atspi = bus.RegisterObject("/org/a11y/bus", message => message.Member == "GetAddress"
    ? message.CreateReply("s", args[1])
    : message.CreateReply("v", DBusVariant.Of(false)));

foreach (string name in args.Skip(2))
{
    var reply = bus.Call(DBusMessage.MethodCall(DBusNames.Bus, DBusNames.BusPath, DBusNames.Bus, "RequestName", "su", name, 0u));
    if (reply is not [1u]) throw new InvalidOperationException($"Failed to own {name}");
}
Console.WriteLine("READY");
Console.ReadLine();
