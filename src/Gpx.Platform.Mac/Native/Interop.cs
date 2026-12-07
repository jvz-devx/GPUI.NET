// P/Invoke surface of native/include/gpx_native.h (agent A). Blittable only; DisableRuntimeMarshalling is on for this
// assembly, so every call is a direct call (Native AOT: DirectPInvoke against libgpx_native.a).
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: DisableRuntimeMarshalling]

namespace Gpx.Platform.Mac.Native;

[StructLayout(LayoutKind.Sequential)] internal struct GpxRect { public float X, Y, W, H; }
[StructLayout(LayoutKind.Sequential)] internal struct GpxIntRect { public int X, Y, W, H; }
[StructLayout(LayoutKind.Sequential)] internal struct GpxWindowState
{ public GpxRect Content, Frame; public uint DisplayId; public int Fullscreen, Minimized, Zoomed, Visible, CanFullscreen; }
[StructLayout(LayoutKind.Sequential)] internal struct GpxDisplay
{ public uint Id; public int IsPrimary; public GpxRect Bounds, VisibleBounds; public float Scale, RefreshHz; }
[StructLayout(LayoutKind.Sequential)] internal struct GpxRange { public int Start, End; public GpxRange(int s, int e) { Start = s; End = e; } }

internal static class Ev
{
    public const int KeyDown = 1, KeyUp = 2, FlagsChanged = 3, MouseDown = 4, MouseUp = 5, MouseMove = 6, MouseExit = 7, Scroll = 8, Pressure = 9, Magnify = 10, FileDrop = 11;
    public const uint Ctrl = 1, Alt = 2, Shift = 4, Cmd = 8, Fn = 16, Caps = 32;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct GpxEvent
{
    public int Type;
    public uint Modifiers;
    public float X, Y;
    public int Button;
    public int ClickCount;
    public int FirstMouse;
    public float Dx, Dy;
    public int Precise;
    public int Phase;
    public ushort KeyCode;
    public ushort IsRepeat;
    public int CharsLen;
    public int CharsUnmodLen;
    public fixed ushort Chars[16];
    public fixed ushort CharsUnmod[16];
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct GpxCallbacks
{
    public delegate* unmanaged<void> AppDidFinishLaunching;
    public delegate* unmanaged<void> AppWillTerminate;
    public delegate* unmanaged<void> AppReopen;
    public delegate* unmanaged<int, void> AppMenuAction;
    public delegate* unmanaged<nint, void> Dispatch;
    public delegate* unmanaged<nint, GpxEvent*, int> WinEvent;
    public delegate* unmanaged<nint, int, void> WinFrame;
    public delegate* unmanaged<nint, float, float, float, void> WinResize;
    public delegate* unmanaged<nint, int, void> WinActive;
    public delegate* unmanaged<nint, int> WinShouldClose;
    public delegate* unmanaged<nint, void> WinClosed;
    public delegate* unmanaged<nint, int> ImeAccepts;
    public delegate* unmanaged<nint, GpxRange*, int*, int> ImeSelectedRange;
    public delegate* unmanaged<nint, GpxRange*, int> ImeMarkedRange;
    public delegate* unmanaged<nint, GpxRange, GpxRange*, ushort**, int*, int> ImeTextForRange;
    public delegate* unmanaged<nint, int, GpxRange, ushort*, int, void> ImeReplace;
    public delegate* unmanaged<nint, int, GpxRange, ushort*, int, int, GpxRange, void> ImeReplaceAndMark;
    public delegate* unmanaged<nint, void> ImeUnmark;
    public delegate* unmanaged<nint, GpxRange, GpxRect*, int> ImeBoundsForRange;
    public delegate* unmanaged<nint, float, float, int> ImeCharIndexForPoint;
    public delegate* unmanaged<int, void> AppEvent;
    public delegate* unmanaged<nint, ushort*, int, int, void> PromptDone;
    public delegate* unmanaged<nint, void> AxActivate;
    public delegate* unmanaged<nint, ushort*, int, int, int> AxAction;
    public delegate* unmanaged<int, int> MenuValidate;
    public delegate* unmanaged<nint, void> WinMoved;
    public delegate* unmanaged<nint, int, void> AlertDone;
    public delegate* unmanaged<nint, int, void> WinVisibility;   // M2 (lead)
    public delegate* unmanaged<nint, int, void> WinTabAction;    // lane M: GPX_TAB_* (= SystemWindowTabAction)
}

/// <summary>gpx_native.h GpxAxNode (168 bytes): one accessibility node; strings index one shared UTF-16 buffer.</summary>
[StructLayout(LayoutKind.Sequential)]
unsafe struct GpxAxNode
{
    public int Parent, Flags, SecureLength, Pad1;   // SecureLength: with Secure, the hidden value's length (no value is sent)
    public float X, Y, W, H;
    public double Value, Min, Max;
    public fixed int StrOff[StrCount];
    public fixed int StrLen[StrCount];
    public int Level, PosInSet, SetSize, RowIndex, ColIndex, RowCount, ColCount, CmdMods;   // -1 = not set

    public const int StrCount = 10;
    public const int Disabled = 1 << 0, HasSelected = 1 << 1, Selected = 1 << 2, HasExpanded = 1 << 3, Expanded = 1 << 4,
        Numeric = 1 << 5, HasMin = 1 << 6, HasMax = 1 << 7, Secure = 1 << 8,
        ActPress = 1 << 16, ActFocus = 1 << 17, ActIncrement = 1 << 18, ActDecrement = 1 << 19,
        ActExpand = 1 << 20, ActCollapse = 1 << 21, ActShowMenu = 1 << 22;
}
[StructLayout(LayoutKind.Sequential)] internal struct GpxPathPrompt { public int Files, Directories, Multiple, Save; }

[StructLayout(LayoutKind.Sequential)]
internal struct GpxBatch { public int Kind, Start, Count; public uint TexIndex, TexKind; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct GpxFrame
{
    public int Width, Height;
    public float ClearR, ClearG, ClearB, ClearA;
    public void* Shadows; public int ShadowCount;
    public void* Quads; public int QuadCount;
    public void* Underlines; public int UnderlineCount;
    public void* Monos; public int MonoCount;
    public void* Polys; public int PolyCount;
    public GpxBatch* Batches; public int BatchCount;
    public void* Surfaces; public int SurfaceCount;
    public nint SurfaceHost;
    public void* Paths; public int PathCount;                 // Gpx.PathPrimitive (96 bytes)
    public void* PathVertices; public int PathVertexCount;    // Gpx.PathVertex (16 bytes)
    public void* InsetShadows; public int InsetShadowCount;   // Gpx.InsetShadow (104 bytes)
}

/// <summary>GPU/CPU timing of a rendered frame (from MTLCommandBuffer GPUStartTime/GPUEndTime).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct FrameStats
{
    /// <summary>Host-time seconds when the GPU started/finished the last completed command buffer.</summary>
    public double GpuStart, GpuEnd;
    /// <summary>CPU milliseconds spent encoding the last frame (native side).</summary>
    public double CpuEncodeMs;
    /// <summary>Frames presented so far.</summary>
    public ulong FramesPresented;
    /// <summary>Display-link frame requests delivered so far.</summary>
    public ulong FramesRequested;
    /// <summary>Drawable width in device px.</summary>
    public int DrawableWidth;
    /// <summary>Drawable height in device px.</summary>
    public int DrawableHeight;
    /// <summary>GPU time of the last completed frame in milliseconds.</summary>
    public readonly double GpuMs => (GpuEnd - GpuStart) * 1000.0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpxWindowOptions
{
    public float X, Y, W, H; public int HasBounds;
    public float MinW, MinH;
    public int Focus, Show, Resizable, Movable, Kind;
    public float BgR, BgG, BgB, BgA;
    public int Renderer;
    public int Background;
    public int Appearance, TitlebarTransparent, HasTraffic;
    public float TrafficX, TrafficY;
    public int UseP3;   // M2 (lead)
    public int AppOwnsTitlebarDrag;   // M5
    public nint SheetParent;          // M5: gpx window standing in for NSApp.mainWindow (Dialog kind), 0 = NSApp.mainWindow
}

/// <summary>An AppKit rect (screen coordinates, bottom-left origin of the primary display). Lane M5.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpxNSRect { public double X, Y, W, H; public GpxNSRect(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; } }

[StructLayout(LayoutKind.Sequential)]
internal struct GpxWindowInfo
{
    public float Width, Height, Scale, MouseX, MouseY;
    public uint Modifiers;
    public int Active, Visible;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpxFontMetrics
{
    public float UnitsPerEm, Ascent, Descent, LineGap, UnderlinePosition, UnderlineThickness, CapHeight, XHeight;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpxGlyphParams { public int Font; public uint Glyph; public float Size, Scale; public int SubX, SubY, Emoji; }

[StructLayout(LayoutKind.Sequential)] internal struct GpxLineGlyph { public uint Glyph; public float X, Y; public int Index, IsEmoji; }
[StructLayout(LayoutKind.Sequential)] internal struct GpxLineRun { public int Font, GlyphStart, GlyphCount; }
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct GpxLine
{
    public float Width, Ascent, Descent;
    public int RunCount, GlyphCount;
    public GpxLineRun* Runs; public GpxLineGlyph* Glyphs;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpxDebugCounters
{
    public long WindowsLive, ViewsLive, MetalLayersLive, GpuContextsLive, TextSystemsLive, AtlasTexturesLive, FontsCached;
    public long WindowsCreated, WindowsDestroyed;
    public long KeyDown, KeyUp, FlagsChanged, MouseDown, MouseUp, MouseMoved, MouseDragged, MouseExited, ScrollWheel;
    public long PerformKeyEquivalent, InterpretKeyEvents, InsertText, SetMarkedText, UnmarkText;
    public long SyntheticPosted, FramesPresented, DisplayLinkCallbacks;
    public long SurfacesLive, SurfaceUploads, SurfaceSpritesDrawn, SurfaceSpritesSkipped;
    public long NativeTargetsCreated, NativePresents;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct GpxSystemInfo
{
    public int AbiVersion, HasMetal, ShadersFromSource, GpuFamilyApple, GpuFamilyMac;
    public int OsMajor, OsMinor, OsPatch;
    public ulong RecommendedMaxWorkingSet, MetalDeviceRegistryId;
    public int LowPower, UnifiedMemory;
    public int DisplayCount;
    public fixed float DisplayScale[8];
    public fixed float DisplayRefreshHz[8];
    public fixed float DisplayW[8];
    public fixed float DisplayH[8];
    public int DeviceNameLen;
    public fixed ushort DeviceName[128];
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpxFrameTiming { public ulong N; public double CpuMs, GpuMs; public ulong CommitNs, PresentedNs; public int Capture, Pad; }

internal static unsafe partial class N
{
    [LibraryImport(Lib)] public static partial void gpx_debug_counters(GpxDebugCounters* c);
    [LibraryImport(Lib)] public static partial void gpx_system_info(nint gpu, GpxSystemInfo* info);
    [LibraryImport(Lib)] public static partial int gpx_window_drain_timings(nint w, GpxFrameTiming* outT, int cap);

    const string Lib = "gpx_native";
    public const int AbiVersion = 2;

    [LibraryImport(Lib)] public static partial int gpx_abi_version();
    // M2 window chrome (lead)
    [LibraryImport(Lib)] public static partial int gpx_window_get_title(nint w, char* outS, int cap);
    [LibraryImport(Lib)] public static partial void gpx_window_set_document_path(nint w, char* path, int len);
    [LibraryImport(Lib)] public static partial int gpx_window_get_document_path(nint w, char* outS, int cap);
    [LibraryImport(Lib)] public static partial int gpx_titlebar_double_click_action(char* outS, int cap);
    [LibraryImport(Lib)] public static partial void gpx_window_set_traffic_light_position(nint w, float x, float y);
    [LibraryImport(Lib)] public static partial void gpx_window_set_native_titlebar_visible(nint w, int visible);
    [LibraryImport(Lib)] public static partial int gpx_window_titlebar_container_hidden(nint w);
    [LibraryImport(Lib)] public static partial int gpx_window_tabbed_windows(nint w, nint* ctxOut, int cap);
    [LibraryImport(Lib)] public static partial int gpx_window_tab_bar_visible(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_merge_all_windows(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_move_tab_to_new_window(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_toggle_tab_overview(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_request_attention(nint w);
    [LibraryImport(Lib)] public static partial int gpx_window_visibility(nint w);
    [LibraryImport(Lib)] public static partial int gpx_window_native_state(nint w, byte* outB, int cap);
    [LibraryImport(Lib)] public static partial int gpx_window_restore_native_state(nint w, byte* data, int len);
    [LibraryImport(Lib)] public static partial void gpx_set_callbacks(GpxCallbacks* cb);
    [LibraryImport(Lib)] public static partial void gpx_free(void* p);

    [LibraryImport(Lib)] public static partial void gpx_app_init(int policy);
    [LibraryImport(Lib)] public static partial void gpx_app_run();
    [LibraryImport(Lib)] public static partial void gpx_app_quit();
    [LibraryImport(Lib)] public static partial void gpx_app_activate(int ignoring);
    [LibraryImport(Lib)] public static partial void gpx_app_hide();
    [LibraryImport(Lib)] public static partial int gpx_app_pump(double seconds);
    [LibraryImport(Lib)] public static partial int gpx_is_main_thread();
    [LibraryImport(Lib)] public static partial void gpx_dispatch_main(nint ctx);
    [LibraryImport(Lib)] public static partial void gpx_dispatch_after(double seconds, nint ctx);

    [LibraryImport(Lib)] public static partial void gpx_menu_begin();
    [LibraryImport(Lib)] public static partial void gpx_menu_add_menu(char* title, int len);
    [LibraryImport(Lib)] public static partial void gpx_menu_add_item(char* title, int len, char* key, int keyLen, uint keymods, int tag, int osAction);
    [LibraryImport(Lib)] public static partial void gpx_menu_add_separator();
    [LibraryImport(Lib)] public static partial void gpx_menu_end();

    [LibraryImport(Lib)] public static partial void gpx_clipboard_use_named(char* name, int len);
    [LibraryImport(Lib)] public static partial int gpx_clipboard_read(ushort** text, int* len);
    [LibraryImport(Lib)] public static partial void gpx_clipboard_write(char* text, int len);
    [LibraryImport(Lib)] public static partial void gpx_clipboard_release();
    // lane M2 (SS6 pasteboard items, power/thermal state)
    [LibraryImport(Lib)] public static partial void gpx_find_pasteboard_use_named(char* name, int len);
    [LibraryImport(Lib)] public static partial int gpx_pasteboard_is_private(int which);
    [LibraryImport(Lib)] public static partial long gpx_pasteboard_change_count(int which);
    [LibraryImport(Lib)] public static partial int gpx_pasteboard_types(int which, ushort** joined, int* len);
    [LibraryImport(Lib)] public static partial int gpx_pasteboard_data(int which, char* type, int typeLen, byte** data, int* len);
    [LibraryImport(Lib)] public static partial int gpx_pasteboard_paths(int which, ushort** joined, int* len);
    [LibraryImport(Lib)] public static partial void gpx_pasteboard_clear(int which);
    [LibraryImport(Lib)] public static partial int gpx_pasteboard_set_data(int which, char* type, int typeLen, byte* data, int len);
    [LibraryImport(Lib)] public static partial int gpx_pasteboard_write_paths(int which, char* joined, int len);
    [LibraryImport(Lib)] public static partial int gpx_thermal_state();
    [LibraryImport(Lib)] public static partial int gpx_low_power_mode();
    [LibraryImport(Lib)] public static partial int gpx_process_info_use_private_center(int on);
    [LibraryImport(Lib)] public static partial int gpx_process_info_post(int which);
    [LibraryImport(Lib)] public static partial int gpx_process_info_notifications(int which);
    [LibraryImport(Lib)] public static partial void gpx_cursor_set(int style);
    [LibraryImport(Lib)] public static partial int gpx_cursor_describe(int style, byte* outp, int cap);
    [LibraryImport(Lib)] public static partial void gpx_window_set_origin(nint w, float x, float y);
    [LibraryImport(Lib)] public static partial int gpx_window_drag_paths(nint w, char* outp, int cap);
    [LibraryImport(Lib)] public static partial int gpx_window_simulate_file_drop(nint w, int phase, float x, float y, char* paths, int len, char* pb, int pbLen);
    [LibraryImport(Lib)] public static partial int gpx_window_simulate_gesture(nint w, int kind, float x, float y, float value, int arg, uint mods);

    [LibraryImport(Lib)] public static partial nint gpx_gpu_create();
    [LibraryImport(Lib)] public static partial void gpx_gpu_destroy(nint gpu);
    [LibraryImport(Lib)] public static partial int gpx_gpu_device_name(nint gpu, char* buf, int cap);
    [LibraryImport(Lib)] public static partial int gpx_gpu_atlas_add_texture(nint gpu, int kind, int index, int w, int h);
    [LibraryImport(Lib)] public static partial void gpx_gpu_atlas_remove_texture(nint gpu, int kind, int index);
    [LibraryImport(Lib)] public static partial void gpx_gpu_atlas_upload(nint gpu, int kind, int index, int x, int y, int w, int h, byte* pixels, int bytesPerRow);
    [LibraryImport(Lib)] public static partial int gpx_gpu_atlas_texture_count(nint gpu, int kind);
    [LibraryImport(Lib)] public static partial int gpx_gpu_render_offscreen(nint gpu, GpxFrame* frame, byte* outRgba, FrameStats* stats);
    [LibraryImport(Lib)] public static partial int gpx_cg_render(nint gpu, GpxFrame* frame, byte* outRgba);

    [LibraryImport(Lib)] public static partial int gpx_write_png(char* path, int len, byte* rgba, int w, int h);
    [LibraryImport(Lib)] public static partial nint gpx_window_create(nint gpu, nint ctx, GpxWindowOptions* o, char* title, int len);
    [LibraryImport(Lib)] public static partial void gpx_window_destroy(nint w);
    [LibraryImport(Lib)] public static partial nint gpx_window_metal_layer(nint w);
    [LibraryImport(Lib)] public static partial int gpx_window_use_builtin_metal(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_info(nint w, GpxWindowInfo* info);
    [LibraryImport(Lib)] public static partial void gpx_window_state(nint w, GpxWindowState* state);
    [LibraryImport(Lib)] public static partial int gpx_window_restore_content(nint w, GpxRect* rect);
    [LibraryImport(Lib)] public static partial void gpx_system_bell();
    [LibraryImport(Lib)] public static partial nint gpx_alert_create(int level, char* msg, int mlen, char* detail, int dlen, char* labels, int* lens, int* kinds, int count);
    [LibraryImport(Lib)] public static partial int gpx_alert_describe(nint alert, char* buf, int cap);
    [LibraryImport(Lib)] public static partial int gpx_alert_begin(nint window, nint alert, nint ctx);
    [LibraryImport(Lib)] public static partial int gpx_alert_click(nint alert, int index);
    [LibraryImport(Lib)] public static partial int gpx_alert_key(nint alert, ushort ch);
    [LibraryImport(Lib)] public static partial void gpx_alert_abort(nint alert);
    [LibraryImport(Lib)] public static partial void gpx_alert_release(nint alert);
    [LibraryImport(Lib)] public static partial void gpx_window_toggle_fullscreen(nint w);
    [LibraryImport(Lib)] public static partial int gpx_window_style_frame(nint w, ulong* styleMask, GpxNSRect* frame, GpxNSRect* screenFrame);   // M5
    [LibraryImport(Lib)] public static partial void gpx_window_apply_style_frame(nint w, ulong styleMask, GpxNSRect* frame);   // M5
    [LibraryImport(Lib)] public static partial ulong gpx_app_presentation_options();   // M5
    [LibraryImport(Lib)] public static partial void gpx_app_set_presentation_options(ulong options);   // M5
    [LibraryImport(Lib)] public static partial void gpx_window_set_content_origin(nint w, float x, float y);
    [LibraryImport(Lib)] public static partial int gpx_displays(GpxDisplay* outDisplays, int max);
    [LibraryImport(Lib)] public static partial nint gpx_surface_host_create(nint gpu);
    [LibraryImport(Lib)] public static partial void gpx_surface_host_destroy(nint host);
    [LibraryImport(Lib)] public static partial void gpx_surface_upload(nint host, ulong id, ulong generation, int w, int h, byte* rgba);
    [LibraryImport(Lib)] public static partial void gpx_surface_destroy(nint host, ulong id);
    [LibraryImport(Lib)] public static partial int gpx_surface_count(nint host);
    [LibraryImport(Lib)] public static partial nint gpx_surface_native_create(nint host, ulong id, int w, int h);
    [LibraryImport(Lib)] public static partial int gpx_surface_native_present(nint target, ulong generation);
    [LibraryImport(Lib)] public static partial int gpx_surface_native_valid(nint target);
    [LibraryImport(Lib)] public static partial void gpx_surface_native_invalidate(nint target);
    [LibraryImport(Lib)] public static partial void gpx_surface_native_release(nint target);
    [LibraryImport(Lib)] public static partial void gpx_surface_native_handles(nint target, nint* device, nint* queue, nint* texture);
    [LibraryImport(Lib)] public static partial int gpx_surface_native_debug_clear(nint target, float r, float g, float b, float a, int wait);
    [LibraryImport(Lib)] public static partial int gpx_app_appearance();
    [LibraryImport(Lib)] public static partial void gpx_app_set_appearance(int appearance);
    [LibraryImport(Lib)] public static partial int gpx_window_appearance(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_ax_update(nint w, GpxAxNode* nodes, int count, char* strings, int focused);
    [LibraryImport(Lib)] public static partial int gpx_window_ax_dump(nint w, char* outText, int cap);
    [LibraryImport(Lib)] public static partial int gpx_window_ax_perform(nint w, char* label, int len, int action);
    [LibraryImport(Lib)] public static partial int gpx_window_ax_hit(nint w, float x, float y, char* outText, int cap);
    [LibraryImport(Lib)] public static partial ulong gpx_window_ax_element(nint w, char* label, int len);
    [LibraryImport(Lib)] public static partial void gpx_window_ax_stats(nint w, int* out5);
    [LibraryImport(Lib)] public static partial void gpx_window_show_character_palette(nint w);
    [LibraryImport(Lib)] public static partial void gpx_menu_begin_dock();
    [LibraryImport(Lib)] public static partial nint gpx_image_open(byte* data, int len, int* frames);
    [LibraryImport(Lib)] public static partial int gpx_image_frame_info(nint src, int index, int* w, int* h, double* delay);
    [LibraryImport(Lib)] public static partial int gpx_image_frame_pixels(nint src, int index, byte* rgba, int w, int h);
    [LibraryImport(Lib)] public static partial void gpx_image_close(nint src);
    [LibraryImport(Lib)] public static partial int gpx_svg_rasterize(byte* data, int len, int w, int h, byte* rgba);
    [LibraryImport(Lib)] public static partial int gpx_svg_rasterize_transformed(byte* data, int len, int w, int h, float* m, byte* rgba);
    [LibraryImport(Lib)] public static partial int gpx_image_encode(char* path, int len, int format, byte* rgba, int count, int w, int h, double delay);
    [LibraryImport(Lib)] public static partial void gpx_window_set_background_appearance(nint w, int appearance);
    [LibraryImport(Lib)] public static partial int gpx_window_start_move(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_set_edited(nint w, int edited);
    [LibraryImport(Lib)] public static partial int gpx_window_chrome(nint w, char* outText, int cap);
    [LibraryImport(Lib)] public static partial void gpx_app_set_front_regardless(int on);
    [LibraryImport(Lib)] public static partial int gpx_app_focus_state(char* output, int cap);
    [LibraryImport(Lib)] public static partial int gpx_app_activation_count();
    [LibraryImport(Lib)] public static partial int gpx_app_activation_requests_dropped();
    [LibraryImport(Lib)] public static partial void gpx_app_set_no_activate(int on);
    [LibraryImport(Lib)] public static partial int gpx_window_send_tab_action(nint window, int action);
    [LibraryImport(Lib)] public static partial int gpx_menu_describe(int dock, char* outText, int cap);
    [LibraryImport(Lib)] public static partial int gpx_menu_perform(char* path, int len);
    [LibraryImport(Lib)] public static partial void gpx_window_occlusion_stats(nint w, int* out3);
    [LibraryImport(Lib)] public static partial void gpx_window_post_occlusion_change(nint w);
    [LibraryImport(Lib)] public static partial int gpx_keyboard_layout(char* id, int idCap, int* idLen, char* name, int nameCap, int* nameLen);
    [LibraryImport(Lib)] public static partial int gpx_auto_hide_scrollbars();
    [LibraryImport(Lib)] public static partial int gpx_url_check(char* url, int len);
    [LibraryImport(Lib)] public static partial int gpx_open_url(char* url, int len);
    [LibraryImport(Lib)] public static partial int gpx_reveal_path(char* path, int len);
    [LibraryImport(Lib)] public static partial void gpx_debug_post_screen_parameters();   // lane M4 (tests)
    [LibraryImport(Lib)] public static partial nint gpx_prompt_create(GpxPathPrompt* o, char* prompt, int plen, char* dir, int dlen, char* name, int nlen);
    [LibraryImport(Lib)] public static partial int gpx_prompt_describe(nint panel, char* outText, int cap);
    [LibraryImport(Lib)] public static partial void gpx_prompt_begin(nint panel, nint ctx);
    [LibraryImport(Lib)] public static partial void gpx_prompt_release(nint panel);
    [LibraryImport(Lib)] public static partial void gpx_window_set_title(nint w, char* t, int len);
    [LibraryImport(Lib)] public static partial void gpx_window_activate(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_minimize(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_zoom(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_set_minimizable(nint w, int on);
    [LibraryImport(Lib)] public static partial void gpx_window_set_tabbing_identifier(nint w, char* id, int len);
    [LibraryImport(Lib)] public static partial void gpx_window_resize(nint w, float width, float height);
    [LibraryImport(Lib)] public static partial void gpx_window_close(nint w);
    [LibraryImport(Lib)] public static partial void gpx_window_request_frame(nint w);
    [LibraryImport(Lib)] public static partial int gpx_window_draw(nint w, GpxFrame* frame);
    [LibraryImport(Lib)] public static partial void gpx_window_set_ime_enabled(nint w, int enabled);
    [LibraryImport(Lib)] public static partial void gpx_window_frame_stats(nint w, FrameStats* stats);
    [LibraryImport(Lib)] public static partial void gpx_window_set_capture(nint w, int enabled);
    [LibraryImport(Lib)] public static partial int gpx_window_capture(nint w, byte* outRgba, int capBytes, int* width, int* height);
    [LibraryImport(Lib)] public static partial void gpx_window_post_key(nint w, int down, ushort keyCode, uint mods, int isRepeat, char* chars, int charsLen, char* unmod, int unmodLen);
    [LibraryImport(Lib)] public static partial void gpx_window_post_mouse(nint w, int type, int button, float x, float y, uint mods, int clickCount);
    [LibraryImport(Lib)] public static partial void gpx_window_post_scroll(nint w, float x, float y, float dx, float dy, int precise, int phase, uint mods);
    [LibraryImport(Lib)] public static partial void gpx_window_ime_insert_text(nint w, char* text, int len, int hasRange, GpxRange range);
    [LibraryImport(Lib)] public static partial void gpx_window_ime_set_marked_text(nint w, char* text, int len, GpxRange selected, int hasRange, GpxRange range);
    [LibraryImport(Lib)] public static partial void gpx_window_ime_unmark(nint w);
    [LibraryImport(Lib)] public static partial int gpx_window_ime_first_rect(nint w, GpxRange range, GpxRect* outScreen);

    [LibraryImport(Lib)] public static partial nint gpx_text_create();
    [LibraryImport(Lib)] public static partial void gpx_text_destroy(nint ts);
    [LibraryImport(Lib)] public static partial int gpx_text_add_font(nint ts, byte* data, int len);
    [LibraryImport(Lib)] public static partial int gpx_text_font_family_names(nint ts, ushort** outText, int* len);
    [LibraryImport(Lib)] public static partial int gpx_text_resolve(nint ts, char* family, int len, float weight, int italic);
    [LibraryImport(Lib)] public static partial int gpx_text_resolve_ex(nint ts, char* family, int len, float weight, int italic, char* features, int flen, char* fallbacks, int fblen);
    [LibraryImport(Lib)] public static partial int gpx_text_font_name(nint ts, int font, char* buf, int cap);
    [LibraryImport(Lib)] public static partial void gpx_text_metrics(nint ts, int font, GpxFontMetrics* m);
    [LibraryImport(Lib)] public static partial float gpx_text_advance(nint ts, int font, uint glyph, float size);
    [LibraryImport(Lib)] public static partial int gpx_text_glyph_for_char(nint ts, int font, uint codePoint, uint* glyph);
    [LibraryImport(Lib)] public static partial int gpx_text_font_is_color(nint ts, int font);
    [LibraryImport(Lib)] public static partial void gpx_text_raster_bounds(nint ts, GpxGlyphParams* p, GpxIntRect* outRect);
    [LibraryImport(Lib)] public static partial int gpx_text_rasterize(nint ts, GpxGlyphParams* p, GpxIntRect bounds, byte* outPixels, int outLen);
    [LibraryImport(Lib)] public static partial GpxLine* gpx_text_layout_line(nint ts, char* text, int len, float size, FontRun* runs, int runCount);
    [LibraryImport(Lib)] public static partial void gpx_text_line_free(GpxLine* line);

    public static string TakeString(ushort* p, int len)
    {
        if (p == null) return "";
        var s = new string((char*)p, 0, len);
        gpx_free(p);
        return s;
    }

    /// <summary>Checks that the C# and native struct layouts agree (once per process).</summary>
    public static void CheckLayouts()
    {
        static void Eq(int expected, int actual, string what)
        { if (expected != actual) throw new InvalidOperationException($"Gpx native ABI mismatch: sizeof({what}) = {actual}, native expects {expected}"); }
        Eq(72, Unsafe.SizeOf<Shadow>(), nameof(Shadow));
        Eq(136, Unsafe.SizeOf<Quad>(), nameof(Quad));
        Eq(64, Unsafe.SizeOf<Underline>(), nameof(Underline));
        Eq(88, Unsafe.SizeOf<MonochromeSpriteData>(), nameof(MonochromeSpriteData));
        Eq(96, Unsafe.SizeOf<PolychromeSpriteData>(), nameof(PolychromeSpriteData));
        Eq(8, Unsafe.SizeOf<FontRun>(), nameof(FontRun));
        Eq(120, sizeof(GpxEvent), nameof(GpxEvent));
        Eq(56, sizeof(GpxWindowState), nameof(GpxWindowState));
        Eq(80, Unsafe.SizeOf<SurfaceSprite>(), nameof(SurfaceSprite));
        Eq(48, sizeof(GpxDisplay), nameof(GpxDisplay));
        Eq(168, sizeof(GpxAxNode), nameof(GpxAxNode));
        Eq(96, sizeof(PathPrimitive), nameof(PathPrimitive));
        Eq(16, sizeof(PathVertex), nameof(PathVertex));
        Eq(104, sizeof(InsetShadow), nameof(InsetShadow));
        if (gpx_abi_version() != AbiVersion) throw new InvalidOperationException($"libgpx_native ABI {gpx_abi_version()} != {AbiVersion}");
    }
}
