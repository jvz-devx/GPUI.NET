using System.Diagnostics;
using System.Globalization;
using Gpx.Renderer.Wgpu.Native;

namespace Gpx.Renderer.Wgpu;

// Configure/reconfigure must never abort the process. wgpu-native v29.0.1.1 panics inside wgpuSurfaceConfigure on any
// configure error (and inside wgpuSurfaceGetCurrentTexture when the surface is unconfigured or the device is invalid); the panic cannot
// unwind through the C ABI, so the process aborts. Nothing can catch it, so every configure and acquire goes through this gate:
//   1. device lost → blocked (and the window is asked to fall back right away: this renderer cannot present again);
//   2. the platform precondition (IPresentGatedRenderer.PresentPrecondition; Windows: desktop/session checks, see
//      src/Gpx.Platform.Windows/Rendering/PresentGate.cs; Mac/Linux: none) → blocked with its reason;
//   3. before wgpuSurfaceConfigure: the surface's current capabilities must list the chosen format, alpha mode, present mode and usage
//      (wgpu-core 29 configure_surface re-queries them and fails otherwise); if they changed, the configuration is chosen again.
// While blocked, Draw skips the frame (uploads still happen, so Capture re-renders it offscreen) and the surface is neither configured
// nor acquired. The first acquire after the gate opens again reconfigures from scratch. A block that lasts FallbackAfter raises
// FallbackRequested once, so the window can switch to its CPU renderer. Residual risk (not predictable from here): a hal-level configure
// failure while the precondition says yes, and device loss that has not been reported yet (docs/WGPU.md section 5a).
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
    /// <inheritdoc/>
    Func<string?>? IPresentGatedRenderer.PresentPrecondition { get => PresentPrecondition; set => PresentPrecondition = value; }
    /// <inheritdoc/>
    string? IPresentGatedRenderer.PresentBlockedReason => PresentBlockedReason;
    /// <inheritdoc/>
    event Action<string>? IPresentGatedRenderer.FallbackRequested { add => FallbackRequested += value; remove => FallbackRequested -= value; }
    /// <summary>How long presenting may stay blocked before <see cref="FallbackRequested"/> fires (null: never for a blocked period; a lost
    /// device always requests it at once). Default 3 s, or GPX_WGPU_FALLBACK_AFTER_MS (milliseconds; "off" disables).</summary>
    internal TimeSpan? FallbackAfter { get; set; } = DefaultFallbackAfter();

    /// <summary>wgpuSurfaceConfigure calls made (initial, resize, recovery). Every one passed the gate first.</summary>
    internal long ConfigureCount { get; private set; }
    /// <summary>Draw calls whose frame was skipped because presenting was blocked (precondition, capabilities or device loss).</summary>
    internal long BlockedFrames { get; private set; }
    /// <summary>Times presenting resumed after a blocked period (a surface texture was acquired again).</summary>
    internal long Recoveries { get; private set; }
    /// <summary>Times <see cref="FallbackRequested"/> was raised.</summary>
    internal long FallbackRequests { get; private set; }
    /// <summary>Times the surface configuration was chosen again because the surface's capabilities no longer listed it.</summary>
    internal long CapsReselections { get; private set; }
    /// <summary>Acquires that returned Lost / Outdated and went through the validated reconfigure.</summary>
    internal long SurfaceLostRecoveries { get; private set; }
    /// <inheritdoc cref="SurfaceLostRecoveries"/>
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
            Block("surface capabilities unavailable (wgpuSurfaceGetCapabilities failed or listed no formats)");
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
            if (ConfigProblem(caps) is { } problem) { Block("surface cannot be configured: " + problem); return false; }
        }
        uint max = _ctx.Limits.MaxTextureDimension2D;
        if (max > 0 && ((uint)_size.Width > max || (uint)_size.Height > max))
        {
            Block($"surface size {_size.Width}x{_size.Height} exceeds the device limit {max}");
            return false;
        }
        var viewFormat = _viewFormat;
        var config = new WGPUSurfaceConfiguration
        {
            Device = _ctx.Device,
            Format = _surfaceFormat,
            Usage = RequestedUsage,
            Width = (uint)_size.Width,
            Height = (uint)_size.Height,
            ViewFormatCount = viewFormat != _surfaceFormat ? 1u : 0u,
            ViewFormats = viewFormat != _surfaceFormat ? &viewFormat : null,
            AlphaMode = _alphaMode,
            PresentMode = _presentMode,
        };
        _backend.Configure(&config);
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
