// Cursor themes for X11 (lane L1). Behaviour as upstream gpui_linux (x11/client.rs get_cursor_icon + platform.rs
// cursor_style_to_icon_names): every CursorStyle has a list of cursor names (CSS names first, legacy X names after), tried in
// order against the user's Xcursor theme. Theme and size follow libXcursor's documented rules (XCURSOR_THEME / XCURSOR_SIZE,
// then the Xcursor.theme / Xcursor.size resources, then Xft.dpi * 16 / 72, then the smaller screen side / 48); the theme directory
// search (XCURSOR_PATH or its default, index.theme Inherits=) is done here too, so diagnostics can say which file a cursor came from.
// When no theme cursor exists (or libXcursor is missing), the X core cursor font shape is used. Not upstream code.
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

/// <summary>Resolved Xcursor theme and size, with where each came from.</summary>
public sealed record XcursorSettings(string Theme, int Size, string ThemeSource, string SizeSource);

/// <summary>Pure (OS-independent) cursor theme rules: settings resolution, theme directory search, names per style, core fallback.</summary>
public static class XcursorTheme
{
    /// <summary>Name upstream falls back to for the default arrow.</summary>
    public const string DefaultName = "left_ptr";

    /// <summary>Theme: XCURSOR_THEME, else the Xcursor.theme resource, else "default". Size: XCURSOR_SIZE, else Xcursor.size, else
    /// Xft.dpi × 16 / 72, else min(screen width, height) / 48 (libXcursor's rules).</summary>
    public static XcursorSettings Resolve(Func<string, string?> env, string? resources, int screenWidthPx, int screenHeightPx)
    {
        string theme, themeSrc;
        if (env("XCURSOR_THEME") is { Length: > 0 } t) { theme = t; themeSrc = "XCURSOR_THEME"; }
        else if (Resource(resources, "Xcursor.theme") is { Length: > 0 } rt) { theme = rt; themeSrc = "Xcursor.theme"; }
        else { theme = "default"; themeSrc = "default"; }

        int size; string sizeSrc;
        if (PositiveInt(env("XCURSOR_SIZE")) is { } es) { size = es; sizeSrc = "XCURSOR_SIZE"; }
        else if (PositiveInt(Resource(resources, "Xcursor.size")) is { } rs) { size = rs; sizeSrc = "Xcursor.size"; }
        else if (double.TryParse(Resource(resources, "Xft.dpi"), NumberStyles.Float, CultureInfo.InvariantCulture, out var dpi) && dpi > 0)
        { size = (int)(dpi * 16 / 72); sizeSrc = "Xft.dpi"; }
        else if (Math.Min(screenWidthPx, screenHeightPx) is > 0 and var dim) { size = dim / 48; sizeSrc = "screen"; }
        else { size = 24; sizeSrc = "default"; }
        if (size <= 0) size = 24;
        return new XcursorSettings(theme, size, themeSrc, sizeSrc);
    }

