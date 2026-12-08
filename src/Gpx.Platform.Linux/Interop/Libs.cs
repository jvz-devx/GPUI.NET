// Native library imports for the Linux backend (agent L). Hand-written from the public C APIs (Xlib, libX11-xcb, xkbcommon(-x11),
// fontconfig, FreeType, libc). Pointers are nint/byte*; strings are passed as NUL-terminated UTF-8 we allocate ourselves.
// Struct field offsets used by the readers below were checked against the real headers on a Linux headless host (scripts/linux/abi_probe.c →
// results/linux/abi-probe.txt; tests/Gpx.Linux.Tests abi/* compares them at runtime when GPX_LINUX_ABI_PROBE points at that file).
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

[assembly: DisableRuntimeMarshalling]

namespace Gpx.Platform.Linux.Interop;

/// <summary>NUL-terminated UTF-8 buffer for native calls (stackalloc-free, pinned array).</summary>
internal readonly struct Utf8Z
{
    public readonly byte[] Bytes;
    public Utf8Z(string s) { var n = Encoding.UTF8.GetByteCount(s); Bytes = new byte[n + 1]; Encoding.UTF8.GetBytes(s, Bytes); }
    public static unsafe string? Read(byte* p) => p == null ? null : Marshal.PtrToStringUTF8((nint)p);
}

[SupportedOSPlatform("linux")]
internal static unsafe partial class LibC
{
    const string Lib = "libc.so.6";
    public const short POLLIN = 1;
    public const int EFD_NONBLOCK = 0x800, EFD_CLOEXEC = 0x80000;
    [StructLayout(LayoutKind.Sequential)] public struct PollFd { public int fd; public short events; public short revents; }
    [LibraryImport(Lib, SetLastError = true)] public static partial int poll(PollFd* fds, nuint nfds, int timeout);
    [LibraryImport(Lib, SetLastError = true)] public static partial int eventfd(uint initval, int flags);
    [LibraryImport(Lib, SetLastError = true)] public static partial nint read(int fd, void* buf, nuint count);
    [LibraryImport(Lib, SetLastError = true)] public static partial nint write(int fd, void* buf, nuint count);
    [LibraryImport(Lib)] public static partial int close(int fd);
    [LibraryImport(Lib)] public static partial void* malloc(nuint size);
    [LibraryImport(Lib)] public static partial void free(void* p);
}

[SupportedOSPlatform("linux")]
internal static unsafe partial class X
{
    const string Lib = "libX11.so.6";

    static X()
    {
        if (XInitThreads() == 0)
            throw new InvalidOperationException("Xlib thread initialization failed.");
    }
    // event types (X.h)
    public const int KeyPress = XEvent.KeyPress, KeyRelease = 3, ButtonPress = XEvent.ButtonPress, ButtonRelease = 5, MotionNotify = 6, EnterNotify = 7, LeaveNotify = 8,
        FocusIn = 9, FocusOut = 10, Expose = 12, DestroyNotify = 17, UnmapNotify = 18, MapNotify = 19, ConfigureNotify = 22,
        PropertyNotify = 28, SelectionClear = 29, SelectionRequest = 30, SelectionNotify = 31, ClientMessage = XEvent.ClientMessageType, MappingNotify = 34;
    // event masks
    public const long KeyPressMask = 1L << 0, KeyReleaseMask = 1L << 1, ButtonPressMask = 1L << 2, ButtonReleaseMask = 1L << 3,
        EnterWindowMask = 1L << 4, LeaveWindowMask = 1L << 5, PointerMotionMask = 1L << 6, ExposureMask = 1L << 15,
        StructureNotifyMask = 1L << 17, FocusChangeMask = 1L << 21, PropertyChangeMask = 1L << 22;
    // modifier state bits
    public const uint ShiftMask = 1, LockMask = 2, ControlMask = 4, Mod1Mask = 8, Mod2Mask = 16, Mod4Mask = 64,
        Button1Mask = 1 << 8, Button2Mask = 1 << 9, Button3Mask = 1 << 10;
    public const int CWBackPixel = 1 << 1, CWEventMask = 1 << 11, CWColormap = 1 << 13;
    public const int InputOutput = 1, ZPixmap = 2, PropModeReplace = 0, PropModeAppend = 2, AnyPropertyType = 0, CurrentTime = 0, None = 0;
    public const long PMinSize = 1L << 4, PMaxSize = 1L << 5;
    public const nint XA_PRIMARY = 1, XA_ATOM = 4, XA_STRING = 31, XA_CARDINAL = 6;

