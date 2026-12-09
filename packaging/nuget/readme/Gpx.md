# Gpx

Core of GPUI.NET, an unofficial C# port of the GPUI UI framework: entities and views, the element tree (`Ui.Div()` and friends), Taffy-style layout, styling, the window frame loop, actions/key bindings, focus and input dispatch, and the scene that renderers draw. It has no platform code; add a platform package to open windows.

**Status:** local prerelease (`-local` version) built from the GPUI.NET source tree. It is not published and not a 1.0. No licence has been chosen for GPUI.NET yet, so this package carries no licence grant.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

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
