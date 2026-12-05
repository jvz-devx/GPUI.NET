// CONTRACT (DX13, added by B 2026-12-06 under the lead's 23:41 pre-approval; design notes: internal design notes).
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
