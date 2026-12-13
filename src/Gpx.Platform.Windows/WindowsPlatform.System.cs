// System integration (upstream gpui_windows platform.rs, display.rs, keyboard.rs, events.rs). Upstream reads appearance and
// scrollbar auto-hide through WinRT UISettings; Gpx reads the per-user registry values behind them (read-only RegGetValueW).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsPlatform
{
    const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    const string AccessibilityKey = @"Control Panel\Accessibility";
    readonly List<Action> _onAppearance = [], _onKeyboardLayout = [], _onScrollbarSettings = [];
    WindowAppearance? _appearance;
    ScrollbarSettings? _scrollbarSettings;
    RegistryValueWatcher? _scrollbarWatcher;
    internal string ScrollbarAccessibilityKey { get; set; } = AccessibilityKey;

    // Id = the HMONITOR's low 32 bits; bounds are in the monitor's own logical pixels, like upstream.
    internal IReadOnlyList<PlatformDisplay> Displays
    {
        get
        {
            var monitors = EnumMonitors();
            var list = new List<PlatformDisplay>(monitors.Count);
            foreach (var m in monitors) if (Display(m) is { } d) list.Add(d);
            return DisplaysForTest is { } rewrite ? rewrite(list) : list;
        }
    }

    static List<nint> EnumMonitors()
    {
        var monitors = new List<nint>();
        var h = GCHandle.Alloc(monitors);
        try { User32.EnumDisplayMonitors(0, null, &CollectMonitor, GCHandle.ToIntPtr(h)); }
        finally { h.Free(); }
        return monitors;
    }

    [UnmanagedCallersOnly]
    static int CollectMonitor(nint monitor, nint hdc, RECT* rect, nint data)
    {
        try { if (data != 0 && GCHandle.FromIntPtr(data).Target is List<nint> list) list.Add(monitor); }
        catch (Exception) { return 0; } // stop enumerating; never leave an [UnmanagedCallersOnly] method with an exception
        return 1;
    }

    internal DecodedImage? DecodeImage(ReadOnlySpan<byte> data) => Imaging.WicImageDecoder.Decode(data);
    internal RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) => Imaging.D2DSvgRasterizer.Rasterize(svg, size);
    internal RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput) =>
        Imaging.D2DSvgRasterizer.Rasterize(svg, size, unitToOutput);

    internal static uint DisplayIdOf(nint monitor) => (uint)((ulong)monitor & 0xFFFFFFFF);

    internal static nint MonitorById(uint id)
    {
        foreach (var m in EnumMonitors()) if (DisplayIdOf(m) == id) return m;
        return 0;
    }

    internal static uint MonitorDpi(nint monitor, uint fallback)
    {
        uint dx, dy;
        return Shcore.GetDpiForMonitor(monitor, Shcore.MDT_EFFECTIVE_DPI, &dx, &dy) == 0 && dx > 0 ? dx : fallback;
    }

    internal static PlatformDisplay? Display(nint monitor)
    {
        var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
        if (User32.GetMonitorInfoW(monitor, &info) == 0) return null;
        float scale = MonitorDpi(monitor, 96) / 96f;
        var mode = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
        float hz = User32.EnumDisplaySettingsW(info.szDevice, User32.ENUM_CURRENT_SETTINGS, &mode) != 0 && mode.dmDisplayFrequency > 1
            ? mode.dmDisplayFrequency : 0f; // 0/1 = "hardware default", reported as unknown
        static Bounds Logical(RECT r, float s) => new(new Point(r.left / s, r.top / s), new Size((r.right - r.left) / s, (r.bottom - r.top) / s));
        return new PlatformDisplay(DisplayIdOf(monitor), (info.dwFlags & User32.MONITORINFOF_PRIMARY) != 0,
            Logical(info.rcMonitor, scale), Logical(info.rcWork, scale), scale, hz);
    }

    // Appearance: AppsUseLightTheme (missing = Light); WM_SETTINGCHANGE "ImmersiveColorSet" reaches every window, the cache detects it once.
    internal WindowAppearance Appearance => _appearance ??= ReadAppearance();

    internal static WindowAppearance ReadAppearance() =>
        Advapi32.ReadDword(Advapi32.HKEY_CURRENT_USER, PersonalizeKey, "AppsUseLightTheme") == 0 ? WindowAppearance.Dark : WindowAppearance.Light;

    internal void OnAppearanceChange(Action callback) => _onAppearance.Add(callback);

    internal void OnSettingChange(nint lParam)
    {
        string? section = lParam == 0 ? null : new string((char*)lParam);
        if (section == "ImmersiveColorSet")
        {
            var before = Appearance;
            var now = ReadAppearance();
            if (now != before)
            {
                _appearance = now;
                foreach (var w in Windows.Values) w.ApplyTitleBarAppearance(now);
                foreach (var cb in _onAppearance.ToArray()) cb();
            }
        }
        if (section is null or "Accessibility" or "Policy" or AccessibilityKey or "ImmersiveColorSet")
            RefreshScrollbarSettings();
    }

    // Id = the KLID (e.g. "00000409"), Name = its "Layout Text" from HKLM (e.g. "US").
    internal KeyboardLayout KeyboardLayout
    {
        get
        {
            char* buf = stackalloc char[User32.KL_NAMELENGTH];
            if (User32.GetKeyboardLayoutNameW(buf) == 0) return new KeyboardLayout("unknown", "unknown");
            string id = new(buf);
            string name = Advapi32.ReadString(Advapi32.HKEY_LOCAL_MACHINE, @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts\" + id, "Layout Text") ?? id;
            return new KeyboardLayout(id, name);
        }
    }

    internal void OnKeyboardLayoutChange(Action callback) => _onKeyboardLayout.Add(callback);

    // Posted so the callbacks run after WM_INPUTLANGCHANGE, when the new layout is active.
    internal void OnInputLanguageChange() => _dispatcher.DispatchOnMainThread(() => { foreach (var cb in _onKeyboardLayout.ToArray()) cb(); });

    // Windows 11 "Always show scrollbars" off (the default) = DynamicScrollbars 1 = auto-hide.
    internal ScrollbarSettings ReadScrollbarSettings() =>
        WindowsScrollbarSettings.FromDynamicScrollbars(Advapi32.ReadDword(Advapi32.HKEY_CURRENT_USER, ScrollbarAccessibilityKey, "DynamicScrollbars"));

    internal ScrollbarSettings ScrollbarSettings => _scrollbarSettings ??= ReadScrollbarSettings();
    internal bool ShouldAutoHideScrollbars => ScrollbarSettings.AutoHide;

    internal void OnScrollbarSettingsChange(Action callback)
    {
        _onScrollbarSettings.Add(callback);
        StartScrollbarWatcher();
    }

    void StartScrollbarWatcher()
    {
        if (_scrollbarWatcher is not null || _shutdown || !OperatingSystem.IsWindows() || !ReferenceEquals(_native, Win32PlatformNative.Instance))
            return;
        _scrollbarWatcher = RegistryValueWatcher.TryStart(Advapi32.HKEY_CURRENT_USER, ScrollbarAccessibilityKey,
            () => _dispatcher.DispatchOnMainThread(RefreshScrollbarSettings));
    }

    void StopScrollbarWatcher()
    {
        var watcher = _scrollbarWatcher;
        _scrollbarWatcher = null;
        watcher?.Dispose();
    }

    internal void RefreshScrollbarSettings()
    {
        if (_shutdown) return;
        var before = ScrollbarSettings;
        var now = ReadScrollbarSettings();
        if (now == before) return;
        _scrollbarSettings = now;
        foreach (var cb in _onScrollbarSettings.ToArray()) cb();
    }

    Unk* _dropTargetHelper;
    bool _dropTargetHelperTried;

    // The shell's IDropTargetHelper (Explorer's drag image over our windows), OLE drag & drop mode only; null when unavailable.
    internal Unk* DropTargetHelper
    {
        get
        {
            if (_dropTargetHelperTried || !OleDragDrop) return _dropTargetHelper;
            _dropTargetHelperTried = true;
            Unk* h = null;
            var clsid = Ole.CLSID_DragDropHelper; var iid = Iid.IID_IDropTargetHelper;
            if (Ole32.CoCreateInstance(&clsid, null, FD.CLSCTX_INPROC_SERVER, &iid, (void**)&h) >= 0) _dropTargetHelper = h;
            return _dropTargetHelper;
        }
    }

    internal Func<IAction, bool>? OnValidateMenuAction { get; set; }

    // WM_INITMENUPOPUP: greys out items whose action has no handler right now (macOS validateMenuItem).
    internal void OnInitMenuPopup(nint popup)
    {
        if (OnValidateMenuAction is not { } validate) return;
        int n = User32.GetMenuItemCount(popup);
        for (int i = 0; i < n; i++)
        {
            uint id = User32.GetMenuItemID(popup, i);
            if (id == 0 || id == uint.MaxValue || !_menuItems.TryGetValue(id, out var item) || item.Action is not { } a) continue;
            User32.EnableMenuItem(popup, id, User32.MF_BYCOMMAND | (validate(a) ? User32.MF_ENABLED : User32.MF_GRAYED));
        }
    }

    // File dialogs (Common Item Dialog, as upstream) run on their own STA thread, owned by the active window; the task completes on
    // the UI thread with the result, or null when cancelled.
    Task<IReadOnlyList<string>?> IPlatformBackend.PromptForPaths(PathPromptOptions options)
    {
        uint fos = FD.FOS_FORCEFILESYSTEM | FD.FOS_PATHMUSTEXIST;
        if (options.Directories && !options.Files) fos |= FD.FOS_PICKFOLDERS;
        else fos |= FD.FOS_FILEMUSTEXIST;
        if (options.Multiple) fos |= FD.FOS_ALLOWMULTISELECT;
        return RunDialog<IReadOnlyList<string>?>(open: true, fos, options.Directory, null, options.Prompt, d =>
        {
            Unk* items = null;
            Com.Hr(FD.GetResults((Unk*)d, &items), "IFileOpenDialog.GetResults");
            try
            {
                uint n = 0;
                Com.Hr(FD.GetCount(items, &n), "IShellItemArray.GetCount");
                var paths = new List<string>((int)n);
                for (uint i = 0; i < n; i++)
                {
                    Unk* item = null;
                    if (FD.GetItemAt(items, i, &item) < 0 || item == null) continue;
                    try { if (FD.PathOf(item) is { } p) paths.Add(p); }
                    finally { Com.Release(item); }
                }
                return paths;
            }
            finally { Com.Release(items); }
        });
    }

    Task<string?> IPlatformBackend.PromptForNewPath(string directory, string? suggestedName) =>
        RunDialog<string?>(open: false, FD.FOS_FORCEFILESYSTEM | FD.FOS_PATHMUSTEXIST | FD.FOS_OVERWRITEPROMPT, directory, suggestedName, null, d =>
        {
            Unk* item = null;
            Com.Hr(FD.GetResult((Unk*)d, &item), "IFileDialog.GetResult");
            try { return FD.PathOf(item); }
            finally { Com.Release(item); }
        });

    internal string? LastDialogError { get; private set; } // last COM failure other than cancel

    Task<T> RunDialog<T>(bool open, uint fos, string? folder, string? fileName, string? okLabel, Func<nint, T> result) where T : class?
    {
        var tcs = new TaskCompletionSource<T>();
        nint owner = 0;
        foreach (var w in Windows.Values) if (w.IsActive) { owner = w.Hwnd; break; }
        var thread = new Thread(() =>
        {
            T value = null!;
            Exception? error = null;
            try { value = ShowDialog(open, fos, folder, fileName, okLabel, owner, result); }
            catch (Exception e) { error = e; }
            _dispatcher.DispatchOnMainThread(() =>
            {
                if (error is null) { LastDialogError = null; tcs.SetResult(value); }
                else { LastDialogError = error.Message; tcs.SetException(error); }
            });
        }) { IsBackground = true, Name = "gpx-file-dialog" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    static Unk* CreateDialog(bool open, string what)
    {
        Unk* d = null;
        var clsid = open ? FD.CLSID_FileOpenDialog : FD.CLSID_FileSaveDialog;
        var iid = open ? Iid.IID_IFileOpenDialog : Iid.IID_IFileSaveDialog;
        Com.Hr(Ole32.CoCreateInstance(&clsid, null, FD.CLSCTX_INPROC_SERVER, &iid, (void**)&d), what);
        return d;
    }

    // Tests: creates the dialog, applies options and reads them back without showing anything, on its own STA thread.
    internal static uint ProbeDialogOptions(bool open, uint fos)
    {
        uint got = 0; Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                Unk* d = CreateDialog(open, "CoCreateInstance");
                try
                {
                    uint o = 0;
                    Com.Hr(FD.GetOptions(d, &o), "GetOptions");
                    Com.Hr(FD.SetOptions(d, o | fos), "SetOptions");
                    Com.Hr(FD.GetOptions(d, &o), "GetOptions");
                    fixed (char* n = "probe.txt") Com.Hr(FD.SetFileName(d, n), "SetFileName");
                    got = o;
                }
                finally { Com.Release(d); }
            }
            catch (Exception e) { error = e; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw error;
        return got;
    }

    static T ShowDialog<T>(bool open, uint fos, string? folder, string? fileName, string? okLabel, nint owner, Func<nint, T> result) where T : class?
    {
        Unk* d = CreateDialog(open, open ? "CoCreateInstance(FileOpenDialog)" : "CoCreateInstance(FileSaveDialog)");
        try
        {
            uint existing = 0;
            Com.Hr(FD.GetOptions(d, &existing), "IFileDialog.GetOptions");
            Com.Hr(FD.SetOptions(d, existing | fos), "IFileDialog.SetOptions");
            if (!string.IsNullOrEmpty(folder) && System.IO.Directory.Exists(folder))
            {
                Unk* item = null;
                var shellItem = Iid.IID_IShellItem;
                fixed (char* p = System.IO.Path.GetFullPath(folder))
                    if (FD.SHCreateItemFromParsingName(p, null, &shellItem, (void**)&item) >= 0 && item != null) { FD.SetFolder(d, item); Com.Release(item); }
            }
            if (!string.IsNullOrEmpty(fileName)) fixed (char* n = fileName) FD.SetFileName(d, n);
            if (!string.IsNullOrEmpty(okLabel)) fixed (char* l = okLabel) FD.SetOkButtonLabel(d, l);
            int hr = FD.Show(d, owner);
            if (hr == FD.HR_CANCELLED) return null!;
            Com.Hr(hr, "IModalWindow.Show");
            return result((nint)d);
        }
        finally { Com.Release(d); }
    }

    // ShellExecuteW: failures land in LastShellError (null after a success), not thrown (upstream logs them).
    void IPlatformBackend.OpenUrl(string url) => Shell(url);
    void IPlatformBackend.RevealPath(string path) => Shell("explorer.exe", "/select,\"" + System.IO.Path.GetFullPath(path) + "\"");
    internal string? LastShellError { get; private set; }

    void Shell(string file, string? args = null)
    {
        var request = new ShellExecuteRequest(0, "open", file, args, null, User32.SW_SHOWNORMAL);
        LastShellError = ShellOpen.ErrorFor(request, ShellOpen.Execute(request));
    }
}

/// <summary>OS-independent mapping of the Windows Accessibility DynamicScrollbars registry DWORD.</summary>
internal static class WindowsScrollbarSettings
{
    public static ScrollbarSettings FromDynamicScrollbars(uint? dynamicScrollbars) =>
        new(AutoHide: dynamicScrollbars is not 0, TrackClick: ScrollbarTrackClick.Page);
}

/// <summary>Watches a registry key for value changes via RegNotifyChangeKeyValue. Windows 11 Settings ("Always show
/// scrollbars") updates HKCU\Control Panel\Accessibility\DynamicScrollbars without broadcasting WM_SETTINGCHANGE.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class RegistryValueWatcher : IDisposable
{
    readonly Action _onChange;
    readonly ManualResetEvent _stop = new(false);
    readonly AutoResetEvent _changed = new(false);
    readonly ManualResetEventSlim _armed = new(false);
    readonly Thread _thread;
    nint _key;
    bool _disposed;

    RegistryValueWatcher(nint key, Action onChange)
    {
        _key = key;
        _onChange = onChange;
        _thread = new Thread(Run) { IsBackground = true, Name = "gpx-win-regwatch" };
        _thread.Start();
        _armed.Wait();
    }

    public static RegistryValueWatcher? TryStart(nint root, string subKey, Action onChange)
    {
        nint key = 0;
        fixed (char* k = subKey)
            if (Advapi32.RegOpenKeyExW(root, k, 0, Advapi32.KEY_NOTIFY, &key) != 0 || key == 0)
                return null;
        return new RegistryValueWatcher(key, onChange);
    }

    void Run()
    {
        WaitHandle[] handles = [_stop, _changed];
        bool added = false;
        var safeHandle = _changed.SafeWaitHandle;
        try
        {
            safeHandle.DangerousAddRef(ref added);
            nint eventHandle = safeHandle.DangerousGetHandle();
            bool armed = Advapi32.RegNotifyChangeKeyValue(_key, 0, Advapi32.REG_NOTIFY_CHANGE_LAST_SET, eventHandle, 1) == 0;
            _armed.Set();
            while (armed)
            {
                if (WaitHandle.WaitAny(handles) != 1) break;
                // Re-arm before notifying so a back-to-back registry write is not missed.
                armed = Advapi32.RegNotifyChangeKeyValue(_key, 0, Advapi32.REG_NOTIFY_CHANGE_LAST_SET, eventHandle, 1) == 0;
                _onChange();
            }
        }
        finally
        {
            _armed.Set();
            if (added) safeHandle.DangerousRelease();
            nint key = Interlocked.Exchange(ref _key, 0);
            if (key != 0) Advapi32.RegCloseKey(key);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop.Set();
        _thread.Join();
        _stop.Dispose();
        _changed.Dispose();
        _armed.Dispose();
    }
}
