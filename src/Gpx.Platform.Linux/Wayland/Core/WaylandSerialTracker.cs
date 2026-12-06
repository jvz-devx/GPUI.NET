// Clean-room Wayland input serial tracker (models per-kind serials and latest user-interaction serial for
// xdg_toplevel.move/resize, xdg_popup.grab, xdg_activation_v1, wl_data_device.set_selection, and primary_selection).
// Portable (no native calls) so it runs and is unit-tested on both macOS and Linux.
namespace Gpx.Platform.Linux.Wayland.Core;

/// <summary>Category of Wayland event serial tracked by <see cref="WaylandSerialTracker"/>.</summary>
internal enum WaylandSerialKind
{
    MouseEnter,
    MousePress,
    KeyPress,
    DataOffer,
    InputMethod,
}

/// <summary>User-interaction context required by <c>xdg_activation_v1</c> token requests.</summary>
internal readonly record struct WaylandActivationContext(uint Serial, nint RequestingSurface);

/// <summary>
/// Tracks the latest Wayland event serial per <see cref="WaylandSerialKind"/> and the latest eligible
/// user-interaction press serial (<see cref="WaylandSerialKind.MousePress"/> or <see cref="WaylandSerialKind.KeyPress"/>)
/// in arrival order (handling 32-bit serial wraparound and serial <c>0</c> cleanly).
/// </summary>
internal sealed class WaylandSerialTracker
{
    readonly Dictionary<WaylandSerialKind, uint> _byKind = new();
    uint? _latestInputSerial;
    nint _latestInputSurface;
    uint? _latestAnySerial;

    /// <summary>Records an incoming serial of <paramref name="kind"/> and optional focused <c>wl_surface*</c> handle.</summary>
    public void Update(WaylandSerialKind kind, uint serial, nint focusedSurface = 0)
    {
        _byKind[kind] = serial;
        _latestAnySerial = serial;

        if (kind is WaylandSerialKind.MousePress or WaylandSerialKind.KeyPress)
        {
            _latestInputSerial = serial;
            _latestInputSurface = focusedSurface;
        }
    }

    /// <summary>Returns the latest serial recorded for <paramref name="kind"/>, or <c>0</c> if none has been recorded.</summary>
    public uint Get(WaylandSerialKind kind) => _byKind.TryGetValue(kind, out var s) ? s : 0;

    /// <summary>Returns the latest serial recorded for <paramref name="kind"/>, or <c>null</c> if untracked.</summary>
    public uint? TryGet(WaylandSerialKind kind) => _byKind.TryGetValue(kind, out var s) ? s : null;

    /// <summary>
    /// Latest eligible user-interaction input serial (<see cref="WaylandSerialKind.MousePress"/> or
    /// <see cref="WaylandSerialKind.KeyPress"/>) in arrival order. Used for <c>wl_data_device.set_selection</c>,
    /// <c>zwp_primary_selection_device_v1.set_selection</c>, <c>xdg_toplevel.move</c>/<c>resize</c>,
    /// <c>xdg_popup.grab</c>, and <c>xdg_activation_v1</c>.
    /// </summary>
    public uint? LatestInputSerial => _latestInputSerial;

    /// <summary>Latest serial recorded across any <see cref="WaylandSerialKind"/>.</summary>
    public uint? LatestAnySerial => _latestAnySerial;

    /// <summary>
    /// Returns the latest user-interaction activation context if a press serial was recorded with a non-zero
    /// focused surface (and <paramref name="isSurfaceAlive"/> confirms the surface is still alive when supplied).
    /// </summary>
    public WaylandActivationContext? GetActivationContext(Func<nint, bool>? isSurfaceAlive = null)
    {
        if (_latestInputSerial is not uint serial || _latestInputSurface == 0) return null;
        if (isSurfaceAlive is not null && !isSurfaceAlive(_latestInputSurface)) return null;
        return new WaylandActivationContext(serial, _latestInputSurface);
    }

    /// <summary>Resets all tracked serials.</summary>
    public void Clear()
    {
        _byKind.Clear();
        _latestInputSerial = null;
        _latestInputSurface = 0;
        _latestAnySerial = null;
    }
}