    static int? PositiveInt(string? s) => int.TryParse(s?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;

    /// <summary>Value of a resource in an X resource database string ("name:\tvalue" lines, the RESOURCE_MANAGER property).</summary>
    public static string? Resource(string? db, string name)
    {
        if (db is null) return null;
        string? found = null;
        foreach (var raw in db.Split('\n'))
        {
            var line = raw.Trim();
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            if (line[..colon].Trim() == name) found = line[(colon + 1)..].Trim();
        }
        return found;
    }

    /// <summary>Icon directories searched for themes: XCURSOR_PATH (colon separated, ~ expanded), else libXcursor's default
    /// ($XDG_DATA_HOME/icons or ~/.local/share/icons, ~/.icons, /usr/share/icons, /usr/share/pixmaps).</summary>
    public static IReadOnlyList<string> SearchPath(Func<string, string?> env)
    {
        string home = env("HOME") ?? "";
        string Expand(string p) => p.StartsWith('~') ? home + p[1..] : p;
        if (env("XCURSOR_PATH") is { Length: > 0 } custom)
            return custom.Split(':', StringSplitOptions.RemoveEmptyEntries).Select(Expand).ToArray();
        var dataHome = env("XDG_DATA_HOME") is { Length: > 0 } x ? x : home + "/.local/share";
        return [dataHome + "/icons", home + "/.icons", "/usr/share/icons", "/usr/share/pixmaps"];
    }

    /// <summary>Finds the cursor file for name in theme: dir/theme/cursors/name in every search directory, then the themes listed in
    /// Inherits= of the theme's index.theme (depth-first, cycles ignored). Null when no theme provides it.</summary>
    public static string? FindCursorFile(string theme, string name, IReadOnlyList<string> dirs, Func<string, bool> exists, Func<string, string?> readText) =>
        Find(theme, name, dirs, exists, readText, new HashSet<string>(StringComparer.Ordinal), 0);

    static string? Find(string theme, string name, IReadOnlyList<string> dirs, Func<string, bool> exists, Func<string, string?> readText, HashSet<string> seen, int depth)
    {
        if (depth > 16 || !seen.Add(theme)) return null;
        foreach (var d in dirs)
        {
            var f = d + "/" + theme + "/cursors/" + name;
            if (exists(f)) return f;
        }
        foreach (var parent in Inherits(theme, dirs, readText))
            if (Find(parent, name, dirs, exists, readText, seen, depth + 1) is { } hit) return hit;
        return null;
    }

    /// <summary>Inherits= list from the first index.theme of the theme found in the search directories.</summary>
    public static IReadOnlyList<string> Inherits(string theme, IReadOnlyList<string> dirs, Func<string, string?> readText)
    {
        foreach (var d in dirs)
        {
            if (readText(d + "/" + theme + "/index.theme") is not { } text) continue;
            bool inSection = false;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith('[')) { inSection = line == "[Icon Theme]"; continue; }
                if (!inSection || !line.StartsWith("Inherits", StringComparison.Ordinal)) continue;
                int eq = line.IndexOf('=');
                if (eq < 0 || line[..eq].Trim() != "Inherits") continue;
                return line[(eq + 1)..].Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
            return [];
        }
        return [];
    }

    /// <summary>Cursor names tried for a style, in order (same names and order as upstream gpui_linux cursor_style_to_icon_names).</summary>
    public static IReadOnlyList<string> Names(CursorStyle style) => style switch
    {
        CursorStyle.Arrow => [DefaultName],
        CursorStyle.IBeam => ["text", "xterm"],
        CursorStyle.Crosshair => ["crosshair", "cross"],
        CursorStyle.ClosedHand => ["closedhand", "grabbing", "hand2"],
        CursorStyle.OpenHand => ["openhand", "grab", "hand1"],
        CursorStyle.PointingHand => ["pointer", "hand", "hand2"],
        CursorStyle.ResizeLeft => ["w-resize", "left_side"],
        CursorStyle.ResizeRight => ["e-resize", "right_side"],
        CursorStyle.ResizeLeftRight => ["ew-resize", "sb_h_double_arrow"],
        CursorStyle.ResizeUp => ["n-resize", "top_side"],
        CursorStyle.ResizeDown => ["s-resize", "bottom_side"],
        CursorStyle.ResizeUpDown => ["sb_v_double_arrow", "ns-resize"],
        CursorStyle.ResizeUpLeftDownRight => ["size_fdiag", "bd_double_arrow", "nwse-resize"],
        CursorStyle.ResizeUpRightDownLeft => ["size_bdiag", "nesw-resize", "fd_double_arrow"],
        CursorStyle.ResizeColumn => ["col-resize", "sb_h_double_arrow"],
        CursorStyle.ResizeRow => ["row-resize", "sb_v_double_arrow"],
        CursorStyle.IBeamCursorForVerticalLayout => ["vertical-text"],
        CursorStyle.OperationNotAllowed => ["not-allowed", "crossed_circle"],
        CursorStyle.DragLink => ["alias"],
        CursorStyle.DragCopy => ["copy"],
        CursorStyle.ContextualMenu => ["context-menu"],
        _ => [DefaultName],
    };

    /// <summary>X core cursor font shape (cursorfont.h) used when no theme cursor exists.</summary>
    public static uint CoreShape(CursorStyle style) => style switch
    {
        CursorStyle.IBeam or CursorStyle.IBeamCursorForVerticalLayout => 152, // XC_xterm
        CursorStyle.PointingHand => 60,                                           // XC_hand2
        CursorStyle.ClosedHand => 52,                                             // XC_fleur
        CursorStyle.OpenHand => 58,                                               // XC_hand1
        CursorStyle.ResizeLeftRight or CursorStyle.ResizeColumn => 108,           // XC_sb_h_double_arrow
        CursorStyle.ResizeUpDown or CursorStyle.ResizeRow => 116,                 // XC_sb_v_double_arrow
        CursorStyle.OperationNotAllowed => 0,                                     // XC_X_cursor
        CursorStyle.Crosshair => 34,                                              // XC_crosshair
        CursorStyle.ResizeLeft => 70,                                             // XC_left_side
        CursorStyle.ResizeRight => 96,                                            // XC_right_side
        CursorStyle.ResizeUp => 138,                                              // XC_top_side
        CursorStyle.ResizeDown => 16,                                             // XC_bottom_side
        CursorStyle.ResizeUpLeftDownRight => 134,                                 // XC_top_left_corner
        CursorStyle.ResizeUpRightDownLeft => 136,                                 // XC_top_right_corner
        CursorStyle.DragCopy => 90,                                               // XC_plus
        _ => 68,                                                                  // XC_left_ptr (Arrow, DragLink, ContextualMenu)
    };
}

