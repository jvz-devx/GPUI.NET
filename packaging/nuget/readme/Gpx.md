# Gpx

Core of GPUI.NET, an unofficial C# port of the GPUI UI framework: entities and views, the element tree (`Ui.Div()` and friends), Taffy-style layout, styling, the window frame loop, actions/key bindings, focus and input dispatch, and the scene that renderers draw. It has no platform code; add a platform package to open windows.

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net10.0` (compatible with .NET 10 and .NET 11+). Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

## Use

```sh
dotnet add package Gpx.Platform.Mac --prerelease      # brings Gpx
dotnet add package Gpx.Renderer.Wgpu --prerelease     # optional wgpu renderer
dotnet add package Gpx.Kit --prerelease               # optional component kit
```

```csharp
using Gpx;
using Gpx.Platform.Mac;

Application.New(new MacPlatform()).Run(cx =>
{
    cx.OpenWindow(new WindowOptions { Title = "Hello", Bounds = new Bounds(200, 200, 400, 240) },
        (window, cx) => cx.New<Hello>(_ => new Hello()));
    cx.Activate(true);
});

sealed class Hello : IRender<Hello>
{
    public IIntoElement Render(Window window, Context<Hello> cx) =>
        Ui.Div().SizeFull().Flex().ItemsCenter().JustifyCenter().Child("Hello from Gpx");
}
```
