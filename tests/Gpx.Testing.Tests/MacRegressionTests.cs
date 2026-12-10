using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Testing.Tests;

/// <summary>Property tests for fixed macOS backend bugs that have a headless seam.</summary>
static class MacRegressionTests
{
    static readonly string?[] Choices = [null, "", "  ", "wgpu", " METAL ", "cg", "CoreGraphics", "software", "auto", "vulkan"];

    public static void Register(TestRegistry tests) => tests.Group("regress", group =>
    {
        // e853036
        group.Test("mac renderer: GPX_RENDERER beats the window preference, which beats the platform default", () =>
            Prop.ForAll(g => (Env: g.Pick(Choices), Default: g.Pick(Choices), OtherDefault: g.Pick(Choices),
                    Window: g.Pick(Enum.GetValues<RendererPreference>()), OtherWindow: g.Pick(Enum.GetValues<RendererPreference>())),
                x =>
                {
                    var request = MacPlatform.RendererRequest(x.Env, x.Window, x.Default);
                    if (!string.IsNullOrWhiteSpace(x.Env))
                        Assert.Equal(MacPlatform.RendererRequest(x.Env, x.OtherWindow, x.OtherDefault), request, "a set GPX_RENDERER must decide alone");
                    else if (x.Window != RendererPreference.Auto)
                        Assert.Equal(MacPlatform.RendererRequest(null, x.Window, x.OtherDefault), request,
                            "an explicit window preference must ignore the platform default");
                    else if (!string.IsNullOrWhiteSpace(x.Default))
                        Assert.Equal(MacPlatform.RendererRequest(x.Default, RendererPreference.Auto, null), request,
                            "an Auto window must use the platform default");
                    else
                        Assert.Equal("auto", request.Choice);
                }));
    });
}
