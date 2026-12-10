using System.Runtime.InteropServices;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// System services (PARITY 3.3). Behaviour follows gpui_macos platform.rs (window_appearance, open_url, reveal_path,
// prompt_for_paths, prompt_for_new_path, keyboard_layout, should_auto_hide_scrollbars); implementation is original.
public sealed unsafe partial class MacPlatform
{
    // NSApp is process-wide, so these notifications are too: every MacPlatform instance's callbacks run.
    static readonly List<Action> _onAppearance = new(), _onKeyboard = new(), _onDisplays = new();

    /// <summary>App-wide effective appearance (follows the system unless <see cref="SetAppearanceOverride"/> was used).</summary>
    internal WindowAppearance Appearance => (WindowAppearance)N.gpx_app_appearance();
    /// <inheritdoc/>
    internal void OnAppearanceChange(Action callback) => _onAppearance.Add(callback);
    /// <summary>Forces light or dark for this app only (NSApp.appearance); null follows the system. Fires OnAppearanceChange.</summary>
    public void SetAppearanceOverride(WindowAppearance? appearance)
        => N.gpx_app_set_appearance(appearance is null ? -1 : (int)appearance.Value);

    /// <inheritdoc/>
    internal KeyboardLayout KeyboardLayout
    {
        get
        {
            char* id = stackalloc char[256]; char* name = stackalloc char[256];
            int idLen, nameLen;
            if (N.gpx_keyboard_layout(id, 256, &idLen, name, 256, &nameLen) == 0) return new("", "");
            return new(new string(id, 0, Math.Min(idLen, 256)), new string(name, 0, Math.Min(nameLen, 256)));
        }
    }
    /// <inheritdoc/>
    internal void OnKeyboardLayoutChange(Action callback) => _onKeyboard.Add(callback);
    /// <summary>Called on the main thread, on a main-queue turn after NSApplicationDidChangeScreenParametersNotification (display
    /// connected, disconnected, rearranged or mode/refresh change). <see cref="Displays"/> already reflects the change.</summary>
    void IPlatformBackend.OnDisplaysChange(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _onDisplays.Add(callback);
    }
    /// <inheritdoc/>
    internal bool ShouldAutoHideScrollbars => N.gpx_auto_hide_scrollbars() != 0;

    internal static void HandleAppEvent(int kind)
    {
        var list = kind switch { 1 => _onAppearance, 2 => _onKeyboard, 3 => _onDisplays, 4 => _onThermal, 5 => _onPower, _ => null };
        if (list is null) return;
        foreach (var cb in list.ToArray()) cb();
    }

    /// <summary>Intercepts MacWindow.ShowCharacterPalette (tests: the palette is system UI): return true when handled.</summary>
    internal static Func<MacWindow, bool>? CharacterPaletteHandler { get; set; }

    /// <summary>Intercepts <see cref="OpenUrl"/> (tests, sandboxes): return true when handled; the system handler is not called.</summary>
    internal Func<string, bool>? OpenUrlHandler { get; set; }
    /// <summary>Intercepts <see cref="RevealPath"/>: return true when handled; Finder is not activated.</summary>
    internal Func<string, bool>? RevealPathHandler { get; set; }

    /// <summary>True when <paramref name="url"/> parses as an absolute URL with a scheme (NSURL).</summary>
    internal static bool IsValidUrl(string url) { fixed (char* u = url) return N.gpx_url_check(u, url.Length) != 0; }

    /// <inheritdoc/>
    internal void OpenUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!IsValidUrl(url)) throw new ArgumentException($"not an absolute URL with a scheme: '{url}'", nameof(url));
        if (OpenUrlHandler?.Invoke(url) == true) return;
        fixed (char* u = url)
            if (N.gpx_open_url(u, url.Length) == 0) Console.Error.WriteLine($"[gpx] no application could open '{url}'");
    }

    /// <inheritdoc/>
    internal void RevealPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var full = Path.GetFullPath(path);
        if (!File.Exists(full) && !Directory.Exists(full)) throw new FileNotFoundException("RevealPath: path does not exist", full);
        if (RevealPathHandler?.Invoke(full) == true) return;
        fixed (char* p = full) N.gpx_reveal_path(p, full.Length);
    }

    /// <inheritdoc/>
    internal Task<IReadOnlyList<string>?> PromptForPaths(PathPromptOptions options)
    {
        var tcs = new TaskCompletionSource<IReadOnlyList<string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Begin(CreatePanel(options.Files, options.Directories, options.Multiple, save: false, options.Prompt, options.Directory, null),
            s => tcs.TrySetResult(s is null ? null : s.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        return tcs.Task;
    }

    /// <inheritdoc/>
    internal Task<string?> PromptForNewPath(string directory, string? suggestedName = null)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Begin(CreatePanel(false, false, false, save: true, null, directory, suggestedName), s => tcs.TrySetResult(string.IsNullOrEmpty(s) ? null : s));
        return tcs.Task;
    }

    /// <summary>Builds the NSOpenPanel/NSSavePanel for these options without showing it and reports its configuration
    /// ("files=1;dirs=0;multiple=0;save=0;dir=…;name=…;prompt=…"). For tests: real panels are not driven automatically.</summary>
    internal static string DescribePathPrompt(PathPromptOptions? open = null, string? saveDirectory = null, string? saveName = null)
    {
        Callbacks.EnsureInstalled();
        nint panel = open is not null
            ? CreatePanel(open.Files, open.Directories, open.Multiple, false, open.Prompt, open.Directory, null)
            : CreatePanel(false, false, false, true, null, saveDirectory, saveName);
        try
        {
            char* buf = stackalloc char[2048];
            int n = N.gpx_prompt_describe(panel, buf, 2048);
            return new string(buf, 0, Math.Min(n, 2048));
        }
        finally { N.gpx_prompt_release(panel); }
    }

    static nint CreatePanel(bool files, bool dirs, bool multiple, bool save, string? prompt, string? dir, string? name)
    {
        var o = new GpxPathPrompt { Files = files ? 1 : 0, Directories = dirs ? 1 : 0, Multiple = multiple ? 1 : 0, Save = save ? 1 : 0 };
        prompt ??= ""; dir ??= ""; name ??= "";
        fixed (char* p = prompt) fixed (char* d = dir) fixed (char* nm = name)
            return N.gpx_prompt_create(&o, p, prompt.Length, d, dir.Length, nm, name.Length);
    }

    static void Begin(nint panel, Action<string?> done)
    {
        var h = GCHandle.Alloc(done);
        N.gpx_prompt_begin(panel, GCHandle.ToIntPtr(h));   // the native completion frees the handle via Callbacks.PromptDone
    }
}
