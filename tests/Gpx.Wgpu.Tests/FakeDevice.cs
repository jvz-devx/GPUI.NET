using System.Runtime.CompilerServices;

namespace Gpx.Wgpu.Tests;

/// <summary>Native hooks for tests that exercise the renderer without acquiring a GPU.</summary>
static unsafe class FakeDevice
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Limits>k__BackingField")]
    static extern ref WGPULimits DeviceLimits(WgpuContext context);

    public static WgpuRenderer Renderer(WgpuAtlas.CreateTexture create, Action<nint>? release = null, uint? limit = null, Action? cleanup = null)
    {
        var context = new WgpuContext(() => { }, cleanup ?? (() => { }));
        if (limit is { } size) DeviceLimits(context).MaxTextureDimension2D = size;
        return new WgpuRenderer(context, null, create, new(_ => 0, (_, _, _) => { }, release ?? (_ => { })));
    }

    public static void CompleteMap(WGPUCallbackInfo registration, WGPUMapAsyncStatus status)
    {
        var callback = (delegate* unmanaged[Cdecl]<WGPUMapAsyncStatus, WGPUStringView, void*, void*, void>)registration.Callback;
        callback(status, WGPUStringView.Null, registration.Userdata1, registration.Userdata2);
    }
}
