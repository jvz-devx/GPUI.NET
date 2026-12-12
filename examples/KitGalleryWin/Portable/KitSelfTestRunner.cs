// KitGallery self-test evidence and exit codes on Windows, Linux and headless (linked into each host); the platform-neutral
// counterpart of the macOS-only examples/Shared/SelfTestRunner.cs.
// Exit codes: 0 every check passed; 1 a check failed or the soft deadline hit; 3 fatal error (platform or window could not start);
// 4 hard watchdog (the UI thread stopped responding: partial evidence written, process exited).
using System.Runtime.InteropServices;
using System.Text.Json;
using Gpx;
using Gpx.Examples;

namespace KitGalleryExample;

sealed class KitSelfTestRunner : SelfTestSession
{
    internal override bool Portable => true;
    readonly string _platform;
    readonly DateTime _startedUtc = DateTime.UtcNow;
    readonly List<(string Key, string Value)> _facts = [];
    string _driver = "", _injection = "";
    public TimeSpan Timeout { get; }

    // --out DIR (or GPX_SELFTEST_OUT; default artifacts/selftest/<app>), --timeout SECONDS (default 90, 20..600). A hard watchdog
    // starts right away: Timeout + 20 s after start it writes what it has and exits with 4.
    public KitSelfTestRunner(string app, string platform, string[] args) : base(app, args)
    {
        _platform = platform;
        double secs = 90;
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--timeout" && double.TryParse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture, out var s)) secs = Math.Clamp(s, 20, 600);
        Timeout = TimeSpan.FromSeconds(secs);
        Fact("os", RuntimeInformation.OSDescription + " " + RuntimeInformation.OSArchitecture);
        Fact("process", $"pid {Environment.ProcessId}, {(IsNativeAot() ? "Native AOT" : "JIT")}, .NET {Environment.Version}");
        foreach (var k in new[] { "GPX_RENDERER", "GPX_NO_ACTIVATE", "GPX_LINUX_IME", "GPX_X11_SCALE_FACTOR", "DISPLAY", "WAYLAND_DISPLAY" })
            if (Environment.GetEnvironmentVariable(k) is { } v) Fact("env_" + k, v);
        new Thread(() =>
        {
            Thread.Sleep(Timeout + TimeSpan.FromSeconds(20));
            lock (Gate) { if (Finished) return; FatalError ??= $"hard watchdog: the self-test did not finish within {(Timeout + TimeSpan.FromSeconds(20)).TotalSeconds:F0} s"; Finished = true; ExitCode = 4; }
            TryWrite(); Console.Error.WriteLine("[selftest] " + FatalError); Environment.Exit(4);
        }) { IsBackground = true, Name = "kitgallery-selftest-watchdog" }.Start();
    }

    // Native AOT JIT-compiles nothing; IsDynamicCodeSupported is also false in the JIT build of a PublishAot=true app.
    static bool IsNativeAot() => System.Runtime.JitInfo.GetCompiledMethodCount() == 0;

    public void Driver(IKitDriver d) { _driver = d.Name; _injection = d.Injection; }
    public void Fact(string key, string? value) { lock (Gate) _facts.Add((key, value ?? "")); }

    // Listed under "not_checked"; neither a pass nor a failure.
    public void NotChecked(string name, string reason) => Unavailable(name, reason);

    // Evidence is written with exit code 3.
    public void Fatal(string where, Exception? e)
    {
        lock (Gate) { if (Finished) return; FatalError = $"{where}: {e?.GetType().Name}: {e?.Message}"; }
        Console.Error.WriteLine("[selftest] FATAL " + FatalError + Environment.NewLine + e);
        lock (Gate) { Finished = true; ExitCode = 3; }
        TryWrite();
    }

    // Runs body on the UI thread. A soft deadline (Timeout) records a failed "timeout" step and quits; the hard watchdog covers
    // a blocked UI thread.
    public void Start(App cx, Func<App, Task> body) => Run(cx, body, Timeout, fire =>
    {
        new Thread(() =>
        {
            Thread.Sleep(Timeout);
            fire();
        }) { IsBackground = true, Name = "kitgallery-selftest-deadline" }.Start();
    });

    protected override void WriteHeader(Utf8JsonWriter w)
    {
        w.WriteNumber("exit_code", ExitCode);
        w.WriteString("platform", _platform); w.WriteString("driver", _driver); w.WriteString("injection", _injection);
        w.WriteString("pasteboard", Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME") ?? "(none)");
        w.WriteString("startedUtc", _startedUtc.ToString("O"));
        w.WriteNumber("elapsedMs", Math.Round(Clock.Elapsed.TotalMilliseconds, 1));
        if (FatalError is not null) w.WriteString("fatal", FatalError); else w.WriteNull("fatal");
        w.WriteStartObject("facts");
        foreach (var (k, v) in _facts) w.WriteString(k, v);
        w.WriteEndObject();
        w.WriteNumber("passed", Passed); w.WriteNumber("failed", Total - Passed);
    }
}
