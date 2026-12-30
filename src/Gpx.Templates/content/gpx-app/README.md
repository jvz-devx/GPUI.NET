# GpxApp

A Gpx desktop app for Windows, macOS and Linux, with headless UI tests.

| Path | Contents |
|---|---|
| `GpxApp/Program.cs` | Opens the window. `DesktopApp.Run` picks Win32, AppKit or Wayland/X11 for the OS it starts on. |
| `GpxApp/MainView.cs` | The view: state plus a `Render` method built from Kit components. |
| `GpxApp.Tests/MainViewTests.cs` | xUnit tests that click through the view on the headless platform. |

```sh
dotnet run --project GpxApp        # open the window
dotnet watch --project GpxApp      # open the window and hot reload when you save
dotnet test                        # run the UI tests, no display needed
dotnet publish GpxApp -r linux-x64 # one native executable: use win-x64, osx-arm64 or linux-x64
```

Native AOT publishing needs the platform's native toolchain: the MSVC build tools on Windows, Xcode on macOS, and clang
and zlib on Linux. On Linux the window needs a Wayland or X11 session and `libxkbcommon`, `fontconfig` and `freetype`.

Native Release publishes omit managed stack traces. For crash diagnostics, publish with
`-p:StackTraceSupport=true` and keep the matching symbol file.

Docs: https://github.com/jvz-devx/GPUI.NET/blob/main/docs/GETTING-STARTED.md
