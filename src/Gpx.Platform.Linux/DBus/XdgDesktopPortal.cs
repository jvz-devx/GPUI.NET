// xdg-desktop-portal clients (lane L1): FileChooser (OpenFile/SaveFile with the Request/Response handle flow) and Settings
// (org.freedesktop.appearance color-scheme + SettingChanged). Behaviour follows upstream gpui_linux (platform.rs prompt_for_paths /
// prompt_for_new_path, xdg_desktop_portal.rs) and the portal documentation (flatpak.github.io/xdg-desktop-portal); upstream uses
// the ashpd crate, this is an original implementation over Gpx's own D-Bus client. Pure managed code (tested on macOS against a
// fake bus); the Linux platform wires it to IPlatform.PromptForPaths / PromptForNewPath / Appearance.
using System.Text;

namespace Gpx.Platform.Linux.DBus;

/// <summary>No xdg-desktop-portal (or no FileChooser backend) is available, or there is no session bus at all.</summary>
internal sealed class PortalNotFoundException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Names used by the portal clients.</summary>
internal static class Portal
{
    /// <summary>Bus name of the portal frontend.</summary>
    public const string BusName = "org.freedesktop.portal.Desktop";
    /// <summary>Object path of the portal frontend.</summary>
    public const string ObjectPath = "/org/freedesktop/portal/desktop";
    /// <summary>FileChooser interface.</summary>
    public const string FileChooser = "org.freedesktop.portal.FileChooser";
    /// <summary>Settings interface.</summary>
    public const string Settings = "org.freedesktop.portal.Settings";
    /// <summary>Request interface (Response signal, Close method).</summary>
    public const string Request = "org.freedesktop.portal.Request";
    /// <summary>Upstream's message when the file chooser portal is missing (gpui_linux platform.rs FILE_PICKER_PORTAL_MISSING).</summary>
    public const string FilePickerMissing = "Couldn't open file picker due to missing xdg-desktop-portal implementation.";

    /// <summary>The Request object path the portal will use for a handle_token: /org/freedesktop/portal/desktop/request/SENDER/TOKEN,
    /// where SENDER is our unique name without the leading ':' and with '.' replaced by '_'.</summary>
    public static string RequestPath(string uniqueName, string token) =>
        "/org/freedesktop/portal/desktop/request/" + uniqueName.TrimStart(':').Replace('.', '_') + "/" + token;

    /// <summary>Parent window identifier for an X11 window: "x11:" + XID in hex (portal "Window Identifiers").</summary>
    public static string X11Parent(nint xid) => xid == 0 ? "" : "x11:" + ((ulong)xid).ToString("x", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Encodes a path as the portal's 'ay' file name: UTF-8 bytes plus a terminating NUL.</summary>
    public static byte[] PathBytes(string path) { var b = Encoding.UTF8.GetBytes(path); Array.Resize(ref b, b.Length + 1); return b; }

    /// <summary>Local paths from the "uris" result (file:// only; percent-decoded). Non-file URIs are dropped, as upstream does.</summary>
    public static List<string> PathsFromUris(object? uris)
    {
        var list = new List<string>();
        if (uris is DBusVariant v) uris = v.Innermost(); // results are a{sv}: the value arrives as a variant holding 'as'
        if (uris is not object[] arr) return list;
        foreach (var o in arr)
            if (o is string s && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.IsFile) list.Add(u.LocalPath);
        return list;
    }

    /// <summary>Maps the Settings color-scheme value to an appearance: 1 = prefer dark → Dark; 0 (no preference), 2 (prefer light) and
    /// unknown values → Light (as upstream).</summary>
    public static WindowAppearance AppearanceFromColorScheme(uint scheme) => scheme == 1 ? WindowAppearance.Dark : WindowAppearance.Light;
}

/// <summary>org.freedesktop.portal.FileChooser over a bus connection. Each prompt subscribes to its Request's Response signal before
/// calling the method (no race with fast backends), and also fails (never hangs) when the portal leaves the bus or the connection
/// closes. Cancel and "other" responses give null, as upstream.</summary>
internal sealed class XdgFileChooser(DBusConnection connection)
{
    static int s_token;
    readonly Dictionary<string, TaskCompletionSource<(uint, Dictionary<object, object>)>> _active = new();

