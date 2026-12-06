// The system ICU break iterator supplies Unicode word and sentence boundaries, including dictionary
// lookup for scripts without word separators. ICU reports UTF-16 offsets. Nothing native is bundled.
using System.Runtime.InteropServices;

namespace Gpx.Platform.Linux.Accessibility;

internal sealed unsafe class AtspiSegmentation
{
    internal static readonly AtspiSegmentation? SystemIcu = Load();

    readonly delegate* unmanaged[Cdecl]<int, byte*, char*, int, int*, nint> _open;
    readonly delegate* unmanaged[Cdecl]<nint, int> _next;
    readonly delegate* unmanaged[Cdecl]<nint, int> _status;
    readonly delegate* unmanaged[Cdecl]<nint, void> _close;

    AtspiSegmentation(nint open, nint next, nint status, nint close)
    {
        _open = (delegate* unmanaged[Cdecl]<int, byte*, char*, int, int*, nint>)open;
        _next = (delegate* unmanaged[Cdecl]<nint, int>)next;
        _status = (delegate* unmanaged[Cdecl]<nint, int>)status;
        _close = (delegate* unmanaged[Cdecl]<nint, void>)close;
    }

    static AtspiSegmentation? Load()
    {
        if (OperatingSystem.IsMacOS() && NativeLibrary.TryLoad("/usr/lib/libicucore.A.dylib", out var apple))
            return Bind(apple, "");
        if (!OperatingSystem.IsLinux()) return null;

        // Distribution ICU releases export version-suffixed C symbols. Runtime-only installations
        // normally have a versioned SONAME but no unversioned development symlink.
        for (int version = 100; version >= 50; version--)
        {
            if (!NativeLibrary.TryLoad($"libicuuc.so.{version}", out var lib)) continue;
            if (Bind(lib, $"_{version}") is { } api) return api;
        }
        return NativeLibrary.TryLoad("libicuuc.so", out var unversioned) ? Bind(unversioned, "") : null;
    }

    static AtspiSegmentation? Bind(nint library, string suffix)
    {
        if (NativeLibrary.TryGetExport(library, "ubrk_open" + suffix, out var open) &&
            NativeLibrary.TryGetExport(library, "ubrk_next" + suffix, out var next) &&
            NativeLibrary.TryGetExport(library, "ubrk_getRuleStatus" + suffix, out var status) &&
            NativeLibrary.TryGetExport(library, "ubrk_close" + suffix, out var close))
            return new(open, next, status, close);
        NativeLibrary.Free(library);
        return null;
    }

    internal List<(int Start, int End)>? Segments(string text, bool words)
    {
        var segments = new List<(int, int)>();
        fixed (char* chars = text)
        {
            byte rootLocale = 0;
            int error = 0;
            nint iterator = _open(words ? 1 : 3, &rootLocale, chars, text.Length, &error);
            if (iterator == 0) return null;
            try
            {
                if (error > 0) return null;
                int start = 0, end;
                while ((end = _next(iterator)) >= 0)
                {
                    if (!words || _status(iterator) >= 100) segments.Add((start, end));
                    start = end;
                }
            }
            finally { _close(iterator); }
        }
        return segments;
    }
}
