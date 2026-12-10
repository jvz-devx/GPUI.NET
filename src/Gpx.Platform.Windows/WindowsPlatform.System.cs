// System integration of the Win32 platform (PARITY 3.x contract members on IPlatformBackend). Behaviors mirror
// gpui_windows/src/platform.rs + display.rs + keyboard.rs + events.rs (WM_SETTINGCHANGE "ImmersiveColorSet", WM_INPUTLANGCHANGE):
// own implementation. Upstream reads appearance and scrollbar auto-hide through WinRT UISettings; Gpx reads the per-user registry
// values those settings are stored in (read-only RegGetValueW, nothing is created or written).
using System.Runtime.InteropServices;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsPlatform
{
    const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    readonly List<Action> _onAppearance = [], _onKeyboardLayout = [];
    WindowAppearance? _appearance;

    // ---- displays (EnumDisplayMonitors + GetMonitorInfoW + GetDpiForMonitor + EnumDisplaySettingsW) ----------------------------
    /// <summary>All monitors. Id = the HMONITOR's low 32 bits (stable while the display configuration is unchanged); bounds are
    /// in the monitor's own logical pixels (device pixels / its scale factor), like upstream.</summary>
    internal IReadOnlyList<PlatformDisplay> Displays
    {
        get
        {
            var monitors = new List<nint>();
            var h = GCHandle.Alloc(monitors);
            try { User32.EnumDisplayMonitors(0, null, &CollectMonitor, GCHandle.ToIntPtr(h)); }
            finally { h.Free(); }
            var list = new List<PlatformDisplay>(monitors.Count);
            foreach (var m in monitors) if (Display(m) is { } d) list.Add(d);
            return DisplaysForTest is { } rewrite ? rewrite(list) : list;
        }
    }

    [UnmanagedCallersOnly]
    static int CollectMonitor(nint monitor, nint hdc, RECT* rect, nint data)
    {
        try { if (data != 0 && GCHandle.FromIntPtr(data).Target is List<nint> list) list.Add(monitor); }
        catch (Exception) { return 0; } // stop enumerating; never leave an [UnmanagedCallersOnly] method with an exception
        return 1;
    }

    /// <summary>Decodes PNG, JPEG, GIF (animated: composited full frames with delays), BMP, TIFF, ICO and any other format a
    /// Windows Imaging Component codec is installed for, to straight-alpha RGBA. Null when no codec reads it. Any thread.</summary>
    internal DecodedImage? DecodeImage(ReadOnlySpan<byte> data) => Imaging.WicImageDecoder.Decode(data);

    /// <summary>Rasterizes an SVG with Direct2D (static SVG 1.1 subset: shapes, paths, gradients, clips; no text, filters or
    /// masks), stretched to fill size like the Mac backend. Straight-alpha RGBA; null when the data is not an SVG Direct2D parses or
    /// this Windows predates 10 1703. Any thread.</summary>
    internal RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) => Imaging.D2DSvgRasterizer.Rasterize(svg, size);

    /// <summary>Rasterizes an SVG through an affine transform from the unit box to output pixels (GPUI svg().with_transformation).
    /// Direct2D draws the vectors with the transform, so rotated edges are antialiased at output resolution, not resampled.</summary>
    internal RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput) =>
        Imaging.D2DSvgRasterizer.Rasterize(svg, size, unitToOutput);

    internal static uint DisplayIdOf(nint monitor) => (uint)((ulong)monitor & 0xFFFFFFFF);

    /// <summary>The HMONITOR whose <see cref="DisplayIdOf"/> is <paramref name="id"/>, or 0 when no monitor has it.</summary>
    internal static nint MonitorById(uint id)
    {
        var monitors = new List<nint>();
        var h = GCHandle.Alloc(monitors);
        try { User32.EnumDisplayMonitors(0, null, &CollectMonitor, GCHandle.ToIntPtr(h)); }
        finally { h.Free(); }
        foreach (var m in monitors) if (DisplayIdOf(m) == id) return m;
        return 0;
    }

    internal static PlatformDisplay? Display(nint monitor)
    {
        var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
        if (User32.GetMonitorInfoW(monitor, &info) == 0) return null;
        uint dx = 96, dy = 96;
        float scale = Shcore.GetDpiForMonitor(monitor, Shcore.MDT_EFFECTIVE_DPI, &dx, &dy) == 0 && dx > 0 ? dx / 96f : 1f;
        var mode = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
        float hz = User32.EnumDisplaySettingsW(info.szDevice, User32.ENUM_CURRENT_SETTINGS, &mode) != 0 && mode.dmDisplayFrequency > 1
            ? mode.dmDisplayFrequency : 0f; // 0/1 = "hardware default", reported as unknown
        static Bounds Logical(RECT r, float s) => new(new Point(r.left / s, r.top / s), new Size((r.right - r.left) / s, (r.bottom - r.top) / s));
        return new PlatformDisplay(DisplayIdOf(monitor), (info.dwFlags & User32.MONITORINFOF_PRIMARY) != 0,
            Logical(info.rcMonitor, scale), Logical(info.rcWork, scale), scale, hz);
    }

    // ---- appearance (AppsUseLightTheme; WM_SETTINGCHANGE "ImmersiveColorSet") ---------------------------------------------------
    /// <summary>Light/Dark from the per-user "app mode" setting (Settings → Personalization → Colors). Missing value = Light.</summary>
    internal WindowAppearance Appearance => _appearance ??= ReadAppearance();

    internal static WindowAppearance ReadAppearance() =>
        Advapi32.ReadDword(Advapi32.HKEY_CURRENT_USER, PersonalizeKey, "AppsUseLightTheme") == 0 ? WindowAppearance.Dark : WindowAppearance.Light;

    /// <summary>Registers a callback for light/dark theme changes (WM_SETTINGCHANGE "ImmersiveColorSet" that changes AppsUseLightTheme).</summary>
    internal void OnAppearanceChange(Action callback) => _onAppearance.Add(callback);

    /// <summary>Top-level windows get WM_SETTINGCHANGE broadcasts; every window forwards them here, so the change is detected once
    /// (by comparing with the cached value) and each window's title bar follows.</summary>
    internal void OnSettingChange(nint lParam)
    {
        if (lParam == 0 || new string((char*)lParam) != "ImmersiveColorSet") return;
        var before = Appearance;
        var now = ReadAppearance();
        if (now == before) return;
        _appearance = now;
        foreach (var w in Windows.Values) w.ApplyTitleBarAppearance(now);
        foreach (var cb in _onAppearance.ToArray()) cb();
    }

    // ---- keyboard layout (GetKeyboardLayoutNameW + "Layout Text"; WM_INPUTLANGCHANGE) --------------------------------------------
    /// <summary>Id = the KLID (e.g. "00000409"), Name = its "Layout Text" from HKLM (e.g. "US"); read-only.</summary>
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

    /// <summary>Registers a callback for input language changes (WM_INPUTLANGCHANGE in any window).</summary>
    internal void OnKeyboardLayoutChange(Action callback) => _onKeyboardLayout.Add(callback);

    /// <summary>WM_INPUTLANGCHANGE arrives at the window whose thread switched input language; posted so the callbacks run after
    /// the message (the new layout is active by then).</summary>
    internal void OnInputLanguageChange() => _dispatcher.DispatchOnMainThread(() => { foreach (var cb in _onKeyboardLayout.ToArray()) cb(); });

    /// <summary>Windows 11 "Always show scrollbars" off (the default) = DynamicScrollbars 1 = auto-hide.</summary>
    internal bool ShouldAutoHideScrollbars => Advapi32.ReadDword(Advapi32.HKEY_CURRENT_USER, @"Control Panel\Accessibility", "DynamicScrollbars") is not 0;

    // ---- shell drag image helper (CLSID_DragDropHelper; only in OLE drag & drop mode) ------------------------------------------
    Unk* _dropTargetHelper;
    bool _dropTargetHelperTried;

    /// <summary>The shell's IDropTargetHelper (draws Explorer's drag image over our windows); null when unavailable.</summary>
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

    // ---- menu validation (WM_INITMENUPOPUP) ------------------------------------------------------------------------------------
    /// <summary>Set by core (GPUI: on_validate_app_menu_command): whether an action has a handler right now.</summary>
    internal Func<IAction, bool>? OnValidateMenuAction { get; set; }

    /// <summary>Right before a menu opens, greys out items whose action has no handler (the native equivalent of macOS
    /// validateMenuItem), so the menu matches what WM_COMMAND would do.</summary>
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

    // ---- file dialogs (Common Item Dialog; upstream platform.rs uses IFileOpenDialog / IFileSaveDialog too) ---------------------
    /// <summary>Open dialog for files and/or folders. Runs on its own STA thread (the shell's dialogs need a single-threaded
    /// apartment; the UI thread's apartment is the host's choice), owned by the active Gpx window so it is modal to it. The task
    /// completes on the UI thread with the chosen paths, or null when cancelled.</summary>
    internal Task<IReadOnlyList<string>?> PromptForPaths(PathPromptOptions options)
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

    /// <summary>Save dialog starting in <paramref name="directory"/> with an optional suggested file name; asks before
    /// overwriting. Completes on the UI thread with the path, or null when cancelled.</summary>
    internal Task<string?> PromptForNewPath(string directory, string? suggestedName = null) =>
        RunDialog<string?>(open: false, FD.FOS_FORCEFILESYSTEM | FD.FOS_PATHMUSTEXIST | FD.FOS_OVERWRITEPROMPT, directory, suggestedName, null, d =>
        {
            Unk* item = null;
            Com.Hr(FD.GetResult((Unk*)d, &item), "IFileDialog.GetResult");
            try { return FD.PathOf(item); }
            finally { Com.Release(item); }
        });

    /// <summary>Last dialog failure (COM error other than cancel), for diagnostics.</summary>
    internal string? LastDialogError { get; private set; }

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

    /// <summary>Creates the dialog object, applies options and reads them back without showing anything (tests: proves the CLSIDs,
    /// IIDs and vtable slots at run time on Windows). Runs on its own STA thread like the real dialogs.</summary>
    internal static uint ProbeDialogOptions(bool open, uint fos)
    {
        uint got = 0; Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                Unk* d = null;
                var clsid = open ? FD.CLSID_FileOpenDialog : FD.CLSID_FileSaveDialog;
                var iid = open ? Iid.IID_IFileOpenDialog : Iid.IID_IFileSaveDialog;
                Com.Hr(Ole32.CoCreateInstance(&clsid, null, FD.CLSCTX_INPROC_SERVER, &iid, (void**)&d), "CoCreateInstance");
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
        Unk* d = null;
        var clsid = open ? FD.CLSID_FileOpenDialog : FD.CLSID_FileSaveDialog;
        var iid = open ? Iid.IID_IFileOpenDialog : Iid.IID_IFileSaveDialog;
        Com.Hr(Ole32.CoCreateInstance(&clsid, null, FD.CLSCTX_INPROC_SERVER, &iid, (void**)&d), open ? "CoCreateInstance(FileOpenDialog)" : "CoCreateInstance(FileSaveDialog)");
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

    // ---- shell (ShellExecuteW) -------------------------------------------------------------------------------------------------
    /// <summary>Opens the URL with its registered handler (default browser for http/https). Errors are reported in
    /// <see cref="LastShellError"/>, not thrown (upstream logs them).</summary>
    internal void OpenUrl(string url) => Shell("open", url, null);

    /// <summary>Shows the file or folder selected in a new Explorer window (explorer.exe /select).</summary>
    internal void RevealPath(string path) => Shell("open", "explorer.exe", "/select,\"" + System.IO.Path.GetFullPath(path) + "\"");

    /// <summary>Last ShellExecuteW failure from OpenUrl/RevealPath (null after a success).</summary>
    internal string? LastShellError { get; private set; }

    void Shell(string op, string file, string? args)
    {
        nint r;
        fixed (char* o = op) fixed (char* f = file) fixed (char* a = args)
            r = Shell32.ShellExecuteW(0, o, f, a, null, User32.SW_SHOWNORMAL);
        LastShellError = r <= 32 ? $"ShellExecuteW({op}, {file}) failed with code {r}" : null;
    }
}
