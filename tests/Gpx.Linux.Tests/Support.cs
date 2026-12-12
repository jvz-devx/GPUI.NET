using System.Diagnostics;
using System.Text;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Linux.Tests;

/// <summary>Skip helpers: Linux-only and display-only tests register as SKIP with the reason elsewhere.</summary>
static class Env
{
    internal sealed class Override : IDisposable
    {
        readonly string _name;
        readonly string? _previous;

        internal Override(string name, string? value)
        {
            _name = name;
            _previous = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(_name, _previous);
    }

    [SupportedOSPlatformGuard("linux")]
    public static bool IsLinux => OperatingSystem.IsLinux();
    public static bool HasDisplay => OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
        && LinuxBackendSelection.Select(Environment.GetEnvironmentVariable, () => WaylandNative.IsAvailable) == LinuxBackend.X11;
    public static bool HasXdotool => IsLinux && Which("xdotool") is not null;
    /// <summary>The display is a known Xvfb with the configuration the exact display asserts expect (scripts/linux: 1280x1024 screen 0,
    /// GPX_TEST_X_SCREENS screens, no window manager). GPX_TEST_XVFB=1 / 0 says so explicitly; unset, a display started by xvfb-run
    /// (its XAUTHORITY file lives in an xvfb-run.* temp directory) counts as known. On a real desktop the display tests assert only
    /// invariants.</summary>
    public static bool KnownXvfb => Environment.GetEnvironmentVariable("GPX_TEST_XVFB") switch
    {
        "1" => true,
        "0" => false,
        _ => (Environment.GetEnvironmentVariable("XAUTHORITY") ?? "").Contains("xvfb-run.", StringComparison.Ordinal),
    };
    public static string? Which(string tool)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':'))
            if (dir.Length > 0 && File.Exists(Path.Combine(dir, tool))) return Path.Combine(dir, tool);
        return null;
    }
    [SupportedOSPlatform("linux")]
    internal static unsafe bool Readable(int fd, int timeoutMs)
    {
        var f = new LibC.PollFd { fd = fd, events = LibC.POLLIN };
        return LibC.poll(&f, 1, timeoutMs) == 1 && (f.revents & LibC.POLLIN) != 0;
    }

    // Probe libwayland at execution time. Listing tests must not load a native library.
    public static void SocketTest(this TestRegistry t, string name, Action? body, string reason = "requires Linux libwayland-client") =>
        t.Test(name, () =>
        {
            if (!IsLinux || !WaylandNative.IsAvailable) throw new TestSkippedException(reason);
            (body ?? throw new ArgumentNullException(nameof(body)))();
        });

    public static void LinuxTest(this TestRegistry t, string name, Action? body)
    {
        if (!IsLinux) t.Skip(name, "Linux only");
        else t.Test(name, body ?? throw new ArgumentNullException(nameof(body)));
    }
    public static void DesktopTest(this TestRegistry t, string name, Action? body)
    {
        if (!OperatingSystem.IsLinux()) { t.Skip(name, "Linux only"); return; }
        bool wayland = !string.Equals(Environment.GetEnvironmentVariable("GPX_LINUX_BACKEND"), "x11", StringComparison.OrdinalIgnoreCase)
            && (LinuxBackendSelection.TrySocket(Environment.GetEnvironmentVariable("WAYLAND_SOCKET"), out _) ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))) && WaylandNative.IsAvailable;
        if (wayland || HasDisplay) t.Test(name, body ?? throw new ArgumentNullException(nameof(body)));
        else t.Skip(name, "requires Wayland or X11");
    }
    public static void DisplayTest(this TestRegistry t, string name, Action? body)
    {
        if (!IsLinux) t.Skip(name, "Linux only");
        else if (!HasDisplay) t.Skip(name, "no DISPLAY (run under xvfb-run)");
        else t.Test(name, body ?? throw new ArgumentNullException(nameof(body)));
    }
}

