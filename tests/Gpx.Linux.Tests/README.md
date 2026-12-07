# Linux test prerequisites

For native text coverage, put `libfontconfig.so.1` and `libfreetype.so.6` on the library search path. Install DejaVu Sans (regular, bold, and oblique), DejaVu Sans Mono, Noto CJK, and Noto Color Emoji, and make them visible to fontconfig. For HarfBuzz shaping coverage, also provide `libharfbuzz.so.0` and a font that forms `fi`, `fl`, or `ffi` ligatures (for example, DejaVu Serif).

The FriBidi oracle uses `libfribidi.so.0` from the library search path. Set `GPX_FRIBIDI_LIB` only to select a different library. The HarfBuzz-specific tests and the FriBidi oracle report skips if their respective libraries are unavailable.

Live AT-SPI, power-profiles-daemon, and IBus tests report skips when their services are absent. They probe those prerequisites only when selected.

To check prerequisite handling without desktop services, build `Gpx.Linux.Tests.csproj` and `BusFixture/BusFixture.csproj`, then run `python3 check-optional-dependencies.py <Gpx.Linux.Tests executable> <BusFixture executable>` in the Linux dev shell. The probe uses `strace`, the text libraries above, and private `dbus-daemon` instances with no service activation.