    [LibraryImport(Lib)] private static partial int XInitThreads();
    [LibraryImport(Lib, EntryPoint = "XOpenDisplay")] private static partial nint OpenDisplay(byte* name);
    public static nint XOpenDisplay(byte* name) => OpenDisplay(name);
    [LibraryImport(Lib)] public static partial int XCloseDisplay(nint display);
    [LibraryImport(Lib)] public static partial int XConnectionNumber(nint display);
    [LibraryImport(Lib)] public static partial int XDefaultScreen(nint display);
    [LibraryImport(Lib)] public static partial nint XRootWindow(nint display, int screen);
    [LibraryImport(Lib)] public static partial nint XDefaultVisual(nint display, int screen);
    [LibraryImport(Lib)] public static partial int XDefaultDepth(nint display, int screen);
    [LibraryImport(Lib)] public static partial int XDisplayWidth(nint display, int screen);
    [LibraryImport(Lib)] public static partial int XDisplayHeight(nint display, int screen);
    [LibraryImport(Lib)] public static partial byte* XDisplayString(nint display);
    [LibraryImport(Lib)] public static partial byte* XServerVendor(nint display);
    [LibraryImport(Lib)] public static partial int XVendorRelease(nint display);
    [LibraryImport(Lib)] public static partial nint XCreateWindow(nint display, nint parent, int x, int y, uint width, uint height, uint borderWidth,
        int depth, uint cls, nint visual, nuint valueMask, void* attributes);
    [LibraryImport(Lib)] public static partial int XDestroyWindow(nint display, nint window);
    [LibraryImport(Lib)] public static partial int XMapWindow(nint display, nint window);
    [LibraryImport(Lib)] public static partial int XMapRaised(nint display, nint window);
    [LibraryImport(Lib)] public static partial int XUnmapWindow(nint display, nint window);
    [LibraryImport(Lib)] public static partial int XStoreName(nint display, nint window, byte* name);
    [LibraryImport(Lib)] public static partial int XSelectInput(nint display, nint window, nint mask);
    [LibraryImport(Lib)] public static partial nint XInternAtom(nint display, byte* name, int onlyIfExists);
    [LibraryImport(Lib)] public static partial byte* XGetAtomName(nint display, nint atom);
    [LibraryImport(Lib)] public static partial int XSetWMProtocols(nint display, nint window, nint* protocols, int count);
    [LibraryImport(Lib)] public static partial int XPending(nint display);
    [LibraryImport(Lib)] public static partial int XNextEvent(nint display, void* ev);
    [LibraryImport(Lib)] public static partial int XCheckTypedWindowEvent(nint display, nint window, int type, void* ev);
    [LibraryImport(Lib)] public static partial int XFlush(nint display);
    [LibraryImport(Lib)] public static partial int XSync(nint display, int discard);
    [LibraryImport(Lib)] public static partial int XResizeWindow(nint display, nint window, uint width, uint height);
    [LibraryImport(Lib)] public static partial int XMoveWindow(nint display, nint window, int x, int y);
    [LibraryImport(Lib)] public static partial int XRaiseWindow(nint display, nint window);
    [LibraryImport(Lib)] public static partial int XIconifyWindow(nint display, nint window, int screen);
    [LibraryImport(Lib)] public static partial int XSetInputFocus(nint display, nint window, int revertTo, nint time);
    [LibraryImport(Lib)] public static partial int XGetWindowAttributes(nint display, nint window, void* attrs);
    [LibraryImport(Lib)] public static partial int XTranslateCoordinates(nint display, nint src, nint dst, int x, int y, int* dx, int* dy, nint* child);
    [LibraryImport(Lib)] public static partial int XQueryPointer(nint display, nint window, nint* root, nint* child, int* rootX, int* rootY, int* winX, int* winY, uint* mask);
    [LibraryImport(Lib)] public static partial nint XCreateFontCursor(nint display, uint shape);
    [LibraryImport(Lib)] public static partial int XDefineCursor(nint display, nint window, nint cursor);
    [LibraryImport(Lib)] public static partial int XFreeCursor(nint display, nint cursor);
    [LibraryImport(Lib)] public static partial byte* XResourceManagerString(nint display);
    [LibraryImport(Lib)] public static partial nint XCreateGC(nint display, nint drawable, nuint mask, void* values);
    [LibraryImport(Lib)] public static partial int XFreeGC(nint display, nint gc);
    [LibraryImport(Lib)] public static partial nint XCreateImage(nint display, nint visual, uint depth, int format, int offset, byte* data, uint width, uint height, int bitmapPad, int bytesPerLine);
    [LibraryImport(Lib)] public static partial int XPutImage(nint display, nint drawable, nint gc, nint image, int srcX, int srcY, int dstX, int dstY, uint width, uint height);
    [LibraryImport(Lib)] public static partial nint XGetImage(nint display, nint drawable, int x, int y, uint width, uint height, nuint planeMask, int format);
    [LibraryImport(Lib)] public static partial int XDestroyImage(nint image);
    [LibraryImport(Lib)] public static partial int XFree(void* data);
    [LibraryImport(Lib)] public static partial int XSetSelectionOwner(nint display, nint selection, nint owner, nint time);
    [LibraryImport(Lib)] public static partial nint XGetSelectionOwner(nint display, nint selection);
    [LibraryImport(Lib)] public static partial int XConvertSelection(nint display, nint selection, nint target, nint property, nint requestor, nint time);
    [LibraryImport(Lib)] public static partial int XChangeProperty(nint display, nint window, nint property, nint type, int format, int mode, byte* data, int nelements);
    [LibraryImport(Lib)] public static partial nint XMaxRequestSize(nint display);
    [LibraryImport(Lib)] public static partial int XDeleteProperty(nint display, nint window, nint property);
    [LibraryImport(Lib)] public static partial int XGetWindowProperty(nint display, nint window, nint property, nint offset, nint length, int delete,
        nint reqType, nint* actualType, int* actualFormat, nuint* nitems, nuint* bytesAfter, byte** prop);
    [LibraryImport(Lib)] public static partial int XSendEvent(nint display, nint window, int propagate, nint mask, void* ev);
    [LibraryImport(Lib)] public static partial int XSetWMNormalHints(nint display, nint window, void* hints);
    [LibraryImport(Lib)] public static partial nint XSetErrorHandler(delegate* unmanaged<nint, void*, int> handler);
    [LibraryImport(Lib)] public static partial int XLookupString(void* keyEvent, byte* buffer, int bytes, nuint* keysym, void* status);
    [LibraryImport(Lib)] public static partial nuint XkbKeycodeToKeysym(nint display, byte keycode, int group, int level);
    [LibraryImport(Lib)] public static partial int XkbSetDetectableAutoRepeat(nint display, int detectable, int* supported);
    [LibraryImport(Lib)] public static partial int XWarpPointer(nint display, nint src, nint dst, int srcX, int srcY, uint srcW, uint srcH, int dstX, int dstY);
    // Extensions / generic events (agent L2: XInput2, XDND, RandR, EWMH)
    public const int GenericEvent = 35;
    public const long SubstructureNotifyMask = 1L << 19, SubstructureRedirectMask = 1L << 20;
    [LibraryImport(Lib)] public static partial int XQueryExtension(nint display, byte* name, int* majorOpcode, int* firstEvent, int* firstError);
    [LibraryImport(Lib)] public static partial int XGetEventData(nint display, void* cookie);
    [LibraryImport(Lib)] public static partial void XFreeEventData(nint display, void* cookie);
    [LibraryImport(Lib)] public static partial int XGetWMNormalHints(nint display, nint window, void* hints, nint* supplied);
    [LibraryImport(Lib)] public static partial int XScreenCount(nint display);
    [LibraryImport(Lib)] public static partial int XDisplayWidthMM(nint display, int screen);
    [LibraryImport(Lib)] public static partial int XDisplayHeightMM(nint display, int screen);

