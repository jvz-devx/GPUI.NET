// Optional HarfBuzz binding (agent L). Loaded at runtime when available: GPX_HARFBUZZ_LIB=<path to libharfbuzz.so.0>, else the
// soname "libharfbuzz.so.0" from the normal library search path. When neither loads, LinuxTextSystem keeps its simple shaping.
// Function pointers come from NativeLibrary.GetExport (AOT-safe, no marshalling). Only the stable hb_* C API is used; faces are
// created from the font file (hb_blob_create_from_file), so no FreeType objects are shared with HarfBuzz's own FreeType copy.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Linux.Text;

[SupportedOSPlatform("linux")]
internal static unsafe class HarfBuzz
{
    [StructLayout(LayoutKind.Sequential)] public struct GlyphInfo { public uint Codepoint, Mask, Cluster, Var1, Var2; }
    [StructLayout(LayoutKind.Sequential)] public struct GlyphPosition { public int XAdvance, YAdvance, XOffset, YOffset, Var; }
    public const int HB_DIRECTION_LTR = 4, HB_DIRECTION_RTL = 5;

    static bool s_tried;
    static nint s_lib;
    public static string? LoadedFrom { get; private set; }
    public static string? Version { get; private set; }
    public static string? LoadError { get; private set; }

    public static delegate* unmanaged<byte*, nint> blob_create_from_file;
    public static delegate* unmanaged<nint, void> blob_destroy;
    public static delegate* unmanaged<nint, uint, nint> face_create;
    public static delegate* unmanaged<nint, void> face_destroy;
    public static delegate* unmanaged<nint, uint> face_get_upem;
    public static delegate* unmanaged<nint, uint> face_get_glyph_count;
    public static delegate* unmanaged<nint, nint> font_create;
    public static delegate* unmanaged<nint, void> font_destroy;
    public static delegate* unmanaged<nint, int, int, void> font_set_scale;
    public static delegate* unmanaged<nint> buffer_create;
    public static delegate* unmanaged<nint, void> buffer_destroy;
    public static delegate* unmanaged<nint, void> buffer_clear_contents;
    public static delegate* unmanaged<nint, ushort*, int, uint, int, void> buffer_add_utf16;
    public static delegate* unmanaged<nint, void> buffer_guess_segment_properties;
    public static delegate* unmanaged<nint, int> buffer_get_direction;
    public static delegate* unmanaged<nint, int, void> buffer_set_direction;
    public static delegate* unmanaged<nint, nint, void*, uint, void> shape;
    public static delegate* unmanaged<nint, uint*, GlyphInfo*> buffer_get_glyph_infos;
    public static delegate* unmanaged<nint, uint*, GlyphPosition*> buffer_get_glyph_positions;
    public static delegate* unmanaged<byte*> version_string;

    /// <summary>True when libharfbuzz was loaded and every needed symbol resolved.</summary>
    public static bool Available
    {
        get
        {
            if (s_tried) return s_lib != 0;
            s_tried = true;
            var env = Environment.GetEnvironmentVariable("GPX_HARFBUZZ_LIB");
            foreach (var candidate in string.IsNullOrEmpty(env) ? new[] { "libharfbuzz.so.0" } : new[] { env, "libharfbuzz.so.0" })
            {
                if (NativeLibrary.TryLoad(candidate, out s_lib)) { LoadedFrom = candidate; break; }
            }
            if (s_lib == 0) { LoadError = "libharfbuzz.so.0 not found" + (string.IsNullOrEmpty(env) ? "" : $" (GPX_HARFBUZZ_LIB={env} did not load)"); return false; }
            try
            {
                blob_create_from_file = (delegate* unmanaged<byte*, nint>)Sym("hb_blob_create_from_file");
                blob_destroy = (delegate* unmanaged<nint, void>)Sym("hb_blob_destroy");
                face_create = (delegate* unmanaged<nint, uint, nint>)Sym("hb_face_create");
                face_destroy = (delegate* unmanaged<nint, void>)Sym("hb_face_destroy");
                face_get_upem = (delegate* unmanaged<nint, uint>)Sym("hb_face_get_upem");
                face_get_glyph_count = (delegate* unmanaged<nint, uint>)Sym("hb_face_get_glyph_count");
                font_create = (delegate* unmanaged<nint, nint>)Sym("hb_font_create");
                font_destroy = (delegate* unmanaged<nint, void>)Sym("hb_font_destroy");
                font_set_scale = (delegate* unmanaged<nint, int, int, void>)Sym("hb_font_set_scale");
                buffer_create = (delegate* unmanaged<nint>)Sym("hb_buffer_create");
                buffer_destroy = (delegate* unmanaged<nint, void>)Sym("hb_buffer_destroy");
                buffer_clear_contents = (delegate* unmanaged<nint, void>)Sym("hb_buffer_clear_contents");
                buffer_add_utf16 = (delegate* unmanaged<nint, ushort*, int, uint, int, void>)Sym("hb_buffer_add_utf16");
                buffer_guess_segment_properties = (delegate* unmanaged<nint, void>)Sym("hb_buffer_guess_segment_properties");
                buffer_get_direction = (delegate* unmanaged<nint, int>)Sym("hb_buffer_get_direction");
                buffer_set_direction = (delegate* unmanaged<nint, int, void>)Sym("hb_buffer_set_direction");
                shape = (delegate* unmanaged<nint, nint, void*, uint, void>)Sym("hb_shape");
                buffer_get_glyph_infos = (delegate* unmanaged<nint, uint*, GlyphInfo*>)Sym("hb_buffer_get_glyph_infos");
                buffer_get_glyph_positions = (delegate* unmanaged<nint, uint*, GlyphPosition*>)Sym("hb_buffer_get_glyph_positions");
                version_string = (delegate* unmanaged<byte*>)Sym("hb_version_string");
                Version = Interop.Utf8Z.Read(version_string());
                return true;
            }
            catch (EntryPointNotFoundException e) { LoadError = e.Message; NativeLibrary.Free(s_lib); s_lib = 0; return false; }
        }
    }

    static nint Sym(string name) => NativeLibrary.GetExport(s_lib, name);
}
