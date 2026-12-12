// Wayland display registry: binds wl_output (+ optional zxdg_output_v1), accumulates geometry/mode/scale/name/description
// and logical_position/logical_size, commits atomically on done, removes on global_remove, and exposes PlatformDisplay list.
// The state machine is OS-independent so pure unit tests run on both macOS and Linux.
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux.Wayland.Core;

/// <summary>Committed Wayland output metadata alongside its <see cref="PlatformDisplay"/>.</summary>
internal sealed record WaylandDisplayInfo(
    PlatformDisplay Display,
    uint GlobalName,
    uint OutputObjectId,
    nint OutputProxyHandle,
    string Name,
    string Description,
    string Make,
    string Model,
    int PhysicalWidthMm,
    int PhysicalHeightMm,
    int IntegerScale,
    bool HasXdgOutput);

/// <summary>
/// Tracks Wayland outputs (<c>wl_output</c> + optional <c>zxdg_output_v1</c>), commits state atomically on <c>done</c>,
/// orders the primary display first, and raises <see cref="OnDisplaysChanged"/> on add/update/remove.
/// </summary>
internal sealed class WaylandDisplayRegistry : IDisposable
{
    sealed class OutputEntry
    {
        public uint GlobalName;
        public uint OutputObjectId;
        public uint OutputVersion;
        public nint OutputProxyHandle;
        public int RegistrationOrder;
        public Action? ReleaseOutputProxy;
        public Action? ReleaseXdgOutputProxy;

        // Pending wl_output properties
        public int GeomX, GeomY;
        public int PhysicalWidthMm, PhysicalHeightMm;
        public string Make = "";
        public string Model = "";
        public int Transform;

        public bool HasCurrentMode;
        public int ModeWidth, ModeHeight;
        public int RefreshMillihertz;

        public int IntegerScale = 1;
        public string? OutputName;
        public string? OutputDescription;

        // Pending zxdg_output_v1 properties
        public bool HasXdgOutput;
        public Point? LogicalPosition;
        public IntSize LogicalSize;
        public string? XdgName;
        public string? XdgDescription;

        // Committed state
        public WaylandDisplayInfo? CommittedInfo;
    }

    readonly Dictionary<uint, OutputEntry> _outputs = new();
    int _nextOrder;
    PlatformDisplay[] _displays = [];
    WaylandDisplayInfo[] _displayInfos = [];

    /// <summary>Raised whenever the committed display list adds, updates, or removes a display.</summary>
    public Action? OnDisplaysChanged { get; set; }

    /// <summary>Committed displays, primary display first.</summary>
    public IReadOnlyList<PlatformDisplay> Displays => _displays;

    /// <summary>Committed displays with full Wayland output metadata, primary display first.</summary>
    public IReadOnlyList<WaylandDisplayInfo> DisplayInfos => _displayInfos;

    /// <summary>Looks up a committed display by its native <c>wl_output*</c> proxy pointer.</summary>
    public WaylandDisplayInfo? FindByOutputHandle(nint wlOutputProxy)
    {
        if (wlOutputProxy == 0) return null;
        foreach (var info in _displayInfos)
            if (info.OutputProxyHandle == wlOutputProxy) return info;
        return null;
    }

    /// <summary>Looks up a committed display by its registry global name.</summary>
    public WaylandDisplayInfo? FindByGlobalName(uint globalName)
    {
        foreach (var info in _displayInfos)
            if (info.GlobalName == globalName) return info;
        return null;
    }

    // ---- Portable state-machine API (used both by live proxy listeners and portable unit tests) ----

    /// <summary>Registers a new <c>wl_output</c> entry in pending state until <see cref="HandleDone"/> commits it.</summary>
    public void RegisterOutput(uint globalName, uint outputObjectId, uint outputVersion, nint outputProxyHandle = 0)
    {
        if (_outputs.ContainsKey(globalName)) return;
        _outputs[globalName] = new OutputEntry
        {
            GlobalName = globalName,
            OutputObjectId = outputObjectId,
            OutputVersion = outputVersion,
            OutputProxyHandle = outputProxyHandle,
            RegistrationOrder = _nextOrder++,
        };
    }

