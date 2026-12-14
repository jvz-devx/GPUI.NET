# Gpx.Desktop

One package reference for a Gpx desktop app that runs on Windows, macOS and Linux. It brings `Gpx.Platform.Windows` (Win32,
DirectWrite), `Gpx.Platform.Mac` (AppKit, CoreText, Metal; Apple silicon), `Gpx.Platform.Linux` (Wayland and X11) and
`Gpx.Renderer.Wgpu`, and `DesktopApp` picks the backend for the OS the app starts on.

```csharp
using Gpx;
using Gpx.Desktop;

[STAThread] // Windows: OLE drag and drop needs a single-threaded UI thread
static void Main() => DesktopApp.Run(app =>
{
    app.OpenWindow(new WindowOptions { Title = "Hello" }, (_, cx) => cx.New(() => new MainView()));
    app.Activate(true);
});
```

`dotnet run` works on all three systems from one project. `dotnet publish -r win-x64|osx-arm64|linux-x64 -p:PublishAot=true`
gives one native executable with only that system's backend and native files. `dotnet new gpx-app` (package `Gpx.Templates`)
creates such an app with UI tests.

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net10.0` (compatible with .NET 10 and .NET 11+). Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.
