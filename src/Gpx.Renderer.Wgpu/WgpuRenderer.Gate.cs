using System.Diagnostics;
using System.Globalization;
using Gpx.Renderer.Wgpu.Native;

namespace Gpx.Renderer.Wgpu;

// wgpu-native v29.0.1.1 panics inside wgpuSurfaceConfigure on any configure error (and inside wgpuSurfaceGetCurrentTexture when
// the surface is unconfigured or the device is invalid); the panic cannot unwind through the C ABI, so the process aborts.
// Every configure and acquire therefore goes through this gate: 1. device lost → blocked, fallback requested at once;
// 2. platform precondition (Windows: src/Gpx.Platform.Windows/Rendering/PresentGate.cs) → blocked; 3. the surface's current
// capabilities must list the chosen format, alpha mode, present mode and usage (wgpu-core 29 configure_surface re-queries them).
// While blocked, Draw skips the frame and the surface is neither configured nor acquired; the next acquire reconfigures from
// scratch. A block lasting FallbackAfter raises FallbackRequested once. Residual risk: a hal-level configure failure while the
// precondition says yes, and unreported device loss (docs/WGPU.md section 5a).
internal sealed unsafe partial class WgpuRenderer
{
    internal const string DeviceLostReason = "wgpu device lost";
    static readonly bool s_quietGate = Environment.GetEnvironmentVariable("GPX_QUIET") == "1";
    bool _needsConfigure = true, _fallbackRaised;
    long _blockedSince;

    /// <summary>Asked before acquiring a surface texture; a non-null reason blocks presenting (IPresentGatedRenderer).</summary>
    internal Func<string?>? PresentPrecondition { get; set; }
    /// <summary>Why the last frame was not presented, or null when it was (IPresentGatedRenderer).</summary>
    internal string? PresentBlockedReason { get; private set; }
    /// <summary>Raised once when presenting stayed blocked past <see cref="FallbackAfter"/> or the device was lost (IPresentGatedRenderer).</summary>
    internal event Action<string>? FallbackRequested;
    Func<string?>? IPresentGatedRenderer.PresentPrecondition { get => PresentPrecondition; set => PresentPrecondition = value; }
    string? IPresentGatedRenderer.PresentBlockedReason => PresentBlockedReason;
    event Action<string>? IPresentGatedRenderer.FallbackRequested { add => FallbackRequested += value; remove => FallbackRequested -= value; }
    /// <summary>How long presenting may stay blocked before <see cref="FallbackRequested"/> fires (null: never for a blocked period; a lost
    /// device always requests it at once). Default 3 s, or GPX_WGPU_FALLBACK_AFTER_MS (milliseconds; "off" disables).</summary>
    internal TimeSpan? FallbackAfter { get; set; } = DefaultFallbackAfter();

    internal long ConfigureCount { get; private set; }
    internal long BlockedFrames { get; private set; }
    /// <summary>Times presenting resumed after a blocked period (a surface texture was acquired again).</summary>
    internal long Recoveries { get; private set; }
    internal long FallbackRequests { get; private set; }
    /// <summary>Times the surface configuration was chosen again because the surface's capabilities no longer listed it.</summary>
    internal long CapsReselections { get; private set; }
    /// <summary>Acquires that returned Lost / Outdated and went through the validated reconfigure.</summary>
    internal long SurfaceLostRecoveries { get; private set; }
    internal long SurfaceOutdatedRecoveries { get; private set; }
    /// <summary>wgpuSurfacePresent calls that returned an error status (logged by wgpu-native; never fatal).</summary>
    internal long PresentErrors { get; private set; }

