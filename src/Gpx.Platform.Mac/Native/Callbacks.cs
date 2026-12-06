// [UnmanagedCallersOnly] entry points the shim calls (agent A). No exception may cross into Objective-C:
// every callback catches and reports through MacDiagnostics.ReportException.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Gpx.Platform.Mac.Native;

internal static unsafe class Callbacks
{
    static bool s_installed;
    static readonly object s_lock = new();

    public static void EnsureInstalled()
    {
        if (s_installed) return;
        lock (s_lock)
        {
            if (s_installed) return;
            N.CheckLayouts();
            GpxCallbacks cb = default;
            cb.AppDidFinishLaunching = &AppDidFinishLaunching;
            cb.AppWillTerminate = &AppWillTerminate;
            cb.AppReopen = &AppReopen;
            cb.AppMenuAction = &AppMenuAction;
            cb.Dispatch = &Dispatch;
            cb.WinEvent = &WinEvent;
            cb.WinFrame = &WinFrame;
            cb.WinResize = &WinResize;
            cb.WinActive = &WinActive;
            cb.WinShouldClose = &WinShouldClose;
            cb.WinClosed = &WinClosed;
            cb.ImeAccepts = &ImeAccepts;
            cb.ImeSelectedRange = &ImeSelectedRange;
            cb.ImeMarkedRange = &ImeMarkedRange;
            cb.ImeTextForRange = &ImeTextForRange;
            cb.ImeReplace = &ImeReplace;
            cb.ImeReplaceAndMark = &ImeReplaceAndMark;
            cb.ImeUnmark = &ImeUnmark;
            cb.ImeBoundsForRange = &ImeBoundsForRange;
            cb.ImeCharIndexForPoint = &ImeCharIndexForPoint;
            cb.AppEvent = &AppEvent;
            cb.PromptDone = &PromptDone;
            cb.AxActivate = &AxActivate;
            cb.AxAction = &AxAction;
            cb.MenuValidate = &MenuValidate;
            cb.WinMoved = &WinMoved;
            cb.AlertDone = &AlertDone;
            cb.WinVisibility = &WinVisibility;
            cb.WinTabAction = &WinTabAction;
            N.gpx_set_callbacks(&cb);   // copied by the shim
            s_installed = true;
        }
    }

    static MacWindow? Win(nint ctx) => ctx == 0 ? null : GCHandle.FromIntPtr(ctx).Target as MacWindow;

