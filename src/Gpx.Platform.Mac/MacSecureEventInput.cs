using System.Runtime.InteropServices;

namespace Gpx.Platform.Mac;

/// <summary>
/// macOS secure event input (Carbon EnableSecureEventInput / DisableSecureEventInput), held while the key window's focused text input
/// is secure, as NSSecureTextField's field editor does (lane M3). Upstream GPUI @7c643f45 never turns it on (gpui_macos has no call, and
/// AccessKit only maps the role), so this follows the AppKit convention; see docs/WINDOW-CHROME.md, "Secure text fields".
/// <para>The mode is system-wide while on: other processes' event taps stop seeing keystrokes and non-Roman input sources are disabled.
/// The OS keeps a per-process enable count and drops it when the process exits. Gpx holds at most one enable: <see cref="Update"/>
/// compares the wanted state with what it holds and calls Enable or Disable once per change, so the calls always balance. Main thread
/// only (AppKit callbacks).</para>
/// </summary>
internal static partial class MacSecureEventInput
{
    /// <summary>The three Carbon calls (tests swap in a recorder; the real one is only touched when the state changes).</summary>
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

    /// <summary>The backend in use (tests replace it; only while nothing is held).</summary>
    internal static IApi Api
    {
        get => s_api;
        set
        {
            if (s_held) throw new InvalidOperationException("secure event input is held: release it before swapping the backend");
            s_api = value;
        }
    }

    /// <summary>True while Gpx holds one secure event input enable.</summary>
    internal static bool Held => s_held;
    /// <summary>Successful Enable / Disable calls made by Gpx since start (balanced: Enables - Disables is 1 while held, else 0).</summary>
    internal static int Enables { get; private set; }
    internal static int Disables { get; private set; }
    /// <summary>The window whose focused secure input holds the mode (null when not held).</summary>
    internal static MacWindow? Owner { get; private set; }

    /// <summary>Re-evaluates after a window's key status, focused input or lifetime changed.</summary>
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

    /// <summary>Gives up a held enable (no-op when nothing is held).</summary>
    internal static void Release()
    {
        if (!s_held) return;
        s_held = false; Owner = null;
        int status = s_api.Disable();
        Disables++;
        if (status != 0) Console.Error.WriteLine($"[gpx] DisableSecureEventInput failed: OSStatus {status}");
    }
}