    public static nint Atom(nint display, string name) { var z = new Utf8Z(name); fixed (byte* p = z.Bytes) return XInternAtom(display, p, 0); }
}

[SupportedOSPlatform("linux")]
internal static unsafe partial class X11Xcb
{
    [LibraryImport("libX11-xcb.so.1")] public static partial nint XGetXCBConnection(nint display);
}

[SupportedOSPlatform("linux")]
internal static unsafe partial class Xkb
{
    const string Lib = "libxkbcommon.so.0", LibX11 = "libxkbcommon-x11.so.0";
    public const int XKB_STATE_MODS_EFFECTIVE = 1 << 3;
    [LibraryImport(Lib)] public static partial nint xkb_context_new(int flags);
    [LibraryImport(Lib)] public static partial void xkb_context_unref(nint ctx);
    [LibraryImport(Lib)] public static partial void xkb_keymap_unref(nint keymap);
    [LibraryImport(Lib)] public static partial void xkb_state_unref(nint state);
    [LibraryImport(Lib)] public static partial nint xkb_state_new(nint keymap);
    [LibraryImport(Lib)] public static partial int xkb_state_update_mask(nint state, uint depressedMods, uint latchedMods, uint lockedMods,
        uint depressedLayout, uint latchedLayout, uint lockedLayout);
    [LibraryImport(Lib)] public static partial uint xkb_state_key_get_one_sym(nint state, uint keycode);
    [LibraryImport(Lib)] public static partial int xkb_state_key_get_utf8(nint state, uint keycode, byte* buffer, nuint size);
    [LibraryImport(Lib)] public static partial uint xkb_state_key_get_utf32(nint state, uint keycode);
    [LibraryImport(Lib)] public static partial int xkb_keymap_key_get_syms_by_level(nint keymap, uint keycode, uint layout, uint level, uint** syms);
    [LibraryImport(Lib)] public static partial int xkb_keysym_get_name(uint keysym, byte* buffer, nuint size);
    [LibraryImport(Lib)] public static partial uint xkb_keysym_to_utf32(uint keysym);
    [LibraryImport(LibX11)] public static partial int xkb_x11_setup_xkb_extension(nint conn, ushort major, ushort minor, int flags,
        ushort* majorOut, ushort* minorOut, byte* baseEvent, byte* baseError);
    [LibraryImport(LibX11)] public static partial int xkb_x11_get_core_keyboard_device_id(nint conn);
    [LibraryImport(LibX11)] public static partial nint xkb_x11_keymap_new_from_device(nint ctx, nint conn, int deviceId, int flags);
    [LibraryImport(LibX11)] public static partial nint xkb_x11_state_new_from_device(nint keymap, nint conn, int deviceId);
}

