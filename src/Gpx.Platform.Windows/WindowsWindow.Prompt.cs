// IPlatformWindow members added by B at 02:56/02:41 (PARITY 2.1.6, 3.3.4): RestoreBounds, PlaySystemBell and the native Prompt.
// Prompt mirrors upstream crates/gpui_windows/src/window.rs (prompt) and dialog.rs: a comctl32 v6 task dialog on its own thread,
// owned by the window, buttons mapped to IDOK / IDCANCEL / negative ids, one dialog at a time per window, a new prompt or closing the
// window cancels the open dialog. Own implementation.
using System.Runtime.InteropServices;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Interop.TaskDialogApi;

namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsWindow
{
    Bounds? _fullscreenRestore;

    /// <summary>Content (client) bounds the window returns to when it leaves maximized, minimized or fullscreen, in logical screen
    /// coordinates like <see cref="ScreenBounds"/>. Fullscreen: the bounds before <see cref="ToggleFullscreen"/>; maximized or
    /// minimized: the window placement's normal rectangle; otherwise the current bounds.</summary>
    public Bounds RestoreBounds
    {
        get
        {
            if (_fullscreen && _fullscreenRestore is { } saved) return saved;
            if (!IsMaximized && !IsMinimized) return ScreenBounds;
            var wp = new WINDOWPLACEMENT { length = (uint)sizeof(WINDOWPLACEMENT) };
            if (User32.GetWindowPlacement(_hwnd, &wp) == 0) return ScreenBounds;
            var r = wp.rcNormalPosition;
            const int GWL_EXSTYLE = -20; const long WS_EX_TOOLWINDOW = 0x80;
            long ex = User32.GetWindowLongPtrW(_hwnd, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) == 0)
            {
                // workspace coordinates: relative to the work area of the monitor, which differs from the screen when the taskbar is
                // at the top or left
                var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
                if (User32.GetMonitorInfoW(User32.MonitorFromWindow(_hwnd, User32.MONITOR_DEFAULTTONEAREST), &info) != 0)
                {
                    int ox = info.rcWork.left - info.rcMonitor.left, oy = info.rcWork.top - info.rcMonitor.top;
                    r.left += ox; r.right += ox; r.top += oy; r.bottom += oy;
                }
            }
            // window rectangle -> client rectangle: remove the frame the current style adds at this DPI
            RECT frame = default;
            uint style = (uint)User32.GetWindowLongPtrW(_hwnd, User32.GWL_STYLE);
            User32.AdjustWindowRectExForDpi(&frame, style, MenuBarShown ? 1 : 0, (uint)ex, _dpi);
            float s = ScaleFactor;
            float l = r.left - frame.left, t = r.top - frame.top, rr = r.right - frame.right, b = r.bottom - frame.bottom;
            return new Bounds(new Point(l / s, t / s), new Size(MathF.Max(0, rr - l) / s, MathF.Max(0, b - t) / s));
        }
    }

    /// <summary>Plays the default system sound (MessageBeep(MB_OK), as upstream).</summary>
    public void PlaySystemBell() => User32.MessageBeep(0);

    // ---- native prompt ---------------------------------------------------------------------------------------------------------
    sealed class PromptState
    {
        public required bool HasCancel;
        public volatile bool Cancelled;
        public nint Dialog; // set on the dialog thread at TDN_CREATED, cleared at TDN_DESTROYED
    }

    readonly List<PromptState> _prompts = [];
    readonly SemaphoreSlim _promptGate = new(1, 1);

    /// <summary>The task dialog currently shown for this window, or 0 (tests use it to read the dialog and click its buttons
    /// with TDM_CLICK_BUTTON).</summary>
    internal nint ActivePromptDialog { get { lock (_prompts) return _prompts.Select(p => Volatile.Read(ref p.Dialog)).FirstOrDefault(h => h != 0); } }

    /// <summary>How task dialogs are reached in this process ("app manifest", "activation context …") or why they are not
    /// ("unavailable: …"; then <see cref="Prompt"/> returns null and the core draws its in-window prompt).</summary>
    public static string PromptSupport => TaskDialogLoader.Describe;

    /// <summary>
    /// Shows a modal task dialog (comctl32 v6) owned by this window: title = the window title (else the level's name), main
    /// instruction = message, content = detail, icon by level, one button per answer (Ok → IDOK, Cancel → IDCANCEL, others → negative
    /// ids). Escape and the close button answer Cancel only when a Cancel button exists. A new call closes the dialog still open
    /// and cancels its Task before showing the new one. The dialog runs on its own STA thread, so
    /// this window keeps rendering while it is open; the Task completes on the UI thread with the chosen index, or is cancelled when
    /// the window closes first. Dialogs for the same window are shown one after another. Null when task dialogs are unavailable
    /// (<see cref="PromptSupport"/>).
    /// </summary>
    public Task<int>? Prompt(PromptLevel level, string message, string? detail, IReadOnlyList<PromptButton> answers)
    {
        if (_closed || answers.Count == 0 || !TaskDialogLoader.Available) return null;
        CancelPrompts(); // a new prompt replaces the open one (its Task is cancelled), as on the Mac and in the in-window prompt
        var state = new PromptState { HasCancel = answers.Any(a => a.IsCancel) };
        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_prompts) _prompts.Add(state);
        int[] ids = new int[answers.Count];
        for (int i = 0; i < ids.Length; i++)
            ids[i] = answers[i].Kind switch { PromptButtonKind.Ok => IDOK, PromptButtonKind.Cancel => IDCANCEL, _ => -i - 1 };
        string title = WindowTitle() is { Length: > 0 } wt ? wt : level.ToString();
        string[] labels = answers.Select(a => a.Label).ToArray();
        nint owner = _hwnd;
        var dispatcher = _platform.WinDispatcher;
        var thread = new Thread(() =>
        {
            int clicked = 0, hr = -1;
            _promptGate.Wait();
            try { if (!state.Cancelled) hr = ShowTaskDialog(owner, state, level, title, message, detail, labels, ids, out clicked); }
            finally { _promptGate.Release(); }
            void Finish()
            {
                lock (_prompts) _prompts.Remove(state);
                int index = Array.IndexOf(ids, clicked);
                if (hr < 0 || state.Cancelled || index < 0) tcs.TrySetCanceled();
                else tcs.TrySetResult(index);
            }
            try { dispatcher.DispatchOnMainThread(Finish); }
            catch (Exception) { Finish(); } // dispatcher gone (platform shut down): complete here
        }) { IsBackground = true, Name = "gpx-task-dialog" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    string WindowTitle()
    {
        char* buf = stackalloc char[256];
        int n = User32.GetWindowTextW(_hwnd, buf, 256);
        return n > 0 ? new string(buf, 0, n) : "";
    }

    /// <summary>Called from WM_DESTROY and before a new prompt: every open or queued dialog of this window closes and its Task is
    /// cancelled.</summary>
    void CancelPrompts()
    {
        lock (_prompts)
            foreach (var p in _prompts)
            {
                p.Cancelled = true;
                Interlocked.MemoryBarrier(); // pairs with the fence at TDN_CREATED: one side always sees the other (a double click is harmless)
                if (Volatile.Read(ref p.Dialog) is var d and not 0) User32.PostMessageW(d, TDM_CLICK_BUTTON, IDCANCEL, 0);
            }
    }

    static int ShowTaskDialog(nint owner, PromptState state, PromptLevel level, string title, string message, string? detail,
        string[] labels, int[] ids, out int clicked)
    {
        var strings = new List<nint>();
        char* Str(string s) { var p = Marshal.StringToHGlobalUni(s); strings.Add(p); return (char*)p; }
        clicked = 0;
        var handle = GCHandle.Alloc(state);
        var buttons = (TASKDIALOG_BUTTON*)NativeMemory.Alloc((nuint)(labels.Length * sizeof(TASKDIALOG_BUTTON)));
        try
        {
            for (int i = 0; i < labels.Length; i++) buttons[i] = new TASKDIALOG_BUTTON { nButtonID = ids[i], pszButtonText = Str(labels[i]) };
            var config = new TASKDIALOGCONFIG
            {
                cbSize = (uint)sizeof(TASKDIALOGCONFIG),
                hwndParent = owner,
                dwFlags = TDF_POSITION_RELATIVE_TO_WINDOW | (state.HasCancel ? TDF_ALLOW_DIALOG_CANCELLATION : 0),
                pszWindowTitle = Str(title),
                pszMainIcon = level switch { PromptLevel.Warning => TD_WARNING_ICON, PromptLevel.Critical => TD_ERROR_ICON, _ => TD_INFORMATION_ICON },
                pszMainInstruction = Str(message),
                pszContent = detail is null ? null : Str(detail),
                cButtons = (uint)labels.Length,
                pButtons = buttons,
                pfCallback = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint, int>)&Callback,
                lpCallbackData = GCHandle.ToIntPtr(handle),
            };
            int c = 0;
            int hr = TaskDialogLoader.Show(&config, &c);
            clicked = c;
            return hr;
        }
        finally
        {
            NativeMemory.Free(buttons);
            foreach (var p in strings) Marshal.FreeHGlobal(p);
            handle.Free();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static int Callback(nint hwnd, uint notification, nuint wParam, nint lParam, nint refData)
    {
        try { return CallbackCore(hwnd, notification, wParam, refData); }
        catch (Exception e) { WindowsPlatform.ReportException("TaskDialog callback", e); return 0; } // never leave an [UnmanagedCallersOnly] method
    }

    static int CallbackCore(nint hwnd, uint notification, nuint wParam, nint refData)
    {
        if (refData == 0 || GCHandle.FromIntPtr(refData).Target is not PromptState state) return 0;
        switch (notification)
        {
            case TDN_CREATED:
                Interlocked.Exchange(ref state.Dialog, hwnd); // full fence before reading Cancelled (see CancelPrompts)
                if (state.Cancelled) User32.PostMessageW(hwnd, TDM_CLICK_BUTTON, IDCANCEL, 0); // window closed while it was opening
                break;
            case TDN_BUTTON_CLICKED:
                // IDCANCEL without a Cancel button only comes from closing the window (TDF_ALLOW_DIALOG_CANCELLATION is off then)
                if ((int)wParam == IDCANCEL && !state.HasCancel && !state.Cancelled) return 1; // S_FALSE: keep the dialog open
                break;
            case TDN_DESTROYED:
                Volatile.Write(ref state.Dialog, 0);
                break;
        }
        return 0;
    }
}

/// <summary>Finds TaskDialogIndirect once per process: in the comctl32 the process already gets (an executable with a
/// Common-Controls 6 manifest), else through an activation context built from the comctl32 v6 manifest that shell32.dll carries as
/// resource 124, which is kept active on the dialog thread around each call.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static unsafe class TaskDialogLoader
{
    static readonly object s_lock = new();
    static bool s_resolved;
    static nint s_fn, s_actCtx = -1;
    static string s_describe = "";

    public static bool Available { get { Resolve(); return s_fn != 0; } }
    public static string Describe { get { Resolve(); return s_describe; } }

    static void Resolve()
    {
        lock (s_lock)
        {
            if (s_resolved) return;
            s_resolved = true;
            nint lib = LoadLibraryW("comctl32.dll");
            if (lib != 0 && NativeLibrary.TryGetExport(lib, "TaskDialogIndirect", out s_fn)) { s_describe = "app manifest (comctl32 v6 already active)"; return; }
            string system = Environment.SystemDirectory, shell32 = Path.Combine(system, "shell32.dll");
            fixed (char* src = shell32) fixed (char* dir = system)
            {
                var ctx = new ACTCTXW
                {
                    cbSize = (uint)sizeof(ACTCTXW),
                    dwFlags = ACTCTX_FLAG_RESOURCE_NAME_VALID | ACTCTX_FLAG_ASSEMBLY_DIRECTORY_VALID,
                    lpSource = src, lpAssemblyDirectory = dir, lpResourceName = (char*)124,
                };
                nint h = CreateActCtxW(&ctx);
                if (h == -1) { s_describe = $"unavailable: CreateActCtxW(shell32.dll #124) failed, error {Marshal.GetLastPInvokeError()}"; return; }
                nuint cookie;
                if (ActivateActCtx(h, &cookie) == 0) { ReleaseActCtx(h); s_describe = "unavailable: ActivateActCtx failed"; return; }
                lib = LoadLibraryW("comctl32.dll");
                DeactivateActCtx(0, cookie);
                if (lib == 0 || !NativeLibrary.TryGetExport(lib, "TaskDialogIndirect", out s_fn))
                { s_fn = 0; ReleaseActCtx(h); s_describe = "unavailable: comctl32 v6 has no TaskDialogIndirect"; return; }
                s_actCtx = h;
                s_describe = "activation context from shell32.dll #124 (comctl32 v6)";
            }
        }
    }

    /// <summary>TaskDialogIndirect with the comctl32 v6 context active on this thread (when one was needed).</summary>
    public static int Show(TASKDIALOGCONFIG* config, int* clicked)
    {
        Resolve();
        if (s_fn == 0) return unchecked((int)0x80004001); // E_NOTIMPL
        nuint cookie = 0;
        bool activated = s_actCtx != -1 && ActivateActCtx(s_actCtx, &cookie) != 0;
        try { return ((delegate* unmanaged[Stdcall]<TASKDIALOGCONFIG*, int*, int*, int*, int>)s_fn)(config, clicked, null, null); }
        finally { if (activated) DeactivateActCtx(0, cookie); }
    }
}
