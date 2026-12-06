using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Power and thermal state (lane M2; upstream gpui_apple process_info.rs + gpui_macos platform.rs thermal_state / power_mode /
// on_thermal_state_change / on_power_mode_change). Original code.
public sealed partial class MacPlatform
{
    // NSProcessInfo notifications are process-wide: every instance's callbacks run, like the appearance callbacks.
    static readonly List<Action> _onThermal = new(), _onPower = new();

    /// <summary>NSProcessInfo.thermalState (GPUI: thermal_state).</summary>
    public ThermalState ThermalState => ThermalStateFromNative(N.gpx_thermal_state());
    /// <summary>LowPower when NSProcessInfo.lowPowerModeEnabled, else Unknown: macOS does not tell Automatic from High Power Mode
    /// (GPUI: power_mode, same mapping).</summary>
    public PowerMode PowerMode => PowerModeFromNative(N.gpx_low_power_mode());
    /// <summary>Called on the main thread after NSProcessInfoThermalStateDidChangeNotification (deferred to the main queue, never
    /// synchronously inside the notification). Callbacks are kept (upstream keeps only the last one; the App layer fans out).</summary>
    public void OnThermalStateChange(Action callback) => _onThermal.Add(callback);
    /// <summary>Called on the main thread after NSProcessInfoPowerStateDidChangeNotification (Low Power Mode toggled), deferred like
    /// <see cref="OnThermalStateChange"/>.</summary>
    public void OnPowerModeChange(Action callback) => _onPower.Add(callback);

    internal static ThermalState ThermalStateFromNative(int v) => v switch
    {
        1 => ThermalState.Fair, 2 => ThermalState.Serious, 3 => ThermalState.Critical, _ => ThermalState.Nominal,
    };
    internal static PowerMode PowerModeFromNative(int lowPower) => lowPower != 0 ? PowerMode.LowPower : PowerMode.Unknown;

    /// <summary>Tests: moves the NSProcessInfo observers to a private NSNotificationCenter (true) or back to the default one (false), so
    /// notifications can be posted without touching the process-wide default center.</summary>
    internal static void UsePrivateProcessInfoCenter(bool on) => N.gpx_process_info_use_private_center(on ? 1 : 0);
    /// <summary>Tests: posts the thermal (true) or power (false) change notification on the private center from the calling thread.
    /// False when the private center is not in use.</summary>
    internal static bool PostProcessInfoNotification(bool thermal) => N.gpx_process_info_post(thermal ? 4 : 5) != 0;
    /// <summary>Tests/diagnostics: notifications the observers saw so far (thermal, power).</summary>
    internal static (int Thermal, int Power) ProcessInfoNotifications => (N.gpx_process_info_notifications(4), N.gpx_process_info_notifications(5));
}
