using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// DX13 phase 2 on the Metal lane (agent A2): a renderer-owned MTLTexture that a GPU producer renders into, so frames need no CPU
/// readback and upload. Get one from <see cref="SurfaceSource.TryCreateNativeTarget"/> (cast the result) or
/// <see cref="MetalSurfaceHost.CreateMetalTarget"/>.
/// <para>Contract for producers: render into <see cref="Texture"/> (MTLPixelFormatRGBA8Unorm, <see cref="Size"/>, premultiplied
/// alpha, private storage) with command buffers from <see cref="Queue"/>, the renderer's own MTLCommandQueue, then call
/// <see cref="Present"/> (or SurfaceSource.PresentNative) after committing them. Sync model: single-queue ordering. Work committed
/// to Queue before Present runs before any frame the renderer commits afterwards, and Metal's hazard tracking orders the producer's
/// next write after a frame that samples the texture. No MTLSharedEvent is waited on, so work encoded on another queue is not
/// synchronized: use Queue. The renderer samples the one texture; a producer that commits a new frame before the window's next draw
/// may show that newer content under the older generation (newest wins).</para>
/// <para>Not zero-copy across processes or APIs: the texture lives on this process's MTLDevice. External decoders (VideoToolbox,
/// IOSurface-backed CVPixelBuffers) still need their own blit or render into it.</para>
/// The handles stay alive while this object is undisposed (it retains them), so a producer thread never sees a dangling device;
/// after invalidation (DestroySurface, replacement, host disposal) <see cref="Present"/> returns false.
/// </summary>
public sealed unsafe class MetalSurfaceTarget : INativeSurfaceTarget
{
    readonly object _gate = new();
    nint _target;

    internal MetalSurfaceTarget(nint target, SurfaceId id, IntSize size)
    {
        _target = target; Id = id; Size = size;
        nint d, q, t;
        N.gpx_surface_native_handles(target, &d, &q, &t);
        Device = d; Queue = q; Texture = t;
    }

    /// <inheritdoc/>
    public SurfaceId Id { get; }
    /// <inheritdoc/>
    public IntSize Size { get; }
    /// <inheritdoc/>
    public string Backend => "metal";
    /// <summary>id&lt;MTLDevice&gt; of the renderer (unretained pointer; valid while this target is undisposed).</summary>
    public nint Device { get; }
    /// <summary>id&lt;MTLCommandQueue&gt; of the renderer: commit the producer's command buffers here (see the class remarks).</summary>
    public nint Queue { get; }
    /// <summary>id&lt;MTLTexture&gt; to render into: RGBA8Unorm, premultiplied alpha, usage render target + shader read/write.</summary>
    public nint Texture { get; }
    /// <summary>MTLPixelFormat of <see cref="Texture"/> (MTLPixelFormatRGBA8Unorm = 70).</summary>
    public int PixelFormat => 70;
    /// <summary>Content is premultiplied alpha (like the wgpu lane's target).</summary>
    public bool Premultiplied => true;

    /// <inheritdoc/>
    public bool IsValid { get { lock (_gate) return _target != 0 && N.gpx_surface_native_valid(_target) != 0; } }

    /// <inheritdoc/>
    public bool Present(ulong generation)
    {
        lock (_gate) return _target != 0 && N.gpx_surface_native_present(_target, generation) != 0;
    }

    /// <summary>Test/diagnostic producer: clears <see cref="Texture"/> to a premultiplied colour with a render pass committed on
    /// <see cref="Queue"/> (what a real producer does), optionally waiting for the GPU. False after Dispose. Any thread.</summary>
    public bool DebugClear(Rgba premultiplied, bool waitUntilCompleted = false)
    {
        lock (_gate)
            return _target != 0 && N.gpx_surface_native_debug_clear(_target, premultiplied.R, premultiplied.G, premultiplied.B, premultiplied.A,
                waitUntilCompleted ? 1 : 0) != 0;
    }

    /// <summary>Invalidates the target and drops its handles (the content already presented stays on screen until replaced). Any thread.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            var t = _target; _target = 0;
            if (t != 0) N.gpx_surface_native_release(t);
        }
    }
}
