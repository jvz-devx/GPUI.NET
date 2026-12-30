# Create and ship the app

Use .NET 10 or 11. For an existing solution, keep its feed and package versions. To start from a local feed, use the
actual template package filename and absolute folder path. On Windows substitute a Windows path.

```sh
dotnet new install /path/to/feed/Gpx.Templates.0.1.0-preview.3.nupkg
dotnet new gpx-app -n Ledger --feed /path/to/feed
cd Ledger
dotnet build -warnaserror
dotnet test
dotnet run --project Ledger
```

For a version available on NuGet, install `Gpx.Templates::<version>` and omit `--feed`. The template pins matching
packages. `Gpx.Desktop` brings the platforms and wgpu. Keep the launcher's `[STAThread]` for Windows drag and drop.
`DesktopApp.Run` picks the platform. Create the root entity inside `OpenWindow` and activate the app. A Linux
window needs Wayland or X11, xkbcommon, fontconfig and FreeType. Headless UI tests need no display.

The template sets `PublishAot`. Publish on the target OS:

```sh
dotnet publish Ledger -c Release -r linux-x64
```

Use `linux-x64` with clang and zlib headers, `win-x64` with the Visual Studio C++ desktop tools, or `osx-arm64`
with Xcode command-line tools. Address trim and AOT warnings before shipping. Test the executable in
`Ledger/bin/Release/net10.0/<rid>/publish/` with the template's `--smoke` argument on a desktop. It draws three
frames and exits. Keep the wgpu library beside the executable on Linux and Windows. Windows wgpu also needs the
Visual C++ 2015-2022 runtime. macOS links the native libraries into the executable.
