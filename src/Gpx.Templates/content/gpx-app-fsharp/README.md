# GpxApp

A Gpx desktop app in F# for Windows, macOS and Linux, with headless UI tests.

| Path | Contents |
|---|---|
| `GpxApp/Program.fs` | Opens the window. `DesktopApp.Run` picks Win32, AppKit or Wayland/X11 for the OS it starts on. |
| `GpxApp/MainView.fs` | The view: state plus a `Render` method built from Kit components. |
| `GpxApp.Tests/MainViewTests.fs` | xUnit tests that click through the view on the headless platform. |

```sh
dotnet run --project GpxApp                     # open the window
dotnet watch --non-interactive --project GpxApp # open the window, rebuild and restart the app when you save
dotnet test                                     # run the UI tests, no display needed
dotnet publish GpxApp -r linux-x64              # one native executable: use win-x64, osx-arm64 or linux-x64
```

Hot reload does not support F#. When you save, `dotnet watch` closes the app, builds it and starts it again, so the app starts
from its first state. If the build fails, it waits for your next save. Without `--non-interactive` it asks before each restart.
Its advice to set `StartupHookSupport` does not turn hot reload on for F#.

Native AOT publishing needs the platform's native toolchain: the MSVC build tools on Windows, Xcode on macOS, and clang
and zlib on Linux. On Linux the window needs a Wayland or X11 session and `libxkbcommon`, `fontconfig` and `freetype`.

Native AOT does not support the reflection behind `printf`, `sprintf`, `failwithf` and `%A`. Use an interpolated string and put
only strings in its holes: `$"Clicked {string count} times"`, or `failwith $"Bad count: {string count}"` for an error.

Native Release publishes omit managed stack traces. For crash diagnostics, publish with
`-p:StackTraceSupport=true` and keep the matching symbol file.

Docs: https://github.com/jvz-devx/GPUI.NET/blob/main/docs/FSHARP.md
