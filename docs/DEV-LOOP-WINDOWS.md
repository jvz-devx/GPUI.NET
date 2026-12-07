# Windows developer loop

From the repository root in an x64 Windows checkout, run:

```powershell
.\gx.cmd bootstrap
.\gx.cmd doctor
.\gx.cmd build
.\gx.cmd test
```

`gx.cmd` starts PowerShell with `-ExecutionPolicy Bypass` for that process only. You can also run `.\gx.ps1` directly when the active policy permits local scripts. Both run the file-based .NET app in `scripts/gx.cs`.

The checkout volume needs 30 GiB free by default. On a smaller test VM, set `$env:GPX_MIN_FREE_GIB = '10'` before running the commands. The minimum is 10 GiB. Smaller values and non-integers produce an error.

`bootstrap` looks for the exact SDK in `global.json`, first under `.tools` and then on PATH. If both are missing, it downloads the Microsoft win-x64 SDK ZIP, verifies its SHA-512 and extracts it under `.tools`. It also fetches the repository's pinned wgpu-native Windows release, verifies its SHA-256, restores KitGalleryWin and builds it. This command ends after the build. Use `bootstrap --no-wgpu` to skip fetching the renderer. The launcher keeps NuGet and CLI caches under `.cache`. With the pinned SDK on PATH and the renderer already staged, you can start at `doctor`. Offline builds and tests also need their NuGet packages in the cache or a local feed.

`doctor` reports the SDK, checkout disk space, renderer request, wgpu DLL and Windows SDK x64 import libraries. The MSVC line shows whether a Visual Studio developer shell is selected. A successful Native AOT publish on Windows checks that the compiler, linker and SDK work together.

`build` builds the portable and Windows desktop test projects, WorkbenchWin and KitGalleryWin for the host RID. The Render suite uses AppKit and runs on macOS. Add `--no-incremental` for a rebuild.

`test` runs the portable and desktop groups. `test --list-suites` lists their suites. Use `--group portable` for headless checks or `--group soak` for the reliability suite. The driver builds each suite and writes one JSON file per suite and a summary under `results/tests/<stamp>/`. It exits nonzero on a build error, crash, timeout or failing assertion. Use an empty results directory to keep the reports for a particular run:

```powershell
.\gx.cmd test --suite Gpx.Core.Tests --list --results results\core-list
.\gx.cmd test --suite Gpx.Core.Tests --only path\to\allowlist.txt --results results\core-run
```

The list file contains the runner's exact test names and its closing summary. An allowlist contains only the chosen names, one per line. Each file applies to one suite. The runner rejects missing or duplicate names. A full desktop suite can open windows and exercise input. Use an approved exact allowlist on a shared desktop.

## Run KitGallery

Start the GUI with the same SDK used by bootstrap. If bootstrap installed the SDK under `.tools`, use that executable:

```powershell
$dotnet = '.\.tools\dotnet-sdk-11.0.100\dotnet.exe'
& $dotnet run --project examples/KitGalleryWin
& $dotnet watch --project examples/KitGalleryWin
```

The Windows gallery uses wgpu with DX12 when available. `GPX_RENDERER=software` selects the Windows software renderer. The self-test clicks the gallery through Win32 window messages, types into the palette, walks the window's UI Automation tree and writes renderer readbacks to its output directory. Set `GPX_PASTEBOARD_NAME` for the process-private clipboard check. KitGalleryLinux selects its Wayland or X11 window driver through `GPX_LINUX_BACKEND` (`auto`, `wayland` or `x11`). Its self-test sends synthetic input to the window's Gpx callback and checks the Gpx accessibility tree. It skips clipboard copy on the desktop.

Both launchers support `--list`, `--only FILE`, `--out DIR` and `--results FILE`. Each registers one gallery scenario because its steps share the same running window. The scenario ids are `KitGalleryWin/self-test` and `KitGalleryLinux/self-test`. The detailed checks, actual renderer, skipped checks and PNG names appear in `DIR/selftest.json`.

## Run the same command implementation on macOS

With the repository SDK available, run `dotnet run --file scripts/gx.cs -- doctor`. Substitute `bootstrap`, `build` or `test` for the other commands. In a coordinated checkout use the repository lock, for example:

```sh
GPX_AGENT=local GPX_NO_ACTIVATE=1 scripts/locked.sh dotnet run --file scripts/gx.cs -- doctor
```

On macOS this entry builds the Mac KitGallery during bootstrap and the full solution during build. The existing `./gx` entry also provides macOS app packaging, smoke checks and benchmarks.
