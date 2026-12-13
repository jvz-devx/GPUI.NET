using System.Runtime.InteropServices;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// System services. Behaviour follows gpui_macos platform.rs; implementation is original.
public sealed unsafe partial class MacPlatform
{
    // NSApp is process-wide, so these notifications are too: every MacPlatform instance's callbacks run.
    static readonly List<Action> _onAppearance = new(), _onKeyboard = new(), _onDisplays = new(), _onScrollbars = new();

    internal WindowAppearance Appearance => (WindowAppearance)N.gpx_app_appearance();
    internal void OnAppearanceChange(Action callback) => _onAppearance.Add(callback);
    /// <summary>Forces light or dark for this app only (NSApp.appearance); null follows the system. Fires OnAppearanceChange.</summary>
    public void SetAppearanceOverride(WindowAppearance? appearance)
        => N.gpx_app_set_appearance(appearance is null ? -1 : (int)appearance.Value);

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
    void IPlatformBackend.OnKeyboardLayoutChange(Action callback) => _onKeyboard.Add(callback);
    // Runs on a later main-queue turn; Displays already reflects the change.
    void IPlatformBackend.OnDisplaysChange(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _onDisplays.Add(callback);
    }
    internal bool ShouldAutoHideScrollbars => N.gpx_auto_hide_scrollbars() != 0;
    internal ScrollbarSettings ScrollbarSettings =>
        new(ShouldAutoHideScrollbars, N.gpx_scrollbar_jump_to_click() != 0 ? ScrollbarTrackClick.JumpToClick : ScrollbarTrackClick.Page);
    internal void OnScrollbarSettingsChange(Action callback) => _onScrollbars.Add(callback);

    internal static void HandleAppEvent(int kind)
    {
        var list = kind switch { 1 => _onAppearance, 2 => _onKeyboard, 3 => _onDisplays, 4 => _onThermal, 5 => _onPower, 6 => _onScrollbars, _ => null };
        if (list is null) return;
        foreach (var cb in list.ToArray()) cb();
    }

    /// <summary>Return true when handled.</summary>
    internal static Func<MacWindow, bool>? CharacterPaletteHandler { get; set; }

    /// <summary>Return true when handled; the system handler is not called.</summary>
    internal Func<string, bool>? OpenUrlHandler { get; set; }
    /// <summary>Return true when handled; Finder is not activated.</summary>
    internal Func<string, bool>? RevealPathHandler { get; set; }

    internal static bool IsValidUrl(string url) { fixed (char* u = url) return N.gpx_url_check(u, url.Length) != 0; }

    internal void OpenUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!IsValidUrl(url)) throw new ArgumentException($"not an absolute URL with a scheme: '{url}'", nameof(url));
        if (OpenUrlHandler?.Invoke(url) == true) return;
        fixed (char* u = url)
            if (N.gpx_open_url(u, url.Length) == 0) Console.Error.WriteLine($"[gpx] no application could open '{url}'");
    }

    internal void RevealPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var full = Path.GetFullPath(path);
        if (!File.Exists(full) && !Directory.Exists(full)) throw new FileNotFoundException("RevealPath: path does not exist", full);
        if (RevealPathHandler?.Invoke(full) == true) return;
        fixed (char* p = full) N.gpx_reveal_path(p, full.Length);
    }

    Task<IReadOnlyList<string>?> IPlatformBackend.PromptForPaths(PathPromptOptions options)
    {
        var tcs = new TaskCompletionSource<IReadOnlyList<string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Begin(CreatePanel(options.Files, options.Directories, options.Multiple, save: false, options.Prompt, options.Directory, null),
            s => tcs.TrySetResult(s is null ? null : s.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        return tcs.Task;
    }

    Task<string?> IPlatformBackend.PromptForNewPath(string directory, string? suggestedName)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Begin(CreatePanel(false, false, false, save: true, null, directory, suggestedName), s => tcs.TrySetResult(string.IsNullOrEmpty(s) ? null : s));
        return tcs.Task;
    }

    /// <summary>Builds the panel without showing it: "files=1;dirs=0;multiple=0;save=0;dir=…;name=…;prompt=…".</summary>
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
