// CONTRACT (DX13, added by B 2026-12-06 under the lead's 23:41 pre-approval; design notes: coord/issues/B-surface-contract.md).
// App-produced surfaces: a producer (any thread) renders frames for a SurfaceId; core hands the newest finished frame to the
// renderer through ISurfaceHost on the main thread right before IPlatformWindow.Draw; the scene references it with a
// SurfaceSprite (bounds, clip, corner radii, opacity, generation).
namespace Gpx;

/// <summary>
/// Renderer capability for app-produced surfaces (DX13). Implemented by renderers (IRenderer) that can draw
/// <see cref="SurfaceSprite"/>s; platform windows expose it via <see cref="IPlatformWindow.SurfaceHost"/>.
/// All calls happen on the main thread, before the Draw call of the frame that uses them.
/// </summary>
public interface ISurfaceHost
{
    /// <summary>Copies a CPU frame (straight-alpha RGBA8, rows top to bottom, stride = Width*4) for id. The renderer keeps
    /// the most recent upload per id and samples it for SurfaceSprites with that id. size can change between uploads
    /// (the element was resized); generation increases strictly per id. The span is only valid during the call.</summary>
    void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba);
    /// <summary>Releases everything held for id (the source was disposed or its window closed). Unknown ids are ignored.</summary>
    void DestroySurface(SurfaceId id);
}

/// <summary>
/// Optional renderer capability (DX13 phase 2): a producer that already renders on the GPU draws straight into a
/// renderer-owned texture instead of reading pixels back and uploading them. Found as
/// <c>window.SurfaceHost as INativeSurfaceHost</c>; core uses it through <see cref="SurfaceSource.TryCreateNativeTarget"/>.
/// Generations are shared with <see cref="ISurfaceHost.UploadSurface"/>: per id they increase strictly across uploads and presents,
/// and the newest one wins.
/// </summary>
public interface INativeSurfaceHost
{
    /// <summary>Main thread. Creates a target of size (device px) for id. A later call for the same id replaces the earlier target,
    /// which then reports IsValid = false. DestroySurface(id) invalidates it too. Returns null when the renderer cannot create one
    /// right now (device lost, size 0).</summary>
    INativeSurfaceTarget? CreateNativeTarget(SurfaceId id, IntSize size);
}

/// <summary>
/// A renderer-owned GPU texture that a producer renders into (DX13 phase 2). Cast it to the backend's concrete type for the device,
/// queue and texture handles (wgpu: WgpuSurfaceTarget; Metal: A's target type; headless: HeadlessNativeTarget, a CPU stand-in).
/// The renderer stretches it to the sprite bounds when the element was resized after creation; create a new one from
/// <see cref="SurfaceSource.Resized"/>.
/// </summary>
public interface INativeSurfaceTarget : IDisposable
{
    /// <summary>The surface this target belongs to.</summary>
    SurfaceId Id { get; }
    /// <summary>Texture size in device px, fixed at creation.</summary>
    IntSize Size { get; }
    /// <summary>Backend name ("metal", "wgpu", "headless").</summary>
    string Backend { get; }
    /// <summary>False after Dispose, DestroySurface, replacement by a newer target, renderer disposal or device loss (any thread).</summary>
    bool IsValid { get; }
    /// <summary>Any thread. The producer's GPU work for generation is submitted in an order the renderer's later sampling respects
    /// (the backend documents how: same queue, or a shared event). From then on sprites with Generation &gt;= generation sample it.
    /// Returns false when the target is invalid or generation is not newer than the last upload/present for Id.</summary>
    bool Present(ulong generation);
}
