using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>Live native objects and AppKit handler counters, read from the Objective-C shim (agent A).
/// Input counters are incremented inside the NSView/NSTextInputClient methods, so they prove an event went through AppKit.</summary>
public sealed record NativeCounters(
    long WindowsLive, long ViewsLive, long MetalLayersLive, long GpuContextsLive, long TextSystemsLive, long AtlasTexturesLive,
    long FontsCached, long WindowsCreated, long WindowsDestroyed,
    long KeyDown, long KeyUp, long FlagsChanged, long MouseDown, long MouseUp, long MouseMoved, long MouseDragged, long MouseExited,
    long ScrollWheel, long PerformKeyEquivalent, long InterpretKeyEvents, long InsertText, long SetMarkedText, long UnmarkText,
    long SyntheticPosted, long FramesPresented, long DisplayLinkCallbacks,
    // ManagedHandles: managed GCHandles held for native callbacks (open MacWindows + queued dispatches).
    long ManagedHandles,
    // DX13 surfaces: textures held, uploads, sprites drawn, sprites skipped (no upload for that id yet).
    long SurfacesLive = 0, long SurfaceUploads = 0, long SurfaceSpritesDrawn = 0, long SurfaceSpritesSkipped = 0,
    // DX13 phase 2 (GPU producers): native targets created, successful presents.
    long NativeTargetsCreated = 0, long NativePresents = 0);

/// <summary>One display as seen by AppKit.</summary>
public sealed record DisplayInfo(float Width, float Height, float Scale, float RefreshHz);

/// <summary>Renderer/backend/driver facts for logs, bug reports and <c>./gx doctor</c> (DX5).</summary>
public sealed record PlatformDiagnostics(
    string Platform, string Renderer, bool MetalAvailable, string MetalDevice, int GpuFamilyApple, bool GpuFamilyMac2,
    bool UnifiedMemory, ulong RecommendedMaxWorkingSetBytes, string ShaderLibrary, int NativeAbiVersion, string OsVersion,
    IReadOnlyList<DisplayInfo> Displays, string? FallbackReason)
{
    /// <summary>Multi-line, human-readable form.</summary>
    public override string ToString() =>
        $"platform        {Platform}\n" +
        $"renderer        {Renderer}{(FallbackReason is null ? "" : " (" + FallbackReason + ")")}\n" +
        $"metal device    {(MetalAvailable ? MetalDevice : "unavailable")}\n" +
        $"gpu family      {(GpuFamilyApple > 0 ? "Apple" + GpuFamilyApple : "-")}{(GpuFamilyMac2 ? " + Mac2" : "")}, unified memory {UnifiedMemory}\n" +
        $"working set     {RecommendedMaxWorkingSetBytes / (1024 * 1024)} MiB recommended max\n" +
        $"shader library  {ShaderLibrary}\n" +
        $"native shim     libgpx_native ABI {NativeAbiVersion}\n" +
        $"macOS           {OsVersion}\n" +
        string.Concat(Displays.Select((d, i) => $"display {i}       {d.Width}x{d.Height} pt @{d.Scale}x, {d.RefreshHz} Hz\n"));

    /// <summary>Single-line JSON (no reflection).</summary>
    public string ToJson()
    {
        static string Q(string? s) => s is null ? "null" : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var displays = string.Join(",", Displays.Select(d => $"{{\"width\":{d.Width},\"height\":{d.Height},\"scale\":{d.Scale},\"refresh_hz\":{d.RefreshHz}}}"));
        return $"{{\"platform\":{Q(Platform)},\"renderer\":{Q(Renderer)},\"metal_available\":{(MetalAvailable ? "true" : "false")}," +
               $"\"metal_device\":{Q(MetalDevice)},\"gpu_family_apple\":{GpuFamilyApple},\"gpu_family_mac2\":{(GpuFamilyMac2 ? "true" : "false")}," +
               $"\"unified_memory\":{(UnifiedMemory ? "true" : "false")},\"recommended_max_working_set\":{RecommendedMaxWorkingSetBytes}," +
               $"\"shader_library\":{Q(ShaderLibrary)},\"native_abi\":{NativeAbiVersion},\"os\":{Q(OsVersion)},\"displays\":[{displays}]," +
               $"\"fallback_reason\":{Q(FallbackReason)}}}";
    }
}