[SupportedOSPlatform("linux")]
internal static unsafe partial class Fc
{
    const string Lib = "libfontconfig.so.1";
    public const int FcMatchPattern = 0, FcResultMatch = 0;
    public const int FC_SLANT_ROMAN = 0, FC_SLANT_ITALIC = 100, FC_SLANT_OBLIQUE = 110;
    [LibraryImport(Lib)] public static partial int FcInit();
    [LibraryImport(Lib)] public static partial nint FcConfigGetCurrent();
    [LibraryImport(Lib)] public static partial int FcConfigAppFontAddFile(nint config, byte* file);
    [LibraryImport(Lib)] public static partial nint FcPatternCreate();
    [LibraryImport(Lib)] public static partial void FcPatternDestroy(nint p);
    [LibraryImport(Lib)] public static partial int FcPatternAddString(nint p, byte* obj, byte* s);
    [LibraryImport(Lib)] public static partial int FcPatternAddInteger(nint p, byte* obj, int i);
    [LibraryImport(Lib)] public static partial int FcPatternAddDouble(nint p, byte* obj, double d);
    [LibraryImport(Lib)] public static partial int FcPatternAddBool(nint p, byte* obj, int b);
    [LibraryImport(Lib)] public static partial int FcPatternAddCharSet(nint p, byte* obj, nint cs);
    [LibraryImport(Lib)] public static partial int FcPatternGetString(nint p, byte* obj, int n, byte** s);
    [LibraryImport(Lib)] public static partial int FcPatternGetInteger(nint p, byte* obj, int n, int* i);
    [LibraryImport(Lib)] public static partial int FcPatternGetCharSet(nint p, byte* obj, int n, nint* cs);
    [LibraryImport(Lib)] public static partial int FcConfigSubstitute(nint config, nint p, int kind);
    [LibraryImport(Lib)] public static partial void FcDefaultSubstitute(nint p);
    [LibraryImport(Lib)] public static partial nint FcFontMatch(nint config, nint p, int* result);
    [LibraryImport(Lib)] public static partial nint FcFontSort(nint config, nint p, int trim, nint* csp, int* result);
    [LibraryImport(Lib)] public static partial void FcFontSetDestroy(nint fs);
    [LibraryImport(Lib)] public static partial nint FcCharSetCreate();
    [LibraryImport(Lib)] public static partial void FcCharSetDestroy(nint cs);
    [LibraryImport(Lib)] public static partial int FcCharSetAddChar(nint cs, uint ucs4);
    [LibraryImport(Lib)] public static partial int FcCharSetHasChar(nint cs, uint ucs4);
    [LibraryImport(Lib)] public static partial nint FcObjectSetBuild(byte* first, byte* second, byte* third, nint terminator);
    [LibraryImport(Lib)] public static partial void FcObjectSetDestroy(nint os);
    [LibraryImport(Lib)] public static partial nint FcFontList(nint config, nint p, nint os);
    [LibraryImport(Lib)] public static partial int FcWeightFromOpenType(int ot);
    [LibraryImport(Lib)] public static partial int FcGetVersion();
    /// <summary>FcFontSet { int nfont; int sfont; FcPattern **fonts; } (stable public struct).</summary>
    [StructLayout(LayoutKind.Sequential)] public struct FcFontSet { public int nfont; public int sfont; public nint* fonts; }
}

