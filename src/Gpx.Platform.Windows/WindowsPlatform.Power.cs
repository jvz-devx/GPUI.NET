// Power mode (lane W3; GPUI Platform power_mode / on_power_mode_change, gpui_windows/src/platform.rs at the pinned zed revision):
// Windows reports Battery Saver ("energy saver") through the GUID_POWER_SAVING_STATUS power setting. Like upstream: the state is read
// once at start-up (GetSystemPowerStatus, SystemStatusFlag == 1), the notification is registered when the first OnPowerModeChange
// callback arrives, a notification whose value did not change calls nothing, PowerMode is LowPower while the saver is on and
// HighPower otherwise. Windows has no thermal-state API, so ThermalState stays Nominal and OnThermalStateChange never fires (upstream
// does the same). Own implementation; one difference in mechanism: upstream registers its hidden top-level platform window
// (WM_POWERBROADCAST), Gpx's dispatcher window is message-only, so the notification is a powrprof callback
// (PowerSettingRegisterNotification + DEVICE_NOTIFY_CALLBACK) whose value is posted to the UI thread. Callbacks therefore always run
// on the UI thread and never inside the OS notification (lane M2's contract, coord/issues/M2-root-frame-throttle-contract.md).
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsPlatform
{
    readonly List<Action> _onPowerModeChange = [];
    bool _lowPowerMode;
    nint _powerNotification;
    DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS* _powerSubscription;
    GCHandle _powerSelf;

    /// <summary>Notifications of GUID_POWER_SAVING_STATUS received (tests and diagnostics).</summary>
    internal int PowerNotifications { get; private set; }
    /// <summary>Win32 error of PowerSettingRegisterNotification (0 = registered or not tried yet).</summary>
    internal uint PowerRegistrationError { get; private set; }
    /// <summary>True once the power-saving notification is registered.</summary>
    internal bool PowerNotificationRegistered => _powerNotification != 0;

    void InitPowerMode()
    {
        SYSTEM_POWER_STATUS status;
        if (Kernel32.GetSystemPowerStatus(&status) != 0) _lowPowerMode = status.SystemStatusFlag == 1;
    }

    /// <summary>LowPower while Windows Battery Saver is on, else HighPower (upstream gpui_windows: power_mode). UI thread.</summary>
    /// (Explicit interface members: no new public API on WindowsPlatform; callers use IPlatform or App.PowerMode.)
    PowerMode IPlatform.PowerMode => CurrentPowerMode;
    internal PowerMode CurrentPowerMode => _lowPowerMode ? PowerMode.LowPower : PowerMode.HighPower;

    /// <summary>Calls <paramref name="callback"/> on the UI thread whenever Battery Saver turns on or off (every registration runs).
    /// The first registration subscribes to GUID_POWER_SAVING_STATUS, as upstream does.</summary>
    void IPlatform.OnPowerModeChange(Action callback) => AddPowerModeCallback(callback);

    internal void AddPowerModeCallback(Action callback)
    {
        _onPowerModeChange.Add(callback);
        if (_powerNotification != 0 || PowerRegistrationError != 0) return;
        _powerSelf = GCHandle.Alloc(this);
        _powerSubscription = (DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS*)NativeMemory.AllocZeroed((nuint)sizeof(DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS));
        _powerSubscription->Callback = &PowerSettingCallback;
        _powerSubscription->Context = GCHandle.ToIntPtr(_powerSelf);
        var guid = PowerSettings.GUID_POWER_SAVING_STATUS;
        nint handle = 0;
        uint err = PowrProf.PowerSettingRegisterNotification(&guid, PowrProf.DEVICE_NOTIFY_CALLBACK, _powerSubscription, &handle);
        if (err != 0 || handle == 0)
        {
            PowerRegistrationError = err != 0 ? err : 1;
            ReleasePowerSubscription();
            ReportException("PowerSettingRegisterNotification(GUID_POWER_SAVING_STATUS)", new WindowsApiException("PowerSettingRegisterNotification", (int)PowerRegistrationError));
            return;
        }
        _powerNotification = handle;
    }

    void UnregisterPowerNotification()
    {
        if (_powerNotification != 0) { PowrProf.PowerSettingUnregisterNotification(_powerNotification); _powerNotification = 0; }
        ReleasePowerSubscription();
    }

    void ReleasePowerSubscription()
    {
        if (_powerSubscription != null) { NativeMemory.Free(_powerSubscription); _powerSubscription = null; }
        if (_powerSelf.IsAllocated) _powerSelf.Free();
    }

    // A system thread calls this; it only parses the setting and posts the value to the UI thread.
    [UnmanagedCallersOnly]
    static uint PowerSettingCallback(nint context, uint type, void* setting)
    {
        try
        {
            if (type != PowerSettings.PBT_POWERSETTINGCHANGE || context == 0) return 0;
            if (GCHandle.FromIntPtr(context).Target is WindowsPlatform p) p.OnPowerSetting(setting);
        }
        catch (Exception e) { ReportException("power setting notification", e); }
        return 0;
    }

    /// <summary>One POWERBROADCAST_SETTING from the OS (any thread): a GUID_POWER_SAVING_STATUS value is applied on the UI thread.
    /// Tests call this with a hand-built setting.</summary>
    internal void OnPowerSetting(void* setting)
    {
        if (PowerSettings.PowerSavingStatus(setting) is not { } enabled) return;
        _dispatcher.DispatchOnMainThread(() => ApplyPowerSaving(enabled));
    }

    void ApplyPowerSaving(bool enabled)
    {
        PowerNotifications++;
        if (_lowPowerMode == enabled) return; // upstream: a notification with the same value calls nothing
        _lowPowerMode = enabled;
        foreach (var cb in _onPowerModeChange.ToArray())
            try { cb(); } catch (Exception e) { ReportException("OnPowerModeChange", e); }
    }
}

/// <summary>The power-setting notification payload (winnt.h / winuser.h). Pure parsing, no OS calls (portable tests use it).</summary>
internal static unsafe class PowerSettings
{
    /// <summary>GUID_POWER_SAVING_STATUS {E00958C0-C213-4ACE-AC77-FECCED2EEEA5}: Battery Saver off (0) / on (1).</summary>
    public static readonly Guid GUID_POWER_SAVING_STATUS = new(0xE00958C0, 0xC213, 0x4ACE, 0xAC, 0x77, 0xFE, 0xCC, 0xED, 0x2E, 0xEE, 0xA5);
    public const uint PBT_POWERSETTINGCHANGE = 0x8013;
    /// <summary>Offset of POWERBROADCAST_SETTING.Data (GUID 16 bytes + DWORD DataLength).</summary>
    public const int DataOffset = 20;

    /// <summary>true/false for a GUID_POWER_SAVING_STATUS setting whose 4-byte value is 1/0; null for any other setting, length or value
    /// (as upstream's power_saving_status).</summary>
    public static bool? PowerSavingStatus(void* setting)
    {
        if (setting == null) return null;
        var b = (byte*)setting;
        if (*(Guid*)b != GUID_POWER_SAVING_STATUS || *(uint*)(b + 16) != 4) return null;
        return Unsafe.ReadUnaligned<uint>(b + DataOffset) switch { 0 => false, 1 => true, _ => null };
    }
}
