using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Lane M5 (A6 toggle_simple_fullscreen, A3 start state / dialog sheets). Behaviour from gpui_macos window.rs @7c643f45
// (toggle_simple_fullscreen, SimpleFullscreenPlan, push/pop_simple_fullscreen_presentation_options, close_window); the code is original.
// The steps that change what the user sees (native fullscreen, the style mask and frame, NSApp.presentationOptions) go through
// MacPlatform.WindowStateOps, so tests can record them on a background window instead of taking over the shared Mac's screen.

/// <summary>An AppKit rect (screen coordinates, bottom-left origin of the primary display).</summary>
internal readonly record struct NsRect(double X, double Y, double W, double H)
{
    internal GpxNSRect Native => new(X, Y, W, H);
    internal static NsRect From(GpxNSRect r) => new(r.X, r.Y, r.W, r.H);
}

/// <summary>The window before simple fullscreen (upstream SimpleFullscreenState): AppKit frame, content bounds in Gpx screen
/// coordinates (what RestoreBounds reports meanwhile) and style mask.</summary>
internal sealed record SimpleFullscreenSaved(NsRect Frame, Bounds Bounds, ulong StyleMask);

/// <summary>What one toggle does (upstream SimpleFullscreenPlan).</summary>
internal abstract record SimpleFullscreenPlan
{
    /// <summary>Borderless, framed to the whole screen (menu bar included).</summary>
    internal sealed record Enter(NsRect ScreenFrame) : SimpleFullscreenPlan;
    /// <summary>Back to the saved style mask and frame.</summary>
    internal sealed record Exit(SimpleFullscreenSaved Saved) : SimpleFullscreenPlan;
}

/// <summary>Native calls that change what the user sees. <see cref="MacPlatform.WindowStateOps"/> is the real one; tests install a recorder.</summary>
internal interface IMacWindowStateOps
{
    /// <summary>[NSWindow toggleFullScreen:] (native fullscreen, own Space).</summary>
    void ToggleFullscreen(MacWindow window);
    /// <summary>setStyleMask, setFrame:display:, re-front (per no-activation mode), view first responder.</summary>
    void ApplyStyleAndFrame(MacWindow window, ulong styleMask, NsRect frame);
    /// <summary>NSApp.presentationOptions.</summary>
    ulong PresentationOptions { get; set; }
}

sealed class NativeWindowStateOps : IMacWindowStateOps
{
    internal static readonly NativeWindowStateOps Instance = new();
    public void ToggleFullscreen(MacWindow window) => window.ToggleFullscreenNative();
    public void ApplyStyleAndFrame(MacWindow window, ulong styleMask, NsRect frame) => window.ApplyStyleAndFrameNative(styleMask, frame);
    public ulong PresentationOptions { get => N.gpx_app_presentation_options(); set => N.gpx_app_set_presentation_options(value); }
}

/// <summary>App-wide presentation options while any window is in simple fullscreen (upstream SIMPLE_FULLSCREEN_APP_STATE): the first
/// window saves NSApp.presentationOptions and sets auto-hide Dock + menu bar; the last one to leave restores the saved value.</summary>
internal static class SimpleFullscreenPresentation
{
    /// <summary>NSApplicationPresentationAutoHideDock.</summary>
    internal const ulong AutoHideDock = 1UL << 0;
    /// <summary>NSApplicationPresentationAutoHideMenuBar.</summary>
    internal const ulong AutoHideMenuBar = 1UL << 2;
    static int s_count;
    static ulong s_saved;
    /// <summary>Windows in simple fullscreen right now.</summary>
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

public sealed unsafe partial class MacWindow
{
    readonly IMacWindowStateOps _stateOps;

    /// <summary>Style mask of a borderless window (NSWindowStyleMaskBorderless).</summary>
    internal const ulong BorderlessStyleMask = 0;

    SimpleFullscreenSaved? _simpleFullscreen;

    /// <inheritdoc/>
    public bool IsSimpleFullscreen => _simpleFullscreen is not null;

    /// <summary>Toggles borderless fullscreen in the current Space on the next run-loop turn.
    /// The first window to enter saves the Dock and menu bar settings. The last window to leave restores them.</summary>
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

    /// <summary>Upstream MacWindowState::toggle_simple_fullscreen: nothing in native fullscreen; leave when in simple fullscreen; else
    /// enter, saving frame, content bounds and style mask, when the window is on a screen.</summary>
    internal static (SimpleFullscreenPlan? Plan, SimpleFullscreenSaved? State) PlanSimpleFullscreen(bool nativeFullscreen,
        SimpleFullscreenSaved? current, (ulong StyleMask, NsRect Frame, NsRect ScreenFrame)? geometry, Bounds contentBounds)
    {
        if (nativeFullscreen) return (null, current);
        if (current is not null) return (new SimpleFullscreenPlan.Exit(current), null);
        if (geometry is not { } g) return (null, null);
        return (new SimpleFullscreenPlan.Enter(g.ScreenFrame), new SimpleFullscreenSaved(g.Frame, contentBounds, g.StyleMask));
    }

    /// <summary>The window's style mask, AppKit frame and its screen's frame; null when closed or on no screen. Read-only.</summary>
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
