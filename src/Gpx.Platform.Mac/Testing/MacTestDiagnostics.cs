using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac.Testing;

/// <summary>Reads in-process macOS diagnostics for tests and evidence reports.</summary>
public static class MacTestDiagnostics
{
    /// <summary>Reads the live native object counts and AppKit handler counters.</summary>
    public static unsafe MacCounterSnapshot Counters()
    {
        Callbacks.EnsureInstalled();
        GpxDebugCounters counters;
        N.gpx_debug_counters(&counters);
        return new MacCounterSnapshot(counters,
            Interlocked.Read(ref MacDiagnostics.s_pendingDispatch) + Interlocked.Read(ref MacDiagnostics.s_windowHandles));
    }
}

/// <summary>Read-only counts of live native objects and AppKit handler invocations.</summary>
public sealed class MacCounterSnapshot
{
    readonly GpxDebugCounters _counts;

    internal MacCounterSnapshot(GpxDebugCounters counts, long managedHandles)
    {
        _counts = counts;
        ManagedHandles = managedHandles;
    }

    /// <summary>Live AppKit windows.</summary>
    public long WindowsLive => _counts.WindowsLive;
    /// <summary>Live AppKit content views.</summary>
    public long ViewsLive => _counts.ViewsLive;
    /// <summary>Live Metal layers.</summary>
    public long MetalLayersLive => _counts.MetalLayersLive;
    /// <summary>Live Metal GPU contexts.</summary>
    public long GpuContextsLive => _counts.GpuContextsLive;
    /// <summary>Live CoreText text systems.</summary>
    public long TextSystemsLive => _counts.TextSystemsLive;
    /// <summary>Live sprite atlas textures.</summary>
    public long AtlasTexturesLive => _counts.AtlasTexturesLive;
    /// <summary>Font entries cached by the native text systems.</summary>
    public long FontsCached => _counts.FontsCached;
    /// <summary>AppKit windows created so far.</summary>
    public long WindowsCreated => _counts.WindowsCreated;
    /// <summary>AppKit windows destroyed so far.</summary>
    public long WindowsDestroyed => _counts.WindowsDestroyed;
    /// <summary>Key-down events delivered to the content view.</summary>
    public long KeyDown => _counts.KeyDown;
    /// <summary>Key-up events delivered to the content view.</summary>
    public long KeyUp => _counts.KeyUp;
    /// <summary>Modifier-key changes delivered to the content view.</summary>
    public long FlagsChanged => _counts.FlagsChanged;
    /// <summary>Mouse-down events delivered to the content view.</summary>
    public long MouseDown => _counts.MouseDown;
    /// <summary>Mouse-up events delivered to the content view.</summary>
    public long MouseUp => _counts.MouseUp;
    /// <summary>Mouse-move events delivered to the content view.</summary>
    public long MouseMoved => _counts.MouseMoved;
    /// <summary>Mouse-drag events delivered to the content view.</summary>
    public long MouseDragged => _counts.MouseDragged;
    /// <summary>Mouse-exit events delivered to the content view.</summary>
    public long MouseExited => _counts.MouseExited;
    /// <summary>Scroll-wheel events delivered to the content view.</summary>
    public long ScrollWheel => _counts.ScrollWheel;
    /// <summary>Calls to the AppKit key-equivalent handler.</summary>
    public long PerformKeyEquivalent => _counts.PerformKeyEquivalent;
    /// <summary>Calls to the AppKit key interpretation handler.</summary>
    public long InterpretKeyEvents => _counts.InterpretKeyEvents;
    /// <summary>Text insertions through NSTextInputClient.</summary>
    public long InsertText => _counts.InsertText;
    /// <summary>Marked text updates through NSTextInputClient.</summary>
    public long SetMarkedText => _counts.SetMarkedText;
    /// <summary>Marked text clears through NSTextInputClient.</summary>
    public long UnmarkText => _counts.UnmarkText;
    /// <summary>Synthetic events posted to AppKit window or view handlers.</summary>
    public long SyntheticPosted => _counts.SyntheticPosted;
    /// <summary>Frames presented by the native renderer.</summary>
    public long FramesPresented => _counts.FramesPresented;
    /// <summary>Native display-link callbacks delivered so far.</summary>
    public long DisplayLinkCallbacks => _counts.DisplayLinkCallbacks;
    /// <summary>Managed handles held for native windows and queued dispatches.</summary>
    public long ManagedHandles { get; }
    /// <summary>Live renderer surface textures.</summary>
    public long SurfacesLive => _counts.SurfacesLive;
    /// <summary>Pixel uploads to renderer surfaces.</summary>
    public long SurfaceUploads => _counts.SurfaceUploads;
    /// <summary>Surface sprites drawn with a texture.</summary>
    public long SurfaceSpritesDrawn => _counts.SurfaceSpritesDrawn;
    /// <summary>Surface sprites skipped because no texture was available.</summary>
    public long SurfaceSpritesSkipped => _counts.SurfaceSpritesSkipped;
    /// <summary>Native surface render targets created so far.</summary>
    public long NativeTargetsCreated => _counts.NativeTargetsCreated;
    /// <summary>Successful presents of native surface render targets.</summary>
    public long NativePresents => _counts.NativePresents;
}