    public void HandleGeometry(uint globalName, int x, int y, int physicalWidthMm, int physicalHeightMm, int subpixel, string make, string model, int transform)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        o.GeomX = x;
        o.GeomY = y;
        o.PhysicalWidthMm = physicalWidthMm;
        o.PhysicalHeightMm = physicalHeightMm;
        o.Make = make ?? "";
        o.Model = model ?? "";
        o.Transform = transform;
        if (o.OutputVersion < 2 && o.HasCurrentMode) CommitEntry(o);
    }

    public void HandleMode(uint globalName, uint flags, int width, int height, int refreshMillihertz)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        if ((flags & (uint)WlOutputModeFlags.Current) == 0) return;
        o.HasCurrentMode = true;
        o.ModeWidth = width;
        o.ModeHeight = height;
        o.RefreshMillihertz = refreshMillihertz;
        if (o.OutputVersion < 2) CommitEntry(o);
    }

    public void HandleScale(uint globalName, int factor)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        o.IntegerScale = Math.Max(1, factor);
    }

    public void HandleName(uint globalName, string name)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        o.OutputName = name;
    }

    public void HandleDescription(uint globalName, string description)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        o.OutputDescription = description;
    }

    public void HandleDone(uint globalName)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        CommitEntry(o);
    }

    public void HandleXdgLogicalPosition(uint globalName, int x, int y)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        o.HasXdgOutput = true;
        o.LogicalPosition = new Point(x, y);
    }

    public void HandleXdgLogicalSize(uint globalName, int width, int height)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        o.HasXdgOutput = true;
        o.LogicalSize = new IntSize(width, height);
    }

    public void HandleXdgName(uint globalName, string name)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        o.HasXdgOutput = true;
        o.XdgName = name;
    }

    public void HandleXdgDescription(uint globalName, string description)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        o.HasXdgOutput = true;
        o.XdgDescription = description;
    }

    /// <summary>Commits pending state on <c>zxdg_output_v1.done</c> (used by v1/v2 compositors; harmless no-op on v3 when unchanged).</summary>
    public void HandleXdgDone(uint globalName)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        o.HasXdgOutput = true;
        CommitEntry(o);
    }

    /// <summary>Removes an output on <c>wl_registry.global_remove</c>, destroys its proxies, and notifies listeners if it was committed.</summary>
    public bool HandleGlobalRemove(uint globalName)
    {
        if (!_outputs.Remove(globalName, out var o)) return false;
        ReleaseEntryProxies(o);
        if (o.CommittedInfo is not null) RebuildSnapshot();
        return true;
    }

    // ---- Live Linux proxy binding ----

    [SupportedOSPlatform("linux")]
    internal unsafe void BindOutput(WaylandGlobals globals, WaylandGlobalAnnouncement global, WaylandProxy? xdgOutputManager)
    {
        uint globalName = global.Name;
        if (_outputs.ContainsKey(globalName)) return;
        var outputProxy = globals.Bind(global, WaylandInterfaces.WlOutput);
        RegisterOutput(globalName, outputProxy.ObjectId, outputProxy.Version, outputProxy.Handle);
        var entry = _outputs[globalName];
        entry.ReleaseOutputProxy = () => outputProxy.MarshalDestroyIfSupported(WlOutputOp.Release, minVersion: 3);

        outputProxy.SetListener((_, opcode, args) =>
        {
            switch (opcode)
            {
                case WlOutputEvt.Geometry:
                    HandleGeometry(
                        globalName,
                        args.Int(0),
                        args.Int(1),
                        args.Int(2),
                        args.Int(3),
                        args.Int(4),
                        args.String(5) ?? "",
                        args.String(6) ?? "",
                        args.Int(7));
                    break;
                case WlOutputEvt.Mode:
                    HandleMode(globalName, args.UInt(0), args.Int(1), args.Int(2), args.Int(3));
                    break;
                case WlOutputEvt.Done:
                    HandleDone(globalName);
                    break;
                case WlOutputEvt.Scale:
                    HandleScale(globalName, args.Int(0));
                    break;
                case WlOutputEvt.Name:
                    HandleName(globalName, args.String(0) ?? "");
                    break;
                case WlOutputEvt.Description:
                    HandleDescription(globalName, args.String(0) ?? "");
                    break;
            }
        });

        if (xdgOutputManager is { IsAlive: true })
            AttachXdgOutputToEntry(entry, outputProxy, xdgOutputManager);
    }

    /// <summary>Retroactively attaches <c>zxdg_output_v1</c> to any outputs bound before <c>zxdg_output_manager_v1</c> arrived.</summary>
    [SupportedOSPlatform("linux")]
    internal unsafe void AttachXdgOutputManager(WaylandProxy xdgOutputManager)
    {
        if (!xdgOutputManager.IsAlive) return;
        foreach (var entry in _outputs.Values)
        {
            if (entry.ReleaseXdgOutputProxy is not null || entry.OutputProxyHandle == 0) continue;
            var outputProxy = WaylandDispatch.TryFromNativeProxy(entry.OutputProxyHandle);
            if (outputProxy is { IsAlive: true })
                AttachXdgOutputToEntry(entry, outputProxy, xdgOutputManager);
        }
    }

    [SupportedOSPlatform("linux")]
    unsafe void AttachXdgOutputToEntry(OutputEntry entry, WaylandProxy outputProxy, WaylandProxy xdgOutputManager)
    {
        if (entry.ReleaseXdgOutputProxy is not null) return;
        uint globalName = entry.GlobalName;

        WlArgument* args = stackalloc WlArgument[2];
        args[0] = WlArgument.FromNewId(0);
        args[1] = WlArgument.FromObject(outputProxy.Handle);

        var xdgOutput = xdgOutputManager.MarshalNewObject(
            ZxdgOutputManagerV1Op.GetXdgOutput,
            WaylandInterfaces.ZxdgOutputV1,
            new ReadOnlySpan<WlArgument>(args, 2));

        entry.ReleaseXdgOutputProxy = () => xdgOutput.MarshalDestroy(ZxdgOutputV1Op.Destroy);

        xdgOutput.SetListener((_, opcode, ev) =>
        {
            switch (opcode)
            {
                case ZxdgOutputV1Evt.LogicalPosition:
                    HandleXdgLogicalPosition(globalName, ev.Int(0), ev.Int(1));
                    break;
                case ZxdgOutputV1Evt.LogicalSize:
                    HandleXdgLogicalSize(globalName, ev.Int(0), ev.Int(1));
                    break;
                case ZxdgOutputV1Evt.Done:
                    HandleXdgDone(globalName);
                    break;
                case ZxdgOutputV1Evt.Name:
                    HandleXdgName(globalName, ev.String(0) ?? "");
                    break;
                case ZxdgOutputV1Evt.Description:
                    HandleXdgDescription(globalName, ev.String(0) ?? "");
                    break;
            }
        });
    }

    /// <summary>Destroys all bound <c>wl_output</c> and <c>zxdg_output_v1</c> proxies cleanly.</summary>
    public void Dispose()
    {
        foreach (var entry in _outputs.Values)
            ReleaseEntryProxies(entry);
        _outputs.Clear();
        _displays = [];
        _displayInfos = [];
    }

    static void ReleaseEntryProxies(OutputEntry entry)
    {
        // Destroy child zxdg_output_v1 before wl_output.
        var releaseXdg = entry.ReleaseXdgOutputProxy;
        entry.ReleaseXdgOutputProxy = null;
        releaseXdg?.Invoke();

        var releaseOut = entry.ReleaseOutputProxy;
        entry.ReleaseOutputProxy = null;
        releaseOut?.Invoke();
    }

    void CommitEntry(OutputEntry o)
    {
        bool logical = o.LogicalSize is { Width: > 0, Height: > 0 };
        if (!o.HasCurrentMode && !logical) return;

        // Odd wl_output transforms rotate by 90 or 270 degrees. Prefer the compositor's
        // logical bounds, preserving fractional scale only for plausible ratios.
        bool rotated = (o.Transform & 1) != 0;
        int pixelWidth = rotated ? o.ModeHeight : o.ModeWidth;
        int pixelHeight = rotated ? o.ModeWidth : o.ModeHeight;
        float scale = o.IntegerScale;
        var origin = new Point(o.GeomX, o.GeomY);
        if (logical)
        {
            origin = o.LogicalPosition ?? origin;
            float ratio = pixelWidth / (float)o.LogicalSize.Width;
            if (o.HasCurrentMode && ratio is >= 0.5f and <= 20f) scale = ratio;
        }
        var size = logical ? new Size(o.LogicalSize.Width, o.LogicalSize.Height)
                           : new Size(pixelWidth / scale, pixelHeight / scale);
        var bounds = new Bounds(origin, size);
        float refreshHz = o.RefreshMillihertz > 0 ? o.RefreshMillihertz / 1000f : 0f;
        uint id = o.OutputObjectId != 0 ? o.OutputObjectId : o.GlobalName;
        string name = !string.IsNullOrEmpty(o.OutputName)
            ? o.OutputName
            : !string.IsNullOrEmpty(o.XdgName)
                ? o.XdgName
                : $"wayland-output-{o.GlobalName}";
        string desc = !string.IsNullOrEmpty(o.OutputDescription)
            ? o.OutputDescription
            : o.XdgDescription ?? "";

        var pd = new PlatformDisplay(id, IsPrimary: false, bounds, bounds, scale, refreshHz);
        var info = new WaylandDisplayInfo(
            pd,
            o.GlobalName,
            o.OutputObjectId,
            o.OutputProxyHandle,
            name,
            desc,
            o.Make,
            o.Model,
            o.PhysicalWidthMm,
            o.PhysicalHeightMm,
            o.IntegerScale,
            o.HasXdgOutput);

        // Primary status belongs only to the published snapshot. Compare the complete
        // committed record so that a monitor swap at the same mode is observable.
        if (o.CommittedInfo == info) return;
        o.CommittedInfo = info;
        RebuildSnapshot();
    }

    void RebuildSnapshot()
    {
        var infos = _outputs.Values.Where(o => o.CommittedInfo is not null)
            .OrderBy(o => o.RegistrationOrder).Select(o => o.CommittedInfo!).ToArray();
        if (infos.Length > 0)
        {
            // Promote the first output at the origin, preserving registration order for the rest.
            int primary = Math.Max(0, Array.FindIndex(infos, info => info.Display.Bounds.Origin == Point.Zero));
            var selected = infos[primary];
            if (primary != 0) Array.Copy(infos, 0, infos, 1, primary);
            infos[0] = selected with { Display = selected.Display with { IsPrimary = true } };
        }
        _displayInfos = infos;
        _displays = Array.ConvertAll(infos, info => info.Display);
        OnDisplaysChanged?.Invoke();
    }
}