/// <summary>Runs xdotool against our own Xvfb display (synthetic input through XTEST, targeted at our window id).</summary>
[SupportedOSPlatform("linux")]
static class Xdo
{
    public static int Calls { get; private set; }
    public static void Run(params string[] args)
    {
        var psi = new ProcessStartInfo("xdotool") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("xdotool did not start");
        if (!p.WaitForExit(5000)) { p.Kill(); throw new TimeoutException("xdotool " + string.Join(' ', args)); }
        Calls++;
        if (p.ExitCode != 0) throw new InvalidOperationException($"xdotool {string.Join(' ', args)} exited {p.ExitCode}: {p.StandardError.ReadToEnd()}");
    }
    public static void Click(X11Window w, float x, float y, int button = 1, int repeat = 1)
    {
        float s = w.ScaleFactor;
        Run("mousemove", "--window", w.XWindow.ToString(), ((int)(x * s)).ToString(), ((int)(y * s)).ToString());
        if (repeat == 1) Run("click", button.ToString());
        else Run("click", "--repeat", repeat.ToString(), "--delay", "60", button.ToString());
    }
    public static void Key(X11Window w, string keys)
    {
        Run("windowfocus", "--sync", w.XWindow.ToString());
        Run(["key", "--delay", "20", .. keys.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);
    }
}

/// <summary>Collects measurements for results/linux/*.json (GPX_LINUX_REPORT).</summary>
static class Report
{
    static readonly List<KeyValuePair<string, string>> s_items = [];
    public static void Add(string key, object value) { lock (s_items) s_items.Add(new(key, Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "")); Console.WriteLine($"report {key} = {value}"); }
    public static string EnvironmentJson() => LinuxEnvironment.Json();
    public static void Flush()
    {
        var path = Environment.GetEnvironmentVariable("GPX_LINUX_REPORT");
        if (string.IsNullOrEmpty(path)) return;
        var sb = new StringBuilder("{\"label\":\"RC SDK, test-only, not for distribution\",\"environment\":");
        sb.Append(EnvironmentJson()).Append(",\"measurements\":{");
        lock (s_items)
            for (int i = 0; i < s_items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(JsonText.Quote(s_items[i].Key)).Append(':').Append(JsonText.Quote(s_items[i].Value));
            }
        sb.Append("}}");
        File.WriteAllText(path, sb.ToString());
    }
}

static class Pixels
{
    public static Rgba At(RgbaImage img, int x, int y) => img.GetPixel(Math.Clamp(x, 0, img.Width - 1), Math.Clamp(y, 0, img.Height - 1));
    public static bool Near(Rgba a, Rgba b, float tol = 0.06f) =>
        MathF.Abs(a.R - b.R) <= tol && MathF.Abs(a.G - b.G) <= tol && MathF.Abs(a.B - b.B) <= tol;
    public static string Hex(Rgba c) => $"#{(int)MathF.Round(c.R * 255):x2}{(int)MathF.Round(c.G * 255):x2}{(int)MathF.Round(c.B * 255):x2}";
    /// <summary>Pixels in the rectangle whose luminance exceeds the threshold.</summary>
    public static int Bright(RgbaImage img, int x0, int y0, int w, int h, float threshold = 0.6f)
    {
        int n = 0;
        for (int y = Math.Max(0, y0); y < Math.Min(img.Height, y0 + h); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(img.Width, x0 + w); x++)
            {
                var c = img.GetPixel(x, y);
                if (0.299f * c.R + 0.587f * c.G + 0.114f * c.B > threshold) n++;
            }
        return n;
    }
    public static Scene QuadScene(IntSize size, Rgba clear, Bounds quad, Rgba color, float scale = 1)
    {
        var s = new Scene { ViewportSize = size, ScaleFactor = scale, ClearColor = clear };
        s.Insert(new Quad
        {
            Bounds = quad, ContentMask = new Bounds(0, 0, size.Width, size.Height),
            Background = new Background(BackgroundKind.Solid, 0, color, 0, color, 1),
        });
        return s;
    }
}
