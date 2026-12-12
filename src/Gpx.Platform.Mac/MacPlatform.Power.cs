using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Power and thermal state as upstream gpui_apple process_info.rs + gpui_macos platform.rs. Original code.
public sealed partial class MacPlatform
{
    // NSProcessInfo notifications are process-wide: every instance's callbacks run, like the appearance callbacks.
    static readonly List<Action> _onThermal = new(), _onPower = new();

    ThermalState IPlatformBackend.ThermalState => ThermalStateFromNative(N.gpx_thermal_state());
    /// <summary>Unknown unless Low Power Mode: macOS does not tell Automatic from High Power Mode.</summary>
    PowerMode IPlatformBackend.PowerMode => PowerModeFromNative(N.gpx_low_power_mode());
    /// <summary>Deferred to the main queue, never run inside the notification. All callbacks are kept (upstream keeps only the last).</summary>
    internal void OnThermalStateChange(Action callback) => _onThermal.Add(callback);
    internal void OnPowerModeChange(Action callback) => _onPower.Add(callback);

    internal static ThermalState ThermalStateFromNative(int v) => v switch
    {
        1 => ThermalState.Fair, 2 => ThermalState.Serious, 3 => ThermalState.Critical, _ => ThermalState.Nominal,
    };
    internal static PowerMode PowerModeFromNative(int lowPower) => lowPower != 0 ? PowerMode.LowPower : PowerMode.Unknown;

    /// <summary>Tests: moves the NSProcessInfo observers to a private NSNotificationCenter so posting never touches the default one.</summary>
    internal static void UsePrivateProcessInfoCenter(bool on) => N.gpx_process_info_use_private_center(on ? 1 : 0);
    /// <summary>False when the private center is not in use.</summary>
    internal static bool PostProcessInfoNotification(bool thermal) => N.gpx_process_info_post(thermal ? 4 : 5) != 0;
    internal static (int Thermal, int Power) ProcessInfoNotifications => (N.gpx_process_info_notifications(4), N.gpx_process_info_notifications(5));
}
