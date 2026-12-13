# Gpx Preview for VS Code

Click **Preview** above a C# `[Preview]` method to open it in a native Gpx window.
The extension runs `gx preview` as a VS Code task. Move the window beside the editor.
The task terminal shows build errors and reload messages.

## Build and install locally

Use VS Code 1.90 or later, Node 22 or later with npm, and the .NET SDK pinned in
`global.json` (11.0.100). On macOS use Apple silicon, macOS 14 or newer and Xcode
with the command-line tools selected and the Metal Toolchain installed. The built-in
Metal renderer works without wgpu. Run from the checkout root:

```sh
dotnet --version
node --version
npm --version
npm --prefix editors/vscode run check
code --install-extension editors/vscode/gpx-preview.vsix --force
code . examples/KitGallery/GalleryView.cs
```

The check runs the provider tests and packages a local VSIX using a pinned version of
`@vscode/vsce` via npm. First use needs network access to npm and NuGet. No marketplace
account is needed. The extension has no runtime npm dependencies. For offline unit
tests run `npm --prefix editors/vscode test`. These checks are separate from the .NET gate.

If `code` isn't on PATH, use **Extensions > … > Install from VSIX…** and select
`editors/vscode/gpx-preview.vsix`. Open the checkout folder and reload the VS Code window
after replacing an installed version. Make sure VS Code can find the SDK. On macOS the
wrapper also recognizes the SDK installed by `./gx bootstrap --no-run --no-wgpu`.

## Try both samples

1. Open a trusted checkout. In `examples/KitGallery/GalleryView.cs`, look for **Preview**
   above `Buttons` and `BusyButtons`. If CodeLens is off, place the cursor inside a method
   and run **Gpx: Preview** from the Command Palette.
2. Click the second lens. After the first build, **Busy** should be selected with a dark
   360 × 200 panel. The window shows a disabled **Publishing...** button.
3. Change the string `"Publishing..."` to `"Uploading..."` and save. The text should change
   without reopening the window.
4. Change `Kit.Button("Uploading...")` to `Kit.Missing("Uploading...")` and save.
   An error should appear above the last good sample. Undo that edit and save to clear it.
5. Click the appearance and dimensions buttons to change theme and size. Pick **Buttons**
   to see the light card. Close the window or terminate the task to stop watching.
   Restore the original string when done.

For apps outside this checkout, set `gpxPreview.checkout` to its absolute path.
For linked sources or directories with several projects set `gpxPreview.project` to
the app's `.csproj` path, absolute or relative to the workspace folder.
Use one preview window per project and switch samples in its picker. Only preview code
you trust: the host executes the sample and builds its project references.

The lens scans C# source for standalone `[Preview]`, `[Gpx.Preview]` or `[PreviewAttribute]`
attributes. It doesn't resolve aliases, preprocessor conditions or symbols. The compiled
project determines which samples exist. If the task fails, try
`./gx preview examples/KitGallery/GalleryView.cs` in the same checkout, or
`gx.cmd preview examples\KitGallery\GalleryView.cs` on Windows.
