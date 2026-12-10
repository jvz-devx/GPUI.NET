using System.Runtime.InteropServices;

namespace Gpx.Platform.Mac;

/// <summary>
/// Held while the key window's focused text input is secure, as NSSecureTextField does (upstream GPUI never turns it on). The mode is
/// system-wide, so Gpx holds at most one enable and calls Enable/Disable once per change to keep them balanced. Main thread only.
/// </summary>
internal static partial class MacSecureEventInput
{
    internal interface IApi
    {
        int Enable();
        int Disable();
        bool IsEnabled { get; }
    }

    sealed partial class CarbonApi : IApi
    {
        const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
        [LibraryImport(Carbon)] private static partial int EnableSecureEventInput();
        [LibraryImport(Carbon)] private static partial int DisableSecureEventInput();
        [LibraryImport(Carbon)] private static partial byte IsSecureEventInputEnabled();
        public int Enable() => EnableSecureEventInput();
        public int Disable() => DisableSecureEventInput();
        public bool IsEnabled => IsSecureEventInputEnabled() != 0;
    }

    internal static readonly IApi Carbon = new CarbonApi();
    static IApi s_api = Carbon;
    static bool s_held, s_exitHook;

    /// <summary>Tests replace it only while nothing is held.</summary>
    internal static IApi Api
    {
        get => s_api;
        set
        {
            if (s_held) throw new InvalidOperationException("secure event input is held: release it before swapping the backend");
            s_api = value;
        }
    }

    internal static bool Held => s_held;
    /// <summary>Enables - Disables is 1 while held, else 0.</summary>
    internal static int Enables { get; private set; }
    internal static int Disables { get; private set; }
    internal static MacWindow? Owner { get; private set; }

    internal static void Update(IReadOnlyList<MacWindow> windows)
    {
        MacWindow? owner = null;
        foreach (var w in windows) if (w.WantsSecureEventInput) { owner = w; break; }
        if (owner is not null && !s_held)
        {
            int status = s_api.Enable();
            if (status != 0) { Console.Error.WriteLine($"[gpx] EnableSecureEventInput failed: OSStatus {status}"); Owner = null; return; }
            s_held = true; Enables++;
            if (!s_exitHook) { s_exitHook = true; AppDomain.CurrentDomain.ProcessExit += (_, _) => Release(); }
        }
        else if (owner is null && s_held) Release();
        Owner = s_held ? owner : null;
    }

    internal static void Release()
    {
        if (!s_held) return;
        s_held = false; Owner = null;
        int status = s_api.Disable();
        Disables++;
        if (status != 0) Console.Error.WriteLine($"[gpx] DisableSecureEventInput failed: OSStatus {status}");
    }
}