/// <summary>Per-presented-frame timing drained from the native ring (D/E benchmarks).</summary>
/// <param name="FrameIndex">Process-wide present counter.</param>
/// <param name="CpuMs">CPU time encoding the frame in the shim (copy + encode + present scheduling).</param>
/// <param name="GpuMs">MTLCommandBuffer GPUEndTime − GPUStartTime; null for the CoreGraphics renderer.</param>
/// <param name="CommitUptimeNs">CLOCK_UPTIME_RAW right before commit.</param>
/// <param name="PresentedUptimeNs">CAMetalDrawable presentedTime (same clock), null if not (yet) reported.</param>
/// <param name="IsCapture">The present was a CaptureFrame re-present.</param>
public readonly record struct FrameTiming(long FrameIndex, double CpuMs, double? GpuMs, ulong CommitUptimeNs, ulong? PresentedUptimeNs, bool IsCapture);

/// <summary>Process-wide diagnostics for the macOS platform (agent A).</summary>
public static unsafe class MacDiagnostics
{
    static int s_exceptionCount;
    internal static long s_pendingDispatch;
    internal static long s_windowHandles;

    /// <summary>Exceptions thrown by managed code inside native callbacks (they cannot propagate into AppKit).</summary>
    public static int CallbackExceptionCount => s_exceptionCount;
    /// <summary>Called for every exception caught at the native boundary. Default: write to stderr.</summary>
    public static Action<Exception>? OnCallbackException { get; set; }
    /// <summary>The last exception caught at the native boundary.</summary>
    public static Exception? LastCallbackException { get; private set; }

    internal static void ReportException(Exception e)
    {
        Interlocked.Increment(ref s_exceptionCount);
        LastCallbackException = e;
        try
        {
            if (OnCallbackException is { } h) h(e);
            else Console.Error.WriteLine("[gpx] exception in platform callback: " + e);
        }
        catch { }
    }

    /// <summary>Native live objects + AppKit handler counters (see <see cref="NativeCounters"/>).</summary>
    public static NativeCounters Counters()
    {
        Callbacks.EnsureInstalled();
        GpxDebugCounters c;
        N.gpx_debug_counters(&c);
        return new NativeCounters(c.WindowsLive, c.ViewsLive, c.MetalLayersLive, c.GpuContextsLive, c.TextSystemsLive, c.AtlasTexturesLive,
            c.FontsCached, c.WindowsCreated, c.WindowsDestroyed, c.KeyDown, c.KeyUp, c.FlagsChanged, c.MouseDown, c.MouseUp, c.MouseMoved,
            c.MouseDragged, c.MouseExited, c.ScrollWheel, c.PerformKeyEquivalent, c.InterpretKeyEvents, c.InsertText, c.SetMarkedText,
            c.UnmarkText, c.SyntheticPosted, c.FramesPresented, c.DisplayLinkCallbacks,
            Interlocked.Read(ref s_pendingDispatch) + Interlocked.Read(ref s_windowHandles),
            c.SurfacesLive, c.SurfaceUploads, c.SurfaceSpritesDrawn, c.SurfaceSpritesSkipped, c.NativeTargetsCreated, c.NativePresents);
    }

    /// <summary>How synthetic input reaches AppKit (for self-test reports).</summary>
    public const string InjectionMethod =
        "keys, mouse down/up/drag: [NSWindow sendEvent:] with NSEvents; mouse moved/exited and scroll wheel: NSEvent (scroll built from a CGEvent, never posted to the system) delivered to the NSView handler; text/IME: NSTextInputClient insertText:/setMarkedText:/unmarkText on the view";

    static int s_diagEmitted;