[SupportedOSPlatform("linux")]
internal static unsafe partial class FT
{
    const string Lib = "libfreetype.so.6";
    public const int FT_LOAD_DEFAULT = 0, FT_LOAD_NO_SCALE = 1, FT_LOAD_NO_HINTING = 2, FT_LOAD_RENDER = 4, FT_LOAD_COLOR = 1 << 20,
        FT_LOAD_TARGET_LIGHT = 1 << 16, FT_LOAD_NO_BITMAP = 8;
    public const int FT_RENDER_MODE_NORMAL = 0;
    public const int FT_KERNING_UNSCALED = 2;
    public const long FT_FACE_FLAG_SCALABLE = 1, FT_FACE_FLAG_FIXED_SIZES = 2, FT_FACE_FLAG_KERNING = 1 << 6, FT_FACE_FLAG_COLOR = 1 << 14;
    public const long FT_STYLE_FLAG_ITALIC = 1, FT_STYLE_FLAG_BOLD = 2;
    public const byte FT_PIXEL_MODE_GRAY = 2, FT_PIXEL_MODE_BGRA = 7, FT_PIXEL_MODE_MONO = 1;
    public const int FT_SFNT_OS2 = 2;
    [StructLayout(LayoutKind.Sequential)] public struct FT_Vector { public nint x; public nint y; }
    [StructLayout(LayoutKind.Sequential)] public struct FT_Matrix { public nint xx, xy, yx, yy; }
    [LibraryImport(Lib)] public static partial int FT_Init_FreeType(nint* library);
    [LibraryImport(Lib)] public static partial int FT_Done_FreeType(nint library);
    [LibraryImport(Lib)] public static partial void FT_Library_Version(nint library, int* major, int* minor, int* patch);
    [LibraryImport(Lib)] public static partial int FT_New_Face(nint library, byte* path, nint faceIndex, nint* face);
    [LibraryImport(Lib)] public static partial int FT_New_Memory_Face(nint library, byte* data, nint size, nint faceIndex, nint* face);
    [LibraryImport(Lib)] public static partial int FT_Done_Face(nint face);
    [LibraryImport(Lib)] public static partial uint FT_Get_Char_Index(nint face, nuint charcode);
    [LibraryImport(Lib)] public static partial int FT_Get_Advance(nint face, uint glyph, int loadFlags, nint* advance);
    [LibraryImport(Lib)] public static partial int FT_Set_Char_Size(nint face, nint w, nint h, uint hres, uint vres);
    [LibraryImport(Lib)] public static partial int FT_Set_Pixel_Sizes(nint face, uint w, uint h);
    [LibraryImport(Lib)] public static partial int FT_Select_Size(nint face, int strikeIndex);
    [LibraryImport(Lib)] public static partial void FT_Set_Transform(nint face, FT_Matrix* matrix, FT_Vector* delta);
    [LibraryImport(Lib)] public static partial int FT_Load_Glyph(nint face, uint glyph, int loadFlags);
    [LibraryImport(Lib)] public static partial int FT_Render_Glyph(nint slot, int mode);
    [LibraryImport(Lib)] public static partial int FT_Get_Kerning(nint face, uint left, uint right, uint mode, FT_Vector* kerning);
    [LibraryImport(Lib)] public static partial void* FT_Get_Sfnt_Table(nint face, int tag);
}

