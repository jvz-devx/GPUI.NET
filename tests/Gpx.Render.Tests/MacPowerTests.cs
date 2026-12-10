using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Native;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>
/// Lane M2: power and thermal state on macOS (upstream gpui_apple process_info.rs). The values come from NSProcessInfo; the change path is
/// driven by posting the real notification names on a private NSNotificationCenter (as upstream's own test does), never on the default
/// center, and the real system state is not changed.
/// </summary>
static class MacPowerTests
{
    static MacPlatform P => WindowTests.P;

    public static void Register(TestRegistry t) => t.Group("power", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("M2: thermal state and power mode come from NSProcessInfo (upstream mapping: low power → LowPower, else Unknown)", () =>
        {
            IPlatformBackend ip = P;
            int rawThermal = N.gpx_thermal_state(), rawLow = N.gpx_low_power_mode();
            Console.WriteLine($"[power] NSProcessInfo thermalState={rawThermal} lowPowerModeEnabled={rawLow} → {ip.ThermalState} / {ip.PowerMode}");
            Assert.True(rawThermal is >= 0 and <= 3, "thermalState in range");
            Assert.Equal(MacPlatform.ThermalStateFromNative(rawThermal), ip.ThermalState);
            Assert.Equal(rawLow != 0 ? PowerMode.LowPower : PowerMode.Unknown, ip.PowerMode);
            Assert.SequenceEqual(new[] { ThermalState.Nominal, ThermalState.Fair, ThermalState.Serious, ThermalState.Critical },
                new[] { 0, 1, 2, 3 }.Select(MacPlatform.ThermalStateFromNative));
            Assert.Equal(PowerMode.Unknown, MacPlatform.PowerModeFromNative(0), "macOS cannot tell Automatic from High Power");
        });

        t.Test("M2: change notifications reach callbacks on the main thread, deferred (never inside the post), also when posted off-main", () =>
        {
            int mainTid = Environment.CurrentManagedThreadId;
            var thermal = new List<int>(); var power = new List<int>();
            P.OnThermalStateChange(() => thermal.Add(Environment.CurrentManagedThreadId));
            P.OnPowerModeChange(() => power.Add(Environment.CurrentManagedThreadId));
            MacPlatform.UsePrivateProcessInfoCenter(true);
            try
            {
                var (t0, p0) = MacPlatform.ProcessInfoNotifications;
                Assert.True(MacPlatform.PostProcessInfoNotification(thermal: true), "posted on the private center");
                Assert.Equal(0, thermal.Count, "not delivered synchronously inside the notification");
                for (int i = 0; i < 100 && thermal.Count == 0; i++) P.PumpEvents(0.005);
                Assert.SequenceEqual(new[] { mainTid }, thermal, "one thermal callback, on the main thread");
                Assert.Equal(0, power.Count, "power callbacks not run for a thermal change");

                Task.Run(() => MacPlatform.PostProcessInfoNotification(thermal: false)).Wait();   // from a background thread
                for (int i = 0; i < 100 && power.Count == 0; i++) P.PumpEvents(0.005);
                Assert.SequenceEqual(new[] { mainTid }, power, "power callback marshalled to the main thread");
                var (t1, p1) = MacPlatform.ProcessInfoNotifications;
                Assert.True(t1 == t0 + 1 && p1 == p0 + 1, $"observer counts {t0}->{t1}, {p0}->{p1}");
            }
            finally { MacPlatform.UsePrivateProcessInfoCenter(false); }
            Assert.False(MacPlatform.PostProcessInfoNotification(thermal: true), "never posts on the default center");
            for (int i = 0; i < 5; i++) P.PumpEvents(0.005);
            Assert.Equal(1, thermal.Count, "back on the default center: nothing more delivered");
        });
    });
}
