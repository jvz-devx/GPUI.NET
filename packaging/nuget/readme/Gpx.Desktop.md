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

**Status:** pre-1.0. Versions ending in `-local` are local test builds that were never published; `-preview.N` and `-rc.N` versions are public prereleases. The API can change between 0.x releases (`docs/VERSIONING.md` in the source tree).

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.