    static TimeSpan? DefaultFallbackAfter()
    {
        var v = Environment.GetEnvironmentVariable("GPX_WGPU_FALLBACK_AFTER_MS")?.Trim();
        if (string.IsNullOrEmpty(v)) return TimeSpan.FromSeconds(3);
        if (v.Equals("off", StringComparison.OrdinalIgnoreCase)) return null;
        return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) && ms >= 0 ? TimeSpan.FromMilliseconds(ms) : TimeSpan.FromSeconds(3);
    }

    /// <summary>Gate steps 1 and 2: device and platform precondition. False (and blocked) when presenting is not allowed now.</summary>
    bool CheckPresentAllowed()
    {
        if (IsDisposed) return false;
        if (_ctx.DeviceLost) { Block(DeviceLostReason); return false; }
        if (PresentPrecondition is { } check)
        {
            string? why;
            try { why = check(); }
            catch (Exception e) { why = $"present precondition threw {e.GetType().Name}: {e.Message}"; }
            if (IsDisposed) return false;
            if (why is not null) { Block(why); return false; }
        }
        return true;
    }

    ulong RequestedUsage => Usage.TextureRenderAttachment | (_surfaceCopySrc ? Usage.TextureCopySrc : 0);

    // A DirectComposition visual is clipped, not scaled, by the HWND. Keep _size in
    // client pixels for layout, shaders and capture. Only the swapchain gets extra space.
    const int WidthStep = 256, HeightStep = 192;
    IntSize _bufferSize;

    bool FitsCompositionBuffer(IntSize size) =>
        _bufferSize.Width - size.Width is >= 0 and <= 2 * WidthStep &&
        _bufferSize.Height - size.Height is >= 0 and <= 2 * HeightStep;

    void SetClientViewport(nint pass)
    {
        if (_composition && _bufferSize != _size)
            Native.Wgpu.wgpuRenderPassEncoderSetViewport(pass, 0, 0, _size.Width, _size.Height, 0, 1);
    }

    /// <summary>Why wgpu-core would reject the chosen configuration with these capabilities (null when it is accepted). Mirrors
    /// wgpu-core 29 configure_surface: format listed, alpha mode listed (Auto needs Opaque or Inherit), present mode listed, usage a subset.</summary>
    internal string? ConfigProblem(SurfaceCaps c)
    {
        if (!c.Formats.Contains(_surfaceFormat)) return $"format {_surfaceFormat} is not supported (surface offers {string.Join(", ", c.Formats)})";
        bool alphaOk = _alphaMode == WGPUCompositeAlphaMode.Auto
            ? c.AlphaModes.Contains(WGPUCompositeAlphaMode.Opaque) || c.AlphaModes.Contains(WGPUCompositeAlphaMode.Inherit)
            : c.AlphaModes.Contains(_alphaMode);
        if (!alphaOk) return $"alpha mode {_alphaMode} is not supported (surface offers {string.Join(", ", c.AlphaModes)})";
        if (!c.PresentModes.Contains(_presentMode)) return $"present mode {_presentMode} is not supported (surface offers {string.Join(", ", c.PresentModes)})";
        if ((RequestedUsage & ~c.Usages) != 0) return $"usage 0x{RequestedUsage:X} is not supported (surface offers 0x{c.Usages:X})";
        return null;
    }

    /// <summary>Gate step 3 and the only caller of wgpuSurfaceConfigure: validates the configuration against the surface's current
    /// capabilities, chooses it again when they changed, and configures. False (and blocked) when it cannot be configured safely.</summary>
    bool TryConfigure()
    {
        if (_backend is null || _size.Width <= 0 || _size.Height <= 0) return false;
        var caps = _backend.GetCapabilities(_ctx.Adapter);
        if (caps is null || caps.Formats.Length == 0)
        {
            BlockSurface("surface capabilities unavailable (wgpuSurfaceGetCapabilities failed or listed no formats)");
            return false;
        }
        if (_alphaSelectionDirty)
        {
            _alphaMode = SelectAlpha(caps.AlphaModes, _waylandAlpha);
            _alphaSelectionDirty = false;
        }
        if (ConfigProblem(caps) is not null)
        {
            ChooseFrom(caps);
            CapsReselections++;
            if (s_prewarm) _ctx.StartPrewarm(_viewFormat, SurfaceRetainable);
            if (ConfigProblem(caps) is { } problem) { BlockSurface("surface cannot be configured: " + problem); return false; }
        }
        uint max = _ctx.Limits.MaxTextureDimension2D;
        if (max > 0 && ((uint)_size.Width > max || (uint)_size.Height > max))
        {
            Block($"surface size {_size.Width}x{_size.Height} exceeds the device limit {max}");
            return false;
        }
        // Allocate exactly once at startup. On resize round up, with one extra step of
        // shrink hysteresis so crossing the same boundary back and forth stays cheap.
        var bufferSize = _size;
        if (_composition && _configured)
        {
            int Round(int value, int step) => (int)Math.Min(max == 0 ? int.MaxValue : (long)max, ((long)value + step - 1) / step * step);
            bufferSize = new(Round(_size.Width, WidthStep), Round(_size.Height, HeightStep));
        }
        var viewFormat = _viewFormat;
        var config = new WGPUSurfaceConfiguration
        {
            Device = _ctx.Device,
            Format = _surfaceFormat,
            Usage = RequestedUsage,
            Width = (uint)bufferSize.Width,
            Height = (uint)bufferSize.Height,
            ViewFormatCount = viewFormat != _surfaceFormat ? 1u : 0u,
            ViewFormats = viewFormat != _surfaceFormat ? &viewFormat : null,
            AlphaMode = _alphaMode,
            PresentMode = _presentMode,
        };
        _backend.Configure(&config);
        _bufferSize = bufferSize;
        _configured = true;
        _needsConfigure = false;
        ConfigureCount++;
        return true;
    }

    /// <summary>Marks presenting blocked: the frame is skipped and the surface is reconfigured from scratch once the gate opens.</summary>
    void Block(string reason)
    {
        bool changed = PresentBlockedReason != reason;
        PresentBlockedReason = reason;
        _needsConfigure = true;
        if (_blockedSince == 0) _blockedSince = Stopwatch.GetTimestamp();
        if (!_capturing && !_retrying) BlockedFrames++;
        NoteSkip("blocked: " + reason);
        if (changed && !s_quietGate)
            Console.Error.WriteLine($"[gpx] wgpu: presenting blocked ({reason}); frames are skipped and the surface is not configured until this clears");
    }

    /// <summary>A block caused by the surface itself. Under the render-only rule, before Vulkan ever configured this surface (its
    /// capabilities changed between creation and the first frame), the rule is turned off and the fallback is requested at once:
    /// the window goes to software-gdi and its switch back creates the renderer on D3D12. After a successful Vulkan configure the
    /// block is handled as on any backend.</summary>
    void BlockSurface(string reason)
    {
        Block(reason);
        if (!_ctx.RenderOnlyVulkan || ConfigureCount > 0 || _vulkanSurfaceFailed) return;
        _vulkanSurfaceFailed = true;
        WgpuContext.DemoteVulkan(_ctx, reason);
    }

    bool _vulkanSurfaceFailed;

    /// <summary>Called when a surface texture was acquired: ends a blocked period.</summary>
    void Unblock()
    {
        if (PresentBlockedReason is not { } was) return;
        double ms = _blockedSince != 0 ? Stopwatch.GetElapsedTime(_blockedSince).TotalMilliseconds : 0;
        PresentBlockedReason = null;
        _blockedSince = 0;
        _fallbackRaised = false;
        Recoveries++;
        if (!s_quietGate)
            Console.Error.WriteLine($"[gpx] wgpu: presenting resumed after {ms.ToString("F0", CultureInfo.InvariantCulture)} ms blocked ({was}); surface reconfigured");
    }

    /// <summary>Raises <see cref="FallbackRequested"/> once per blocked period: at once for <paramref name="immediately"/>, otherwise
    /// when the block has lasted <see cref="FallbackAfter"/>. Called from Draw only.</summary>
    void RequestFallbackIfBlocked(bool immediately)
    {
        if (PresentBlockedReason is not { } reason || _fallbackRaised) return;
        if (!immediately)
        {
            if (FallbackAfter is not { } after || _blockedSince == 0 || Stopwatch.GetElapsedTime(_blockedSince) < after) return;
        }
        _fallbackRaised = true;
        FallbackRequests++;
        var handler = FallbackRequested;
        if (!s_quietGate)
            Console.Error.WriteLine($"[gpx] wgpu: presenting blocked too long ({reason}); fallback requested" + (handler is null ? " (no handler: frames stay skipped)" : ""));
        if (handler is null) return;
        try { handler(reason); }
        catch (Exception e) { Console.Error.WriteLine($"[gpx] wgpu: FallbackRequested handler threw {e.GetType().Name}: {e.Message}"); }
    }
}