    /// <summary>With <c>GPX_DIAG=1</c>: one <c>GPX_DIAG {json}</c> line on stderr when the first window on a built-in lane (metal, coregraphics, or the
    /// fallback after an external renderer failed) starts; external renderers (wgpu) print their own line
    /// (E's format, coord/issues/E-trace-format.md). Fields: renderer, backend, adapter, device_type, software, driver,
    /// shader_library, native_lib, os, headless, fallback_reason.</summary>
    internal static void EmitDiagOnce(RendererInfo info, string? fallbackReason)
    {
        static string Snake(string t) => t switch { "DiscreteGpu" => "discrete_gpu", "IntegratedGpu" => "integrated_gpu", "VirtualGpu" => "virtual_gpu", "Cpu" => "cpu", _ => "unknown" };
        if (Environment.GetEnvironmentVariable("GPX_DIAG") != "1" || Interlocked.Exchange(ref s_diagEmitted, 1) != 0) return;
        var d = Collect(info.Renderer);
        static string Q(string? s) => s is null ? "null" : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        Console.Error.WriteLine("GPX_DIAG {" +
            $"\"renderer\":{Q(info.Renderer)},\"backend\":{Q(info.Backend.ToLowerInvariant())},\"adapter\":{Q(info.Adapter)},\"device\":{Q(info.Adapter)}," +
            $"\"device_type\":{Q(Snake(info.DeviceType))},\"software\":{(info.IsSoftware ? "true" : "false")},\"driver\":{Q(info.Driver)}," +
            $"\"shader_library\":{Q(d.ShaderLibrary)},\"native_lib\":{Q("libgpx_native ABI " + d.NativeAbiVersion)},\"os\":{Q("macOS " + d.OsVersion)}," +
            $"\"headless\":false,\"fallback_reason\":{Q(fallbackReason)}}}");
        Console.Error.Flush();
    }

    /// <summary>Collects renderer/backend/driver information. Safe to call before or without MacPlatform.</summary>
    public static PlatformDiagnostics Collect(string? rendererInUse = null)
    {
        Callbacks.EnsureInstalled();
        var ctx = MetalContext.Shared;
        GpxSystemInfo si;
        N.gpx_system_info(ctx?.Handle ?? 0, &si);
        var displays = new List<DisplayInfo>();
        for (int i = 0; i < Math.Min(si.DisplayCount, 8); i++)
            displays.Add(new DisplayInfo(si.DisplayW[i], si.DisplayH[i], si.DisplayScale[i], si.DisplayRefreshHz[i]));
        string device = new((char*)si.DeviceName, 0, si.DeviceNameLen);
        string shaders = si.HasMetal == 0 ? "none" : si.ShadersFromSource == 1 ? "runtime-compiled from embedded source (fallback)" : "offline metallib (embedded)";
        string renderer = rendererInUse ?? MacPlatform.Current?.RendererName ?? (ctx is null ? "coregraphics" : "metal");
        return new PlatformDiagnostics("macos-appkit-metal", renderer, si.HasMetal != 0, device, si.GpuFamilyApple, si.GpuFamilyMac == 2,
            si.UnifiedMemory != 0, si.RecommendedMaxWorkingSet, shaders, si.AbiVersion, $"{si.OsMajor}.{si.OsMinor}.{si.OsPatch}",
            displays, MacPlatform.Current?.BuiltInFallbackReason);
    }

    // ------------------------------------------------------------------ synthetic input helpers (D's proposal; forward to MacWindow)
    static MacWindow W(IPlatformWindow w) => w as MacWindow ?? throw new ArgumentException("not a MacWindow", nameof(w));
    /// <summary>Clicks at a window-content point through AppKit (mouse down + up NSEvents).</summary>
    public static void PostMouseClick(IPlatformWindow w, Point p, MouseButton b = MouseButton.Left, int clickCount = 1, Modifiers m = default)
        => W(w).SimulateClick(p, b, m, clickCount);
    /// <summary>Moves (or drags, when <paramref name="pressed"/> is set) the mouse through AppKit.</summary>
    public static void PostMouseMove(IPlatformWindow w, Point p, MouseButton? pressed = null) => W(w).SimulateMouseMove(p, pressed);
    /// <summary>Types keystrokes ("cmd-s", "a b enter") as key NSEvents through AppKit.</summary>
    public static void PostKeystroke(IPlatformWindow w, string keystrokes) => W(w).SimulateKeystrokes(keystrokes);
    /// <summary>Types text: each US-ANSI-typeable character as key down/up NSEvents (→ keyDown → interpretKeyEvents → insertText),
    /// anything else (non-ASCII, emoji, CJK) via insertText: the way an input method commits text.</summary>
    public static void PostText(IPlatformWindow w, string text) => W(w).SimulateText(text);
    /// <summary>Sets IME marked text through the NSTextInputClient path, as an input method would.</summary>
    public static void PostMarkedText(IPlatformWindow w, string marked, Utf16Range selected) => W(w).SimulateImeSetMarkedText(marked, selected);
    /// <summary>Posts a precise (trackpad-style) scroll wheel event built from a CGEvent.</summary>
    public static void PostScrollWheel(IPlatformWindow w, Point p, Point deltaPx, TouchPhase phase = TouchPhase.Moved)
        => W(w).SimulateScroll(p, deltaPx, precise: true, phase);
}