    /// <summary>Timeout for the OpenFile/SaveFile method call itself (the dialog may stay open longer; that wait has no timeout).</summary>
    public TimeSpan CallTimeout { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Response code of the last finished request (0 success, 1 cancelled, 2 other); -1 before any.</summary>
    public int LastResponse { get; private set; } = -1;
    /// <summary>Requests waiting for a Response.</summary>
    public int ActiveRequests { get { lock (_active) return _active.Count; } }
    /// <summary>Object paths of the requests waiting for a Response (tests close them).</summary>
    public string[] ActiveRequestPaths { get { lock (_active) return [.. _active.Keys]; } }

    /// <summary>OpenFile: title "Open File" / "Open Folder", modal, accept label = options.Prompt, multiple, directory mode when
    /// directories are requested (the portal cannot mix files and folders), current_folder = options.Directory.</summary>
    public async Task<IReadOnlyList<string>?> OpenFileAsync(string parentWindow, PathPromptOptions options)
    {
        var token = NewToken();
        var opts = new Dictionary<string, DBusVariant>
        {
            ["handle_token"] = DBusVariant.Of(token),
            ["modal"] = DBusVariant.Of(true),
            ["multiple"] = DBusVariant.Of(options.Multiple),
            ["directory"] = DBusVariant.Of(options.Directories),
        };
        if (!string.IsNullOrEmpty(options.Prompt)) opts["accept_label"] = DBusVariant.Of(options.Prompt);
        if (!string.IsNullOrEmpty(options.Directory)) opts["current_folder"] = DBusVariant.Of(Portal.PathBytes(options.Directory));
        string title = options.Directories ? "Open Folder" : "Open File";
        var result = await RunAsync("OpenFile", token, "ssa{sv}", parentWindow, title, opts).ConfigureAwait(false);
        return result is null ? null : Portal.PathsFromUris(result.GetValueOrDefault("uris"));
    }

    /// <summary>SaveFile: title "Save File", modal, current_folder = directory, current_name = suggestedName.</summary>
    public async Task<string?> SaveFileAsync(string parentWindow, string directory, string? suggestedName)
    {
        var token = NewToken();
        var opts = new Dictionary<string, DBusVariant>
        {
            ["handle_token"] = DBusVariant.Of(token),
            ["modal"] = DBusVariant.Of(true),
        };
        if (!string.IsNullOrEmpty(directory)) opts["current_folder"] = DBusVariant.Of(Portal.PathBytes(directory));
        if (!string.IsNullOrEmpty(suggestedName)) opts["current_name"] = DBusVariant.Of(suggestedName);
        var result = await RunAsync("SaveFile", token, "ssa{sv}", parentWindow, "Save File", opts).ConfigureAwait(false);
        if (result is null) return null;
        var paths = Portal.PathsFromUris(result.GetValueOrDefault("uris"));
        return paths.Count > 0 ? paths[0] : null;
    }

    static string NewToken() => "gpx" + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_" + Interlocked.Increment(ref s_token);

    async Task<Dictionary<object, object>?> RunAsync(string method, string token, string sig, params object[] args)
    {
        var c = connection;
        if (c.UniqueName is not { } me) throw new PortalNotFoundException(Portal.FilePickerMissing + " (not connected to a message bus)");
        var tcs = new TaskCompletionSource<(uint, Dictionary<object, object>)>(TaskCreationOptions.RunContinuationsAsynchronously);
        string expected = Portal.RequestPath(me, token);
        var subs = new List<IDisposable>();
        void OnResponse(DBusMessage m)
        {
            try
            {
                var body = m.ReadBody();
                tcs.TrySetResult((Convert.ToUInt32(body[0], System.Globalization.CultureInfo.InvariantCulture), body.Length > 1 && body[1] is Dictionary<object, object> d ? d : []));
            }
            catch (Exception e) { tcs.TrySetException(e); }
        }
        Action<Exception?> onClosed = e => tcs.TrySetException(new PortalNotFoundException("the D-Bus connection closed while the file dialog was open" + (e is null ? "" : ": " + e.Message), e));
        try
        {
            subs.Add(c.Subscribe(ResponseRule(expected), OnResponse));
            subs.Add(c.Subscribe(new DBusMatchRule { Sender = DBusNames.Bus, Interface = DBusNames.Bus, Member = "NameOwnerChanged", Path = DBusNames.BusPath,
                Args = new Dictionary<int, string> { [0] = Portal.BusName } }, m =>
            {
                try { if (m.ReadBody() is [_, _, string newOwner] && newOwner.Length == 0) tcs.TrySetException(new PortalNotFoundException("xdg-desktop-portal left the session bus while the file dialog was open")); }
                catch (DBusProtocolException) { }
            }));
            c.Closed += onClosed;
            lock (_active) _active[expected] = tcs;
            object[] reply;
            try { reply = await c.CallAsync(DBusMessage.MethodCall(Portal.BusName, Portal.ObjectPath, Portal.FileChooser, method, sig, args), CallTimeout).ConfigureAwait(false); }
            catch (DBusErrorException e) when (IsMissing(e)) { throw new PortalNotFoundException(Portal.FilePickerMissing + " (" + e.Message + ")", e); }
            if (reply is [ObjectPath handle] && handle.Value != expected)
            {
                // Portals older than handle_token support pick their own path: follow it (a Response sent before this is lost, as with every client).
                subs.Add(c.Subscribe(ResponseRule(handle.Value), OnResponse));
                lock (_active) { _active.Remove(expected); _active[handle.Value] = tcs; expected = handle.Value; }
            }
            var (code, results) = await tcs.Task.ConfigureAwait(false);
            LastResponse = (int)code;
            return code == 0 ? results : null;
        }
        catch (DBusErrorException e) when (e.ErrorName == DBusNames.ErrorDisconnected)
        {
            throw new PortalNotFoundException(Portal.FilePickerMissing + " (" + e.Message + ")", e);
        }
        finally
        {
            c.Closed -= onClosed;
            lock (_active) _active.Remove(expected);
            foreach (var s in subs) s.Dispose();
        }
    }

    static DBusMatchRule ResponseRule(string path) => new() { Interface = Portal.Request, Member = "Response", Path = path };

    static bool IsMissing(DBusErrorException e) => e.ErrorName is DBusNames.ErrorServiceUnknown or DBusNames.ErrorUnknownMethod or DBusNames.ErrorUnknownObject
        or "org.freedesktop.DBus.Error.UnknownInterface" or "org.freedesktop.DBus.Error.NameHasNoOwner";

    /// <summary>Closes every open dialog (Request.Close) and completes its prompt with null (the portal sends no Response after Close).</summary>
    public void CloseAll()
    {
        KeyValuePair<string, TaskCompletionSource<(uint, Dictionary<object, object>)>>[] all;
        lock (_active) all = [.. _active];
        foreach (var (path, tcs) in all)
        {
            try { connection.Send(new DBusMessage { Type = DBusMessageType.MethodCall, Destination = Portal.BusName, Path = new ObjectPath(path),
                Interface = Portal.Request, Member = "Close", Flags = DBusMessageFlags.NoReplyExpected }); }
            catch (DBusErrorException) { }
            tcs.TrySetResult((1u, []));
        }
    }
}

/// <summary>org.freedesktop.portal.Settings: reads org.freedesktop.appearance color-scheme and watches SettingChanged for it.</summary>
internal static class XdgSettings
{
    /// <summary>Namespace of the appearance settings.</summary>
    public const string AppearanceNamespace = "org.freedesktop.appearance";
    /// <summary>Key of the color scheme (u: 0 no preference, 1 prefer dark, 2 prefer light).</summary>
    public const string ColorSchemeKey = "color-scheme";

