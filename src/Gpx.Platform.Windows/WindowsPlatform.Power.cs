// Power mode (upstream gpui_windows platform.rs): Battery Saver is GUID_POWER_SAVING_STATUS. Read once at start-up, subscribed on the
// first OnPowerModeChange; unchanged values call nothing; no thermal API (ThermalState stays Nominal). Upstream registers its hidden
// window for WM_POWERBROADCAST; Gpx's dispatcher window is message-only, so it uses a powrprof callback that posts to the UI thread.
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

    internal uint PowerRegistrationError { get; private set; } // Win32 error of PowerSettingRegisterNotification (0 = ok or not tried)
    internal bool PowerNotificationRegistered => _powerNotification != 0;
    PowerMode IPlatformBackend.PowerMode => _lowPowerMode ? PowerMode.LowPower : PowerMode.HighPower;

    void IPlatformBackend.OnPowerModeChange(Action callback)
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

    // One POWERBROADCAST_SETTING from any thread (tests pass a hand-built one); applied on the UI thread.
    internal void OnPowerSetting(void* setting)
    {
        if (PowerSettings.PowerSavingStatus(setting) is not { } enabled) return;
        _dispatcher.DispatchOnMainThread(() => ApplyPowerSaving(enabled));
    }

    void ApplyPowerSaving(bool enabled)
    {
        if (_lowPowerMode == enabled) return; // upstream: a notification with the same value calls nothing
        _lowPowerMode = enabled;
        foreach (var cb in _onPowerModeChange.ToArray())
            try { cb(); } catch (Exception e) { ReportException("OnPowerModeChange", e); }
    }
}

// The POWERBROADCAST_SETTING payload; pure parsing (portable tests).
internal static unsafe class PowerSettings
{
    public static readonly Guid GUID_POWER_SAVING_STATUS = new(0xE00958C0, 0xC213, 0x4ACE, 0xAC, 0x77, 0xFE, 0xCC, 0xED, 0x2E, 0xEE, 0xA5);
    public const uint PBT_POWERSETTINGCHANGE = 0x8013;
    public const int DataOffset = 20; // GUID (16 bytes) + DWORD DataLength

    // true/false for a GUID_POWER_SAVING_STATUS setting whose 4-byte value is 1/0; null for any other setting, length or value.
    public static bool? PowerSavingStatus(void* setting)
    {
        if (setting == null) return null;
        var b = (byte*)setting;
        if (*(Guid*)b != GUID_POWER_SAVING_STATUS || *(uint*)(b + 16) != 4) return null;
        return Unsafe.ReadUnaligned<uint>(b + DataOffset) switch { 0 => false, 1 => true, _ => null };
    }
}