/// <summary>libXcursor (dlopen'ed by soname at first use; optional: without it every cursor is a core font cursor).</summary>
[SupportedOSPlatform("linux")]
internal static unsafe partial class Xcursor
{
    const string Lib = "libXcursor.so.1";
    [LibraryImport(Lib)] public static partial int XcursorSetTheme(nint display, byte* theme);
    [LibraryImport(Lib)] public static partial int XcursorSetDefaultSize(nint display, int size);
    [LibraryImport(Lib)] public static partial nint XcursorLibraryLoadCursor(nint display, byte* name);
    [LibraryImport(Lib)] public static partial nint XcursorFilenameLoadCursor(nint display, byte* file);
}

/// <summary>Loads and caches one X cursor per style for a display.</summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class X11CursorCache(nint display, int screen) : IDisposable
{
    readonly Dictionary<CursorStyle, nint> _cursors = new();
    readonly Dictionary<CursorStyle, string> _sources = new();
    XcursorSettings? _settings;
    IReadOnlyList<string> _dirs = [];
    bool _libXcursor;
    public string? LibXcursorError { get; private set; }

    public XcursorSettings Settings => _settings ?? Init();

    XcursorSettings Init()
    {
        var res = Utf8Z.Read(X.XResourceManagerString(display));
        var s = XcursorTheme.Resolve(Environment.GetEnvironmentVariable, res, X.XDisplayWidth(display, screen), X.XDisplayHeight(display, screen));
        _dirs = XcursorTheme.SearchPath(Environment.GetEnvironmentVariable);
        try
        {
            var z = new Utf8Z(s.Theme);
            fixed (byte* p = z.Bytes) Xcursor.XcursorSetTheme(display, p);
            Xcursor.XcursorSetDefaultSize(display, s.Size);
            _libXcursor = true;
        }
        catch (DllNotFoundException e) { LibXcursorError = e.Message; }
        catch (EntryPointNotFoundException e) { LibXcursorError = e.Message; }
        _settings = s;
        return s;
    }

    /// <summary>Where the cursor of a style came from: "theme &lt;file&gt;", "libXcursor &lt;name&gt;" or "core &lt;shape&gt; (…)".</summary>
    public string SourceOf(CursorStyle style) { Get(style); return _sources[style]; }

    public nint Get(CursorStyle style)
    {
        if (_cursors.TryGetValue(style, out var c)) return c;
        var s = Settings;
        string? why = null;
        if (_libXcursor)
        {
            foreach (var name in XcursorTheme.Names(style))
            {
                var path = XcursorTheme.FindCursorFile(s.Theme, name, _dirs, File.Exists, ReadText);
                if (path is not null)
                {
                    var z = new Utf8Z(path);
                    fixed (byte* p = z.Bytes) c = Xcursor.XcursorFilenameLoadCursor(display, p);
                    if (c != 0) { Remember(style, c, "theme " + path); return c; }
                }
                var nz = new Utf8Z(name);
                fixed (byte* p = nz.Bytes) c = Xcursor.XcursorLibraryLoadCursor(display, p);
                if (c != 0) { Remember(style, c, "libXcursor " + name); return c; }
            }
            why = $"theme \"{s.Theme}\" has none of [{string.Join(", ", XcursorTheme.Names(style))}]";
        }
        else why = "libXcursor unavailable: " + LibXcursorError;
        uint shape = XcursorTheme.CoreShape(style);
        c = X.XCreateFontCursor(display, shape);
        Remember(style, c, $"core {shape} ({why})");
        return c;
    }

    void Remember(CursorStyle style, nint c, string source) { _cursors[style] = c; _sources[style] = source; }

    static string? ReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        foreach (var c in _cursors.Values) X.XFreeCursor(display, c);
        _cursors.Clear();
    }
}