/// <summary>libXi (XInput 2). Agent L2. Struct layouts: XOff.XI* (checked by the ABI probe).</summary>
[SupportedOSPlatform("linux")]
internal static unsafe partial class XI
{
    const string Lib = "libXi.so.6";
    public const int XIAllDevices = 0, XIAllMasterDevices = 1;
    public const int XI_DeviceChanged = 1, XI_ButtonPress = XEvent.DeviceButtonPress, XI_ButtonRelease = 5, XI_Motion = 6, XI_Enter = 7, XI_Leave = 8, XI_HierarchyChanged = 11;
    public const int XIMasterPointer = 1, XIMasterKeyboard = 2, XISlavePointer = 3, XISlaveKeyboard = 4, XIFloatingSlave = 5;
    public const int XIValuatorClass = 2, XIScrollClass = 3;
    public const int XIScrollTypeVertical = 1, XIScrollTypeHorizontal = 2;
    public const int XIPointerEmulated = 1 << 16;
    [StructLayout(LayoutKind.Sequential)] public struct XIEventMask { public int deviceid; public int mask_len; public byte* mask; }
    [LibraryImport(Lib)] public static partial int XIQueryVersion(nint display, int* major, int* minor);
    [LibraryImport(Lib)] public static partial int XISelectEvents(nint display, nint window, XIEventMask* masks, int count);
    [LibraryImport(Lib)] public static partial byte* XIQueryDevice(nint display, int deviceid, int* ndevices);
    [LibraryImport(Lib)] public static partial void XIFreeDeviceInfo(byte* info);
}

/// <summary>libXrandr. Agent L2. Struct layouts: XOff.RR* (checked by the ABI probe).</summary>
[SupportedOSPlatform("linux")]
internal static unsafe partial class XRandR
{
    const string Lib = "libXrandr.so.2";
    [LibraryImport(Lib)] public static partial int XRRQueryExtension(nint display, int* eventBase, int* errorBase);
    [LibraryImport(Lib)] public static partial int XRRQueryVersion(nint display, int* major, int* minor);
    [LibraryImport(Lib)] public static partial byte* XRRGetMonitors(nint display, nint window, int getActive, int* nmonitors);
    [LibraryImport(Lib)] public static partial void XRRFreeMonitors(byte* monitors);
    [LibraryImport(Lib)] public static partial byte* XRRGetScreenResourcesCurrent(nint display, nint window);
    [LibraryImport(Lib)] public static partial void XRRFreeScreenResources(byte* resources);
    [LibraryImport(Lib)] public static partial byte* XRRGetOutputInfo(nint display, byte* resources, nint output);
    [LibraryImport(Lib)] public static partial void XRRFreeOutputInfo(byte* info);
    [LibraryImport(Lib)] public static partial byte* XRRGetCrtcInfo(nint display, byte* resources, nint crtc);
    [LibraryImport(Lib)] public static partial void XRRFreeCrtcInfo(byte* info);
    [LibraryImport(Lib)] public static partial nint XRRGetOutputPrimary(nint display, nint window);
    // lane L4: change notifications (RRScreenChangeNotify / RRNotify) for IPlatform.OnDisplaysChanged
    [LibraryImport(Lib)] public static partial void XRRSelectInput(nint display, nint window, int mask);
    [LibraryImport(Lib)] public static partial int XRRUpdateConfiguration(void* ev);
}
