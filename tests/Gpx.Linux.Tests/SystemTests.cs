using System.Diagnostics;
using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.DBus;
using Gpx.Platform.Linux.Interop;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>IPlatformBackend.OpenWithSystem (xdg-open, upstream gpui_linux platform.rs open_with_system), OnDisplaysChange (RandR change
/// notifications) and PowerMode / OnPowerModeChange (power-profiles-daemon, upstream power.rs) @7c643f45. Portable tests run on every OS:
/// nothing is opened (the launcher is a seam; the one real launch runs `true`), no display setting is changed (RandR events are sent to
/// ourselves), and the power-profiles daemon is the in-process fake bus. DisplayTests drive the same paths through a live LinuxPlatform.</summary>
static class SystemTests
{
    const string Modern = "org.freedesktop.UPower.PowerProfiles", ModernPath = "/org/freedesktop/UPower/PowerProfiles";
    const string Legacy = "net.hadess.PowerProfiles", LegacyPath = "/net/hadess/PowerProfiles";

    public static void Register(TestRegistry t) => t.Group("system", t =>
    {
        // ---- open_with_system ----------------------------------------------------------------------------------------------------
        t.Test("open/xdg-open start info: program, the path as the only argument (no shell), DISPLAY of the connection", () =>
        {
            var psi = XdgOpen.StartInfo("/tmp/a b; rm -rf x'.txt", ":7");
            Assert.Equal("xdg-open", psi.FileName);
            Assert.SequenceEqual(new[] { "/tmp/a b; rm -rf x'.txt" }, psi.ArgumentList.ToArray(), "one argument, passed verbatim");
            Assert.Equal("", psi.Arguments, "no argument string for a shell to split");
            Assert.False(psi.UseShellExecute, "no shell");
            Assert.Equal(":7", psi.Environment["DISPLAY"]);
            Assert.False(psi.RedirectStandardOutput || psi.RedirectStandardError || psi.RedirectStandardInput, "stdio inherited as upstream");
            var noDisplay = XdgOpen.StartInfo("/x", null);
            Assert.Equal(Environment.GetEnvironmentVariable("DISPLAY"), noDisplay.Environment.TryGetValue("DISPLAY", out var d) ? d : null, "inherited when unknown");
        });
        t.Test("open/Launch runs the launcher once, off the calling thread, with the exact call; a throwing launcher is logged, not thrown", () =>
        {
            int caller = Environment.CurrentManagedThreadId;
            var calls = new List<(string File, string[] Args, string? Display, int Tid)>();
            var task = XdgOpen.Launch("/home/u/report.pdf", ":3", psi =>
            {
                lock (calls) calls.Add((psi.FileName, psi.ArgumentList.ToArray(), psi.Environment["DISPLAY"], Environment.CurrentManagedThreadId));
                return 0;
            });
            Assert.True(task.Wait(5000), "launch finished");
            Assert.Equal(0, task.Result);
            Assert.Equal(1, calls.Count);
            Assert.Equal("xdg-open", calls[0].File);
            Assert.SequenceEqual(new[] { "/home/u/report.pdf" }, calls[0].Args);
            Assert.Equal(":3", calls[0].Display);
            Assert.True(calls[0].Tid != caller, "xdg-open runs on a background thread (upstream: background executor)");
            var failing = XdgOpen.Launch("/x", null, _ => throw new InvalidOperationException("boom"));
            Assert.True(failing.Wait(5000));
            Assert.Null(failing.Result, "failure gives null, not an exception");
        });
        t.Test("open/the real launcher on an inert program returns its exit code; a missing program returns null (nothing is opened)", () =>
        {
            // Provably inert: `true` and `false` take no input and touch nothing; the missing program never starts.
            Assert.Equal(0, XdgOpen.Run(new ProcessStartInfo("true") { UseShellExecute = false }));
            Assert.Equal(1, XdgOpen.Run(new ProcessStartInfo("false") { UseShellExecute = false }));
            Assert.Null(XdgOpen.Run(new ProcessStartInfo("gpx-no-such-program-" + Environment.ProcessId) { UseShellExecute = false }));
        });
        t.DesktopTest("open/OpenWithSystem on a live platform: App.OpenWithSystem → xdg-open <path> with this DISPLAY, off the UI thread (fake launcher)", () =>
        {
            if (OperatingSystem.IsLinux()) LiveOpen();
        });

        // ---- display changes -----------------------------------------------------------------------------------------------------
        t.Test("displays/RandR change events: base+0 screen change and base+1 notify count, nothing else; no RandR (base 0) never counts", () =>
        {
            const int b = 89; // a typical RandR event base
            Assert.True(X11RandREvents.IsChangeEvent(b, b), "RRScreenChangeNotify");
            Assert.True(X11RandREvents.IsChangeEvent(b + 1, b), "RRNotify (CRTC / output / property change)");
            foreach (int other in new[] { b - 1, b + 2, 22 /*ConfigureNotify*/, 35 /*GenericEvent*/, 0 })
                Assert.False(X11RandREvents.IsChangeEvent(other, b), "type " + other);
            Assert.False(X11RandREvents.IsChangeEvent(0, 0), "no RandR");
            Assert.False(X11RandREvents.IsChangeEvent(1, 0), "no RandR");
            Assert.Equal(7, X11RandREvents.ChangeNotifyMask, "screen + CRTC + output change masks (randr.h)");
        });
        t.DisplayTest("displays/RandR change notifications sent to ourselves reach OnDisplaysChange on the UI thread, once per batch; Displays unchanged", () =>
        {
            if (OperatingSystem.IsLinux()) LiveDisplays();
        });

        // ---- power mode ----------------------------------------------------------------------------------------------------------
        t.Test("power/profile names map as upstream without guessing", () =>
        {
            Assert.Equal(PowerMode.LowPower, PowerProfiles.ModeFromProfile("power-saver"));
            Assert.Equal(PowerMode.Balanced, PowerProfiles.ModeFromProfile("balanced"));
            Assert.Equal(PowerMode.HighPower, PowerProfiles.ModeFromProfile("performance"));
            foreach (var other in new[] { "custom", "", "Performance", null }) Assert.Equal(PowerMode.Unknown, PowerProfiles.ModeFromProfile(other), other ?? "null");
            Assert.Equal(Modern, PowerProfiles.Services[0].Service, "the UPower name (daemon 0.20+) is asked first");
            Assert.Equal(Legacy, PowerProfiles.Services[1].Service);
        });
        t.Test("power/system bus address: DBUS_SYSTEM_BUS_ADDRESS, else the specification default", () =>
        {
            Assert.Equal("unix:path=/run/x", PowerProfiles.SystemBusAddress(n => n == "DBUS_SYSTEM_BUS_ADDRESS" ? "unix:path=/run/x" : null));
            Assert.Equal("unix:path=/var/run/dbus/system_bus_socket", PowerProfiles.SystemBusAddress(_ => null));
            Assert.Equal("unix:path=/var/run/dbus/system_bus_socket", PowerProfiles.SystemBusAddress(_ => " "));
        });
        t.Test("power/fake daemon: modes, service loss and restart, both names, modern name preferred (upstream monitors_profiles_and_service_restarts)", () =>
        {
            using var bus = FakeBus.Start(out var c);
            var daemon = new FakeDaemon(bus);
            var seen = new Recorder();
            using var monitor = new PowerProfilesMonitor(c, seen.Add);
            monitor.Start();
            seen.Expect(PowerMode.Unknown, "first read without a daemon reports Unknown");
            foreach (var r in new[] { "PropertiesChanged", "NameOwnerChanged" })
                foreach (var (svc, path) in new[] { (Modern, ModernPath), (Legacy, LegacyPath) })
                    Assert.True(bus.Matches.Any(m => m.Contains("member='" + r + "'") && m.Contains("arg0='" + svc + "'")
                        && (r == "NameOwnerChanged" ? m.Contains("sender='org.freedesktop.DBus'") : m.Contains("path='" + path + "'"))),
                        r + " watched for " + svc + ": " + string.Join(" | ", bus.Matches));
            foreach (var (svc, path) in new[] { (Modern, ModernPath), (Legacy, LegacyPath) })
            {
                daemon.Own(svc, "balanced"); seen.Expect(PowerMode.Balanced, svc + " appears");
                foreach (var (profile, mode) in new[] { ("power-saver", PowerMode.LowPower), ("performance", PowerMode.HighPower), ("custom", PowerMode.Unknown), ("balanced", PowerMode.Balanced) })
                { daemon.Change(svc, path, profile); seen.Expect(mode, svc + " " + profile); }
                daemon.Release(svc); seen.Expect(PowerMode.Unknown, svc + " leaves");
                daemon.Own(svc, "balanced"); seen.Expect(PowerMode.Balanced, svc + " restarts");
                daemon.Release(svc); seen.Expect(PowerMode.Unknown, svc + " leaves again");
            }
            daemon.Own(Legacy, "power-saver"); seen.Expect(PowerMode.LowPower, "legacy only");
            daemon.Own(Modern, "performance"); seen.Expect(PowerMode.HighPower, "modern preferred over legacy");
            daemon.Release(Modern); seen.Expect(PowerMode.LowPower, "back to legacy");
            daemon.Release(Legacy); seen.Expect(PowerMode.Unknown, "none");
            seen.NoMore();
            Assert.True(daemon.Gets > 0 && daemon.Gets == daemon.GetsTo(Modern) + daemon.GetsTo(Legacy), "only Properties.Get ActiveProfile calls");
        });
        t.Test("power/an unchanged mode reports nothing; a signal for another path or property interface is ignored", () =>
        {
            using var bus = FakeBus.Start(out var c);
            var daemon = new FakeDaemon(bus);
            daemon.Own(Modern, "balanced", emit: false);
            var seen = new Recorder();
            using var monitor = new PowerProfilesMonitor(c, seen.Add);
            monitor.Start();
            seen.Expect(PowerMode.Balanced, "first read");
            int reads = monitor.Reads;
            daemon.Change(Modern, ModernPath, "balanced");
            Assert.True(SpinWait.SpinUntil(() => monitor.Reads > reads, 3000), "re-read on PropertiesChanged");
            bus.Emit(DBusMessage.Signal("/elsewhere", PowerProfiles.PropertiesInterface, "PropertiesChanged", "sa{sv}as", Modern,
                new Dictionary<string, DBusVariant> { ["ActiveProfile"] = DBusVariant.Of("performance") }, Array.Empty<string>()));
            Thread.Sleep(150);
            seen.NoMore();
            Assert.True(monitor.LastSource.Contains("ActiveProfile=balanced"), monitor.LastSource);
        });
        t.Test("power/the bus connection closing reports Unknown; Dispose stops reports and removes the matches", () =>
        {
            using (var bus = FakeBus.Start(out var c))
            {
                var daemon = new FakeDaemon(bus);
                daemon.Own(Modern, "performance", emit: false);
                var seen = new Recorder();
                using var monitor = new PowerProfilesMonitor(c, seen.Add);
                monitor.Start();
                seen.Expect(PowerMode.HighPower, "first read");
                bus.Dispose();
                seen.Expect(PowerMode.Unknown, "streams closed → Unknown (upstream)");
                seen.NoMore();
                c.Dispose();
            }
            using var bus2 = FakeBus.Start(out var c2);
            var daemon2 = new FakeDaemon(bus2);
            daemon2.Own(Modern, "performance", emit: false);
            var seen2 = new Recorder();
            var monitor2 = new PowerProfilesMonitor(c2, seen2.Add);
            monitor2.Start();
            seen2.Expect(PowerMode.HighPower, "first read");
            monitor2.Dispose();
            Assert.True(SpinWait.SpinUntil(() => { lock (bus2.Removed) return bus2.Removed.Count >= 4; }, 3000), "RemoveMatch for the 4 rules: " + string.Join(" | ", bus2.Removed));
            daemon2.Change(Modern, ModernPath, "power-saver");
            Thread.Sleep(150);
            seen2.NoMore();
            Assert.Equal(0, c2.SubscriptionCount);
        });
        t.LinuxTest("power/real system bus (read-only: AddMatch + Properties.Get): the first report arrives and names its source", () =>
        {
            using var c = BusPrerequisites.Connect(PowerProfiles.SystemBusAddress(), "system");
            bool HasOwner(string service)
            {
                var reply = c.Call(DBusMessage.MethodCall(DBusNames.Bus, DBusNames.BusPath, DBusNames.Bus,
                    "NameHasOwner", "s", service), TimeSpan.FromSeconds(3));
                return reply is [bool owns] ? owns : throw new AssertionException("D-Bus NameHasOwner did not return a boolean");
            }
            var preferred = PowerProfiles.Services.FirstOrDefault(service => HasOwner(service.Service));
            if (preferred.Service is null)
                throw new TestSkippedException("no power-profiles-daemon owns either service name");
            using var firstReport = new ManualResetEventSlim();
            using var monitor = new PowerProfilesMonitor(c, _ => firstReport.Set());
            monitor.Start();
            Assert.True(firstReport.Wait(TimeSpan.FromSeconds(5)), "first report within 5 s");
            Console.WriteLine("[l4] power-profiles on the system bus: " + monitor);
            string source = monitor.LastSource;
            Report.Add("power.system_bus.source", source);
            Assert.True(source.StartsWith($"{preferred.Service} {PowerProfiles.ActiveProfile}=", StringComparison.Ordinal),
                $"Expected {preferred.Service} to return a string {PowerProfiles.ActiveProfile}; observed {source}");
        });
        t.DesktopTest("power/live platform: fake system bus → IPlatform.PowerMode and OnPowerModeChange on the UI thread, deduplicated", () =>
        {
            if (OperatingSystem.IsLinux()) LivePower();
        });
    });

    // ---- live (X server) parts -------------------------------------------------------------------------------------------------
    [SupportedOSPlatform("linux")]
    static void LiveOpen()
    {
        using var p = new LinuxPlatform();
        var calls = new List<(string File, string[] Args, string? Display, bool Main)>();
        p.SystemBusFactory = () => throw new IOException("test: no system bus"); // the App's power watch stays off the host's bus
        p.OpenLauncher = psi => { lock (calls) calls.Add((psi.FileName, psi.ArgumentList.ToArray(), psi.Environment.TryGetValue(p.Name == "linux-wayland" ? "WAYLAND_DISPLAY" : "DISPLAY", out var d) ? d : null, p.Dispatcher.IsMainThread)); return 0; };
        var app = Gpx.Application.New(p).App;
        app.OpenWithSystem("/tmp/gpx l4/ünïcode.txt");
        Assert.NotNull(p.LastOpenWithSystem);
        Assert.True(p.RunUntil(() => p.LastOpenWithSystem!.IsCompleted, TimeSpan.FromSeconds(5)), "launch finished");
        Assert.Equal(0, p.LastOpenWithSystem!.GetAwaiter().GetResult());
        Assert.Equal(1, calls.Count);
        Assert.Equal("xdg-open", calls[0].File);
        Assert.SequenceEqual(new[] { "/tmp/gpx l4/ünïcode.txt" }, calls[0].Args);
        Assert.Equal(p.DisplayName, calls[0].Display);
        Assert.False(calls[0].Main, "not on the UI thread");
#pragma warning disable GPX0103 // the test checks the runtime rejection
        Assert.Throws<ArgumentException>(() => app.OpenWithSystem(""));
#pragma warning restore GPX0103
        Assert.Equal(1, calls.Count, "an empty path never reaches the platform");
    }

    [SupportedOSPlatform("linux")]
    static unsafe void LiveDisplays()
    {
        using var p = new LinuxPlatform();
        p.SystemBusFactory = () => throw new IOException("test: no system bus"); // the App below must not watch the host's bus
        IPlatformBackend ip = p;
        var before = p.Displays;
        int reports = 0, offMain = 0;
        ip.OnDisplaysChange(() => { reports++; if (!p.Dispatcher.IsMainThread) offMain++; });
        if (p.RandREventBase == 0) { Console.WriteLine("[l4] server has no RandR: no change events to drive"); return; }
        Assert.True(p.RandREventBase > 0, "RandR change notifications selected");
        int baseEv = p.RandREventBase;
        int w = X.XDisplayWidth(p.Display, p.Screen), h = X.XDisplayHeight(p.Display, p.Screen);
        int mw = X.XDisplayWidthMM(p.Display, p.Screen), mh = X.XDisplayHeightMM(p.Display, p.Screen);
        // Sent to our own clipboard window with an empty mask: X delivers it to the window's creator (us) only, nothing else sees it, and
        // no display setting changes. libXrandr converts the extension event to the wire format (XRREventToWire).
        var target = p.X11!.Clipboard.Window;
        for (int i = 0; i < 3; i++)
        {
            var ev = new XEvent();
            if (i < 2)
            {
                ev.SetI32(0, baseEv + X11RandREvents.RRScreenChangeNotify);
                ev.SetPtr(XOff.Any_window, p.Root);
                ev.SetPtr(X11RandREvents.ScreenChange_root, p.Root);
                ev.SetI32(X11RandREvents.ScreenChange_width, w); ev.SetI32(X11RandREvents.ScreenChange_height, h);
                ev.SetI32(X11RandREvents.ScreenChange_mwidth, mw); ev.SetI32(X11RandREvents.ScreenChange_mheight, mh);
            }
            else
            {
                ev.SetI32(0, baseEv + X11RandREvents.RRNotify);
                ev.SetPtr(XOff.Any_window, p.Root);
                ev.SetI32(X11RandREvents.Notify_subtype, 1 /*RRNotify_OutputChange*/);
            }
            Assert.True(X.XSendEvent(p.Display, target, 0, 0, &ev) != 0, "XSendEvent accepted RandR event " + i + " (libXrandr event-to-wire converter present)");
        }
        X.XFlush(p.Display);
        Assert.True(p.RunUntil(() => p.RandREventsSeen >= 3, TimeSpan.FromSeconds(3)), "3 RandR events seen, got " + p.RandREventsSeen);
        p.RunUntil(() => false, TimeSpan.FromMilliseconds(150));
        Console.WriteLine($"[l4] randr base={baseEv} events={p.RandREventsSeen} reports={reports} platformReports={p.DisplayChangeReports}");
        Assert.Equal(3, p.RandREventsSeen);
        Assert.True(reports >= 1 && reports <= 3, "one report per batch of events: " + reports);
        Assert.Equal(p.DisplayChangeReports, reports);
        Assert.Equal(0, offMain, "callbacks on the UI thread");
        var after = p.Displays;
        Assert.SequenceEqual(before.ToArray(), after.ToArray(), "no display setting changed");
        // Through the core: the app re-reads Displays and diffs; nothing changed, so observers get no event.
        var app = Gpx.Application.New(p).App;
        int appEvents = 0;
        var sub = app.ObserveDisplays((_, _) => appEvents++);
        var ev2 = new XEvent();
        ev2.SetI32(0, baseEv + X11RandREvents.RRNotify); ev2.SetPtr(XOff.Any_window, p.Root); ev2.SetI32(X11RandREvents.Notify_subtype, 1);
        X.XSendEvent(p.Display, target, 0, 0, &ev2); X.XFlush(p.Display);
        int r0 = p.DisplayChangeReports;
        Assert.True(p.RunUntil(() => p.DisplayChangeReports > r0, TimeSpan.FromSeconds(3)), "reported again");
        Assert.Equal(0, appEvents, "the core diff finds no change");
    }

    [SupportedOSPlatform("linux")]
    static void LivePower()
    {
        using var bus = FakeBus.Start(out var c);
        var daemon = new FakeDaemon(bus);
        daemon.Own(Modern, "balanced", emit: false);
        using var p = new LinuxPlatform();
        p.SystemBusFactory = () => c;
        IPlatformBackend ip = p;
        Assert.Equal(PowerMode.Unknown, ip.PowerMode, "Unknown before anything is watched");
        var calls = new List<(PowerMode Mode, bool Main)>();
        ip.OnPowerModeChange(() => calls.Add((ip.PowerMode, p.Dispatcher.IsMainThread)));
        Assert.True(p.RunUntil(() => calls.Count == 1, TimeSpan.FromSeconds(5)), "first report");
        Assert.Equal(PowerMode.Balanced, ip.PowerMode);
        daemon.Change(Modern, ModernPath, "power-saver");
        Assert.True(p.RunUntil(() => calls.Count == 2, TimeSpan.FromSeconds(5)), "change reported");
        Assert.Equal(PowerMode.LowPower, ip.PowerMode);
        daemon.Change(Modern, ModernPath, "power-saver");
        p.RunUntil(() => false, TimeSpan.FromMilliseconds(200));
        Assert.Equal(2, calls.Count, "same mode: no callback");
        Assert.SequenceEqual(new[] { (PowerMode.Balanced, true), (PowerMode.LowPower, true) }, calls.ToArray(), "modes in order, on the UI thread");
        Assert.True(p.PowerModeSource.Contains("ActiveProfile=power-saver"), p.PowerModeSource);
        // Through the core: App.PowerMode reads the platform.
        var app = Gpx.Application.New(p).App;
        Assert.Equal(PowerMode.LowPower, app.PowerMode);
    }

    // ---- fakes -------------------------------------------------------------------------------------------------------------------
    /// <summary>power-profiles-daemon on the fake bus: owns names, answers Properties.Get ActiveProfile, emits the change signals.</summary>
    sealed class FakeDaemon
    {
        readonly FakeBus _bus;
        readonly Dictionary<string, string> _profiles = new();
        readonly Dictionary<string, int> _gets = new();
        public FakeDaemon(FakeBus bus)
        {
            _bus = bus;
            bus.OnCall = m =>
            {
                if (m.Interface != PowerProfiles.PropertiesInterface || m.Member != "Get") return m.CreateError(DBusNames.ErrorUnknownMethod, m.Member);
                lock (_profiles)
                {
                    _gets[m.Destination!] = _gets.GetValueOrDefault(m.Destination!) + 1;
                    var expectedPath = m.Destination == Modern ? ModernPath : m.Destination == Legacy ? LegacyPath : null;
                    if (_profiles.TryGetValue(m.Destination!, out var profile) && m.Path?.Value == expectedPath
                        && m.ReadBody() is [string iface, "ActiveProfile"] && iface == m.Destination)
                        return m.CreateReply("v", DBusVariant.Of(profile));
                }
                return m.CreateError("org.freedesktop.DBus.Error.NameHasNoOwner", "Could not get owner of name '" + m.Destination + "': no such name");
            };
        }
        public int Gets { get { lock (_profiles) return _gets.Values.Sum(); } }
        public int GetsTo(string name) { lock (_profiles) return _gets.GetValueOrDefault(name); }
        public void Own(string name, string profile, bool emit = true)
        {
            lock (_profiles) _profiles[name] = profile;
            if (emit) _bus.Emit(DBusMessage.Signal(DBusNames.BusPath, DBusNames.Bus, "NameOwnerChanged", "sss", name, "", ":1.9"));
        }
        public void Release(string name)
        {
            lock (_profiles) _profiles.Remove(name);
            _bus.Emit(DBusMessage.Signal(DBusNames.BusPath, DBusNames.Bus, "NameOwnerChanged", "sss", name, ":1.9", ""));
        }
        public void Change(string name, string path, string profile)
        {
            lock (_profiles) _profiles[name] = profile;
            _bus.Emit(DBusMessage.Signal(path, PowerProfiles.PropertiesInterface, "PropertiesChanged", "sa{sv}as", name,
                new Dictionary<string, DBusVariant> { ["ActiveProfile"] = DBusVariant.Of(profile) }, Array.Empty<string>()));
        }
    }

    /// <summary>Collects reported modes; Expect waits (at most 5 s) for the next one.</summary>
    sealed class Recorder
    {
        readonly List<PowerMode> _all = [];
        int _checked;
        public void Add(PowerMode m) { lock (_all) _all.Add(m); }
        public void Expect(PowerMode m, string what)
        {
            int want = _checked + 1;
            Assert.True(SpinWait.SpinUntil(() => { lock (_all) return _all.Count >= want; }, 5000), "no report for: " + what + " (seen " + Seen + ")");
            lock (_all) Assert.Equal(m, _all[_checked], what + " (seen " + Seen + ")");
            _checked++;
        }
        public void NoMore() { Thread.Sleep(100); lock (_all) Assert.Equal(_checked, _all.Count, "no extra reports (seen " + Seen + ")"); }
        string Seen { get { lock (_all) return string.Join(",", _all); } }
    }
}