    /// <summary>Reads one setting: ReadOne (portal version 2+), falling back to the deprecated Read (which wraps the value in a second
    /// variant). Returns the innermost value.</summary>
    public static object ReadSetting(DBusConnection c, string ns, string key, TimeSpan timeout)
    {
        try
        {
            return ((DBusVariant)c.Call(DBusMessage.MethodCall(Portal.BusName, Portal.ObjectPath, Portal.Settings, "ReadOne", "ss", ns, key), timeout)[0]).Innermost();
        }
        catch (DBusErrorException e) when (e.ErrorName is DBusNames.ErrorUnknownMethod)
        {
            return ((DBusVariant)c.Call(DBusMessage.MethodCall(Portal.BusName, Portal.ObjectPath, Portal.Settings, "Read", "ss", ns, key), timeout)[0]).Innermost();
        }
    }

    /// <summary>The color-scheme value (see <see cref="ColorSchemeKey"/>).</summary>
    public static uint ReadColorScheme(DBusConnection c, TimeSpan timeout) =>
        Convert.ToUInt32(ReadSetting(c, AppearanceNamespace, ColorSchemeKey, timeout), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Calls onChange with the new color-scheme value for each SettingChanged(org.freedesktop.appearance, color-scheme, v).</summary>
    public static IDisposable WatchColorScheme(DBusConnection c, Action<uint> onChange) =>
        c.Subscribe(new DBusMatchRule
        {
            Interface = Portal.Settings, Member = "SettingChanged", Path = Portal.ObjectPath,
            Args = new Dictionary<int, string> { [0] = AppearanceNamespace, [1] = ColorSchemeKey },
        }, m =>
        {
            if (m.ReadBody() is [string ns, string key, DBusVariant v] && ns == AppearanceNamespace && key == ColorSchemeKey)
                onChange(Convert.ToUInt32(v.Innermost(), System.Globalization.CultureInfo.InvariantCulture));
        });
}
