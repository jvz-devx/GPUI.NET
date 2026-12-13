// Composition shared by the desktop hosts and the UI tests: key bindings, the embedded assets and the main window.
using System.Reflection;
using Gpx;
using Gpx.Components;

namespace InboxExample;

public static class InboxApp
{
    /// <summary>Binds Inbox's keys and the text input defaults. Call once at startup (the tests call it too).</summary>
    public static void Bind(App cx)
    {
        TextInputActions.EnsureBindings(cx);
        cx.BindKeys(
            new KeyBinding("down", new SelectNext(), InboxView.Context),
            new KeyBinding("j", new SelectNext(), InboxView.Context),
            new KeyBinding("up", new SelectPrevious(), InboxView.Context),
            new KeyBinding("k", new SelectPrevious(), InboxView.Context),
            new KeyBinding("secondary-f", new FocusFilter(), InboxView.Context),
            new KeyBinding("secondary-n", new ComposeMessage(), InboxView.Context));
    }

    /// <summary>Serves the avatars, photos and icons from the assembly and opens the main window.</summary>
    public static WindowHandle<InboxView> Open(App cx, Mailbox? mail = null, WindowOptions? options = null)
    {
        cx.AssetSource = new EmbeddedAssets(typeof(InboxApp).Assembly, "Inbox/");
        var mailbox = mail ?? new Mailbox();
        return cx.OpenWindow(options ?? new WindowOptions { Title = "Inbox", Bounds = new Bounds(100, 80, 1180, 760) },
            (w, c) => c.New<InboxView>(vc => new InboxView(mailbox, w, vc)));
    }
}

/// <summary>Assets embedded in an assembly (EmbeddedResource with LogicalName "Inbox/&lt;path&gt;", see Inbox.props).</summary>
sealed class EmbeddedAssets : IAssetSource
{
    readonly Assembly _assembly;
    readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);

    public EmbeddedAssets(Assembly assembly, string prefix)
    {
        _assembly = assembly;
        // MSBuild writes RecursiveDir with the build machine's separator.
        foreach (var name in assembly.GetManifestResourceNames())
            if (name.Replace('\\', '/') is var path && path.StartsWith(prefix, StringComparison.Ordinal)) _names[path[prefix.Length..]] = name;
    }

    public byte[]? Load(string path)
    {
        if (!_names.TryGetValue(path, out var name)) return null;
        using var stream = _assembly.GetManifestResourceStream(name);
        if (stream is null) return null;
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    public IReadOnlyList<string> List(string path) => _names.Keys.Where(k => k.StartsWith(path, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
}
