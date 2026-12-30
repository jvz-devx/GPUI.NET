# Gpx.Templates

`dotnet new` templates for Gpx.

```sh
dotnet new install Gpx.Templates@0.1.0-preview.4
dotnet new gpx-app -n HelloGpx
cd HelloGpx
dotnet test                       # headless UI tests, no display needed
dotnet run --project HelloGpx     # the window, on Windows, macOS or Linux
```

For an app in F#, add `-lang "F#"`: `dotnet new gpx-app -lang "F#" -n HelloGpx`. The F# template needs
`0.1.0-preview.4` or later. C# is the default.

For stable releases omit the version suffix (`dotnet new install Gpx.Templates`). For prereleases before 1.0, specify the version as above.

`gpx-app` creates a solution with two projects: the app (one project for all three systems, through `Gpx.Desktop`, with
`Gpx.Kit` components) and an xUnit project that clicks through the app's view with `Gpx.Testing` on the headless platform.
The template references the Gpx packages at this package's version; `--gpx-version` picks another. `--feed DIR` writes a
`nuget.config` that restores Gpx packages from a folder of `.nupkg` files.

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.
