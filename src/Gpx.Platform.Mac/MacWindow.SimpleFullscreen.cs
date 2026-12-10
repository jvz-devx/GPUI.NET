using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Behaviour from gpui_macos window.rs @7c643f45; the code is original. Visible changes go through MacPlatform.WindowStateOps so
// tests can record them instead of taking over the shared Mac's screen.

/// <summary>Screen coordinates, bottom-left origin of the primary display.</summary>
internal readonly record struct NsRect(double X, double Y, double W, double H)
{
    internal GpxNSRect Native => new(X, Y, W, H);
    internal static NsRect From(GpxNSRect r) => new(r.X, r.Y, r.W, r.H);
}

/// <summary>Bounds is in Gpx screen coordinates (what RestoreBounds reports meanwhile).</summary>
internal sealed record SimpleFullscreenSaved(NsRect Frame, Bounds Bounds, ulong StyleMask);

internal abstract record SimpleFullscreenPlan
{
    /// <summary>Menu bar included.</summary>
    internal sealed record Enter(NsRect ScreenFrame) : SimpleFullscreenPlan;
    internal sealed record Exit(SimpleFullscreenSaved Saved) : SimpleFullscreenPlan;
}

internal interface IMacWindowStateOps
{
    void ToggleFullscreen(MacWindow window);
    void ApplyStyleAndFrame(MacWindow window, ulong styleMask, NsRect frame);
    ulong PresentationOptions { get; set; }
}

sealed class NativeWindowStateOps : IMacWindowStateOps
{
    internal static readonly NativeWindowStateOps Instance = new();
    public void ToggleFullscreen(MacWindow window) => window.ToggleFullscreenNative();
    public void ApplyStyleAndFrame(MacWindow window, ulong styleMask, NsRect frame) => window.ApplyStyleAndFrameNative(styleMask, frame);
    public ulong PresentationOptions { get => N.gpx_app_presentation_options(); set => N.gpx_app_set_presentation_options(value); }
}

/// <summary>The first window saves NSApp.presentationOptions and auto-hides Dock + menu bar; the last one to leave restores them.</summary>
internal static class SimpleFullscreenPresentation
{
    internal const ulong AutoHideDock = 1UL << 0;
    internal const ulong AutoHideMenuBar = 1UL << 2;
    static int s_count;
    static ulong s_saved;
    internal static int WindowCount => s_count;

    internal static void Push(IMacWindowStateOps ops)
    {
        if (s_count > 0) { s_count++; return; }
        s_saved = ops.PresentationOptions;
        ops.PresentationOptions = AutoHideDock | AutoHideMenuBar;
        s_count = 1;
    }

    internal static void Pop(IMacWindowStateOps ops)
    {
        if (s_count == 0) return;
        if (--s_count > 0) return;
        ops.PresentationOptions = s_saved;
        s_saved = 0;
    }
}

internal sealed unsafe partial class MacWindow
{
    readonly IMacWindowStateOps _stateOps;

    internal const ulong BorderlessStyleMask = 0;

    SimpleFullscreenSaved? _simpleFullscreen;

    public bool IsSimpleFullscreen => _simpleFullscreen is not null;

    /// <summary>Borderless fullscreen in the current Space, on the next run-loop turn.</summary>
    public void ToggleSimpleFullscreen()
    {
        if (_closed || _native == 0) return;
        _platform.Dispatcher.DispatchOnMainThread(() => { if (!_closed && _native != 0) ToggleSimpleFullscreenNow(); });
    }

    void ToggleSimpleFullscreenNow()
    {
        var (plan, next) = PlanSimpleFullscreen(IsFullscreen, _simpleFullscreen, ReadStyleFrame(), ScreenBounds);
        if (plan is null) return;
        _simpleFullscreen = next;
        switch (plan)
        {
            case SimpleFullscreenPlan.Exit x:
                SimpleFullscreenPresentation.Pop(_stateOps);
                _stateOps.ApplyStyleAndFrame(this, x.Saved.StyleMask, x.Saved.Frame);
                break;
            case SimpleFullscreenPlan.Enter e:
                SimpleFullscreenPresentation.Push(_stateOps);
                _stateOps.ApplyStyleAndFrame(this, BorderlessStyleMask, e.ScreenFrame);
                break;
        }
    }

    /// <summary>Nothing in native fullscreen; leave when in simple fullscreen; else enter when the window is on a screen.</summary>
    internal static (SimpleFullscreenPlan? Plan, SimpleFullscreenSaved? State) PlanSimpleFullscreen(bool nativeFullscreen,
        SimpleFullscreenSaved? current, (ulong StyleMask, NsRect Frame, NsRect ScreenFrame)? geometry, Bounds contentBounds)
    {
        if (nativeFullscreen) return (null, current);
        if (current is not null) return (new SimpleFullscreenPlan.Exit(current), null);
        if (geometry is not { } g) return (null, null);
        return (new SimpleFullscreenPlan.Enter(g.ScreenFrame), new SimpleFullscreenSaved(g.Frame, contentBounds, g.StyleMask));
    }

    /// <summary>Null when closed or on no screen.</summary>
    internal (ulong StyleMask, NsRect Frame, NsRect ScreenFrame)? ReadStyleFrame()
    {
        if (_closed || _native == 0) return null;
        ulong mask; GpxNSRect frame, screen;
        return N.gpx_window_style_frame(_native, &mask, &frame, &screen) != 0 ? (mask, NsRect.From(frame), NsRect.From(screen)) : null;
    }

    internal void ToggleFullscreenNative() { if (!_closed && _native != 0) N.gpx_window_toggle_fullscreen(_native); }

    internal void ApplyStyleAndFrameNative(ulong styleMask, NsRect frame)
    {
        if (_closed || _native == 0) return;
        var r = frame.Native;
        N.gpx_window_apply_style_frame(_native, styleMask, &r);
    }

    // Upstream close_window: a window closed in simple fullscreen gives back its share of the presentation options.
    void LeaveSimpleFullscreenOnClose()
    {
        if (_simpleFullscreen is null) return;
        _simpleFullscreen = null;
        SimpleFullscreenPresentation.Pop(_stateOps);
    }
}