    [UnmanagedCallersOnly] static void AppDidFinishLaunching() { try { MacPlatform.Current?.HandleFinishLaunching(); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly] static void AppWillTerminate() { try { MacPlatform.Current?.HandleWillTerminate(); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly] static void AppReopen() { try { MacPlatform.Current?.HandleReopen(); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly] static void AppEvent(int kind) { try { MacPlatform.HandleAppEvent(kind); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly]
    static void PromptDone(nint ctx, ushort* paths, int len, int ok)
    {
        try
        {
            var h = GCHandle.FromIntPtr(ctx);
            var done = (Action<string?>?)h.Target;
            h.Free();
            done?.Invoke(ok != 0 ? new string((char*)paths, 0, len) : null);
        }
        catch (Exception e) { MacDiagnostics.ReportException(e); }
    }
    [UnmanagedCallersOnly] static void AxActivate(nint ctx) { try { Win(ctx)?.HandleAxActivate(); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly]
    static int AxAction(nint ctx, ushort* id, int len, int action)
    {
        try { return Win(ctx)?.HandleAxAction(new string((char*)id, 0, len), action) == true ? 1 : 0; }
        catch (Exception e) { MacDiagnostics.ReportException(e); return 0; }
    }
    [UnmanagedCallersOnly] static void AlertDone(nint ctx, int index) { try { MacWindow.HandleAlertDone((int)ctx, index); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly] static void WinVisibility(nint ctx, int visible) { try { Win(ctx)?.HandleVisibility(visible != 0); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly] static void WinTabAction(nint ctx, int action) { try { Win(ctx)?.HandleSystemWindowTabAction((SystemWindowTabAction)action); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly] static void WinMoved(nint ctx) { try { Win(ctx)?.HandleMoved(); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly] static int MenuValidate(int tag) { try { return MacPlatform.MenuOwner?.HandleMenuValidate(tag) == false ? 0 : 1; } catch (Exception e) { MacDiagnostics.ReportException(e); return 1; } }
    [UnmanagedCallersOnly] static void AppMenuAction(int tag) { try { MacPlatform.MenuOwner?.HandleMenuAction(tag); } catch (Exception e) { MacDiagnostics.ReportException(e); } }

    [UnmanagedCallersOnly]
    static void Dispatch(nint ctx)
    {
        try
        {
            var h = GCHandle.FromIntPtr(ctx);
            var action = (Action?)h.Target;
            h.Free();
            Interlocked.Decrement(ref MacDiagnostics.s_pendingDispatch);
            action?.Invoke();
        }
        catch (Exception e) { MacDiagnostics.ReportException(e); }
    }

    [UnmanagedCallersOnly]
    static int WinEvent(nint ctx, GpxEvent* ev)
    {
        try { return Win(ctx)?.HandleNativeEvent(ev) == true ? 1 : 0; }
        catch (Exception e) { MacDiagnostics.ReportException(e); return 0; }
    }
    [UnmanagedCallersOnly] static void WinFrame(nint ctx, int force) { try { Win(ctx)?.HandleFrame(force != 0); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly] static void WinResize(nint ctx, float w, float h, float s) { try { Win(ctx)?.HandleResize(w, h, s); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly] static void WinActive(nint ctx, int a) { try { Win(ctx)?.HandleActive(a != 0); } catch (Exception e) { MacDiagnostics.ReportException(e); } }
    [UnmanagedCallersOnly] static int WinShouldClose(nint ctx) { try { return Win(ctx)?.HandleShouldClose() == false ? 0 : 1; } catch (Exception e) { MacDiagnostics.ReportException(e); return 1; } }
    [UnmanagedCallersOnly] static void WinClosed(nint ctx) { try { Win(ctx)?.HandleClosed(); } catch (Exception e) { MacDiagnostics.ReportException(e); } }

    static IPlatformInputHandler? Input(nint ctx) => Win(ctx)?.InputHandler;

    [UnmanagedCallersOnly] static int ImeAccepts(nint ctx) { try { return Input(ctx)?.AcceptsTextInput == true ? 1 : 0; } catch (Exception e) { MacDiagnostics.ReportException(e); return 0; } }

    [UnmanagedCallersOnly]
    static int ImeSelectedRange(nint ctx, GpxRange* r, int* reversed)
    {
        try
        {
            var sel = Input(ctx)?.SelectedTextRange(false);
            if (sel is not { } s) return 0;
            *r = new GpxRange(s.Range.Start, s.Range.End); *reversed = s.Reversed ? 1 : 0;
            return 1;
        }
        catch (Exception e) { MacDiagnostics.ReportException(e); return 0; }
    }

    [UnmanagedCallersOnly]
    static int ImeMarkedRange(nint ctx, GpxRange* r)
    {
        try
        {
            var m = Input(ctx)?.MarkedTextRange();
            if (m is not { } v) return 0;
            *r = new GpxRange(v.Start, v.End);
            return 1;
        }
        catch (Exception e) { MacDiagnostics.ReportException(e); return 0; }
    }

    [UnmanagedCallersOnly]
    static int ImeTextForRange(nint ctx, GpxRange range, GpxRange* adjusted, ushort** text, int* len)
    {
        try
        {
            var h = Input(ctx);
            if (h is null) return 0;
            var s = h.TextForRange(new Utf16Range(range.Start, range.End), out var adj);
            if (s is null) return 0;
            *adjusted = new GpxRange(adj.Start, adj.End);
            var mem = (ushort*)NativeMemory.Alloc((nuint)(s.Length + 1), sizeof(ushort));   // malloc; the shim free()s it
            s.AsSpan().CopyTo(new Span<char>(mem, s.Length));
            *text = mem; *len = s.Length;
            return 1;
        }
        catch (Exception e) { MacDiagnostics.ReportException(e); return 0; }
    }

    [UnmanagedCallersOnly]
    static void ImeReplace(nint ctx, int hasRange, GpxRange range, ushort* text, int len)
    {
        try
        {
            Input(ctx)?.ReplaceTextInRange(hasRange != 0 ? new Utf16Range(range.Start, range.End) : null, new string((char*)text, 0, len));
            Win(ctx)?.AfterImeEdit();
        }
        catch (Exception e) { MacDiagnostics.ReportException(e); }
    }

    [UnmanagedCallersOnly]
    static void ImeReplaceAndMark(nint ctx, int hasRange, GpxRange range, ushort* text, int len, int hasSel, GpxRange sel)
    {
        try
        {
            Input(ctx)?.ReplaceAndMarkTextInRange(hasRange != 0 ? new Utf16Range(range.Start, range.End) : null,
                new string((char*)text, 0, len), hasSel != 0 ? new Utf16Range(sel.Start, sel.End) : null);
            Win(ctx)?.AfterImeEdit();
        }
        catch (Exception e) { MacDiagnostics.ReportException(e); }
    }

    [UnmanagedCallersOnly] static void ImeUnmark(nint ctx) { try { Input(ctx)?.UnmarkText(); Win(ctx)?.AfterImeEdit(); } catch (Exception e) { MacDiagnostics.ReportException(e); } }

    [UnmanagedCallersOnly]
    static int ImeBoundsForRange(nint ctx, GpxRange range, GpxRect* r)
    {
        try
        {
            var b = Input(ctx)?.BoundsForRange(new Utf16Range(range.Start, range.End));
            if (b is not { } v) return 0;
            *r = new GpxRect { X = v.Left, Y = v.Top, W = v.Width, H = v.Height };
            return 1;
        }
        catch (Exception e) { MacDiagnostics.ReportException(e); return 0; }
    }

    [UnmanagedCallersOnly]
    static int ImeCharIndexForPoint(nint ctx, float x, float y)
    {
        try { return Input(ctx)?.CharacterIndexForPoint(new Point(x, y)) ?? -1; }
        catch (Exception e) { MacDiagnostics.ReportException(e); return -1; }
    }
}
