# Gpx in a browser

Run `dotnet run --project web/Gpx.Web` and open `/index.html` at the local
URL for KitGallery. Try a desktop-sized window, open a dialog, press Escape,
sort the People grid and switch to dark mode. For the smaller Counter
example open `/index.html?example=Counter`. Click + or −, then try Up and
Down. Both views come from the desktop examples. The server only supplies files.

Run `scripts/check-web.sh` to build the Release site in
`artifacts/web/wwwroot`. No wasm-tools workload is needed. With Node,
Playwright and Chromium already installed, add `--browser`. Set `CHROMIUM`
to use a local browser executable. The smoke test reads only the static
output. It checks all three pages at 1.5 device pixels per CSS pixel.
It forces software by default. Set `GPX_WEBGPU=1` to require WebGPU or
`GPX_WEBGPU=swiftshader` for Chromium's software GPU in an isolated test.
The GPU test also destroys the device and checks that Counter keeps working.

## Decisions

* Keep the browser host outside the desktop solution. Use the pinned .NET 11
  WebAssembly SDK, browser-wasm, one UI thread and the interpreter. This
  avoids worker isolation headers and an AOT toolchain for the first visit.
  Budget 8 MiB transferred for the gallery on a cold load with Brotli. Measure
  the page, JS and runtime together. Reconsider AOT if profiling shows managed
  execution dominates interaction latency and the download still fits.
* One page owns one canvas. The browser owns the event loop. Start the Gpx
  app without blocking, schedule a frame only on demand and shut down on
  page exit. ResizeObserver and devicePixelRatio changes update logical size
  and scale together. Pointer coordinates stay in CSS pixels. Capture drags,
  map cursors to CSS and return unhandled keys to the browser.
* Prefer WebGPU. The host links Gpx.Renderer.Wgpu/Shaders/gpx.wgsl as a
  text asset. JS consumes Gpx's instance buffers, batches, atlas tiles and
  path coverage plan. Drawing to an offscreen GPU canvas and copying to the
  visible 2D canvas costs a blit but preserves focus, synchronous capture
  and input on device loss. Without an adapter, use the same
  SoftwarePresenterCore as Windows GDI and putImageData. This also handles
  frames too large for the GPU atlas. Use `?renderer=software` to compare.
  Software shadows and rounded edges are less accurate at fractional scales.
* Use Canvas 2D measureText and fillText for grapheme clusters. Keep UTF-16
  offsets for hit testing and cache coverage in Gpx's atlas at device scale.
  This gets system fonts without shipping another runtime or font files.
  It cannot match DirectWrite, CoreText or Linux HarfBuzz for joining across
  clusters, ligatures or bidi. If those become requirements, compare a
  bundled shaper, rasterizer and fonts against the byte budget. Record source,
  versions and redistribution terms before importing any.

## Editing

Open `/index.html?example=Text` for a Kit text area, preview checkbox and
clear button. Type and paste, compose with an IME, then undo. Use a short
window and scroll outside the field to move the form. The browser check
uses Chromium's IME protocol and synthetic clipboard events. Test a real
keyboard and clipboard by hand before claiming support on another browser.

The focused field owns a transparent textarea at the caret. Only the current
edit passes through it. The bridge never copies the document into the DOM,
so mobile autocorrect has no surrounding text. Composition updates mark a
range and the final commit replaces it. Clipboard events supply plain text
to synchronous Gpx actions. Programmatic reads outside an event require
the asynchronous API and browser permission. Wheel units can be pixels,
lines or pages. Ctrl-wheel stays with the browser for zoom.

## Limits

The DOM mirrors Gpx node IDs, roles, labels, bounds and common states.
The canvas receives pointer input. DOM activation routes back to Gpx. The
focused editor uses the textarea instead of a duplicate textbox. This is
partial accessibility support. Screen reader navigation, live announcements
and virtualized grid metadata need more work.

The KitGallery theme transition uses CPU surface uploads. Workbench starts a
background surface producer at launch and expects native GPU targets, so it
doesn't run on this single-threaded host.

Behavior reference: [Zed gpui_web at the Gpx reference revision](https://github.com/zed-industries/zed/tree/7c643f4538453dab53a963456a0eed06f12fc8c2/crates/gpui_web/src).
Its one-window model fits the gallery. Gpx uses its own CPU fallback instead
of a second GPU API. No upstream source or font assets are included.
