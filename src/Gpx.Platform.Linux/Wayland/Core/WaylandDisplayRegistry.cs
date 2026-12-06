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
        public bool HasXdgOutputProxy;

        // Pending wl_output properties
        public bool HasGeometry;
        public int GeomX, GeomY;
        public int PhysicalWidthMm, PhysicalHeightMm;
        public int Subpixel;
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
        public uint XdgOutputVersion;
        public bool HasLogicalPosition;
        public int LogicalX, LogicalY;
        public bool HasLogicalSize;
        public int LogicalWidth, LogicalHeight;
        public string? XdgName;
        public string? XdgDescription;

        // Committed state
        public bool Committed;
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
        o.HasGeometry = true;
        o.GeomX = x;
        o.GeomY = y;
        o.PhysicalWidthMm = physicalWidthMm;
        o.PhysicalHeightMm = physicalHeightMm;
        o.Subpixel = subpixel;
        o.Make = make ?? "";
        o.Model = model ?? "";
        o.Transform = transform;
        if (o.OutputVersion < 2 && o.HasCurrentMode) CommitEntry(o);
    }

    public void HandleMode(uint globalName, uint flags, int width, int height, int refreshMillihertz)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        bool isCurrent = (flags & (uint)WlOutputModeFlags.Current) != 0;
        if (!isCurrent && o.HasCurrentMode) return;
        if (isCurrent || !o.HasCurrentMode)
        {
            o.HasCurrentMode = isCurrent || o.HasCurrentMode;
            if (isCurrent)
            {
                o.ModeWidth = width;
                o.ModeHeight = height;
                o.RefreshMillihertz = refreshMillihertz;
            }
        }
        if (o.OutputVersion < 2 && o.HasCurrentMode) CommitEntry(o);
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
        o.HasLogicalPosition = true;
        o.LogicalX = x;
        o.LogicalY = y;
    }

    public void HandleXdgLogicalSize(uint globalName, int width, int height)
    {
        if (!_outputs.TryGetValue(globalName, out var o)) return;
        o.HasXdgOutput = true;
        o.HasLogicalSize = true;
        o.LogicalWidth = width;
        o.LogicalHeight = height;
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
        bool wasCommitted = o.Committed;
        ReleaseEntryProxies(o);
        if (wasCommitted)
        {
            RebuildSnapshot(fireChanged: true);
        }
        return true;
    }

    // ---- Live Linux proxy binding ----

    [SupportedOSPlatform("linux")]
    internal unsafe void BindOutput(WaylandProxy registry, uint globalName, uint advertisedVersion, WaylandProxy? xdgOutputManager)
    {
        if (_outputs.ContainsKey(globalName)) return;
        uint bindVersion = Math.Clamp(advertisedVersion, 1u, 4u);

        WlArgument* bindArgs = stackalloc WlArgument[4];
        bindArgs[0] = WlArgument.FromUInt(globalName);
        bindArgs[1] = WlArgument.FromString(WaylandInterfaces.WlOutput->Name);
        bindArgs[2] = WlArgument.FromUInt(bindVersion);
        bindArgs[3] = WlArgument.FromNewId(0);

        var outputProxy = registry.MarshalNewObject(
            WlRegistryOp.Bind,
            WaylandInterfaces.WlOutput,
            new ReadOnlySpan<WlArgument>(bindArgs, 4),
            versionOverride: bindVersion);

        RegisterOutput(globalName, outputProxy.ObjectId, bindVersion, outputProxy.Handle);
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
            if (entry.HasXdgOutputProxy || entry.OutputProxyHandle == 0) continue;
            var outputProxy = WaylandDispatch.TryFromNativeProxy(entry.OutputProxyHandle);
            if (outputProxy is { IsAlive: true })
                AttachXdgOutputToEntry(entry, outputProxy, xdgOutputManager);
        }
    }

    [SupportedOSPlatform("linux")]
    unsafe void AttachXdgOutputToEntry(OutputEntry entry, WaylandProxy outputProxy, WaylandProxy xdgOutputManager)
    {
        if (entry.HasXdgOutputProxy) return;
        uint globalName = entry.GlobalName;

        WlArgument* args = stackalloc WlArgument[2];
        args[0] = WlArgument.FromNewId(0);
        args[1] = WlArgument.FromObject(outputProxy.Handle);

        var xdgOutput = xdgOutputManager.MarshalNewObject(
            ZxdgOutputManagerV1Op.GetXdgOutput,
            WaylandInterfaces.ZxdgOutputV1,
            new ReadOnlySpan<WlArgument>(args, 2));

        entry.HasXdgOutputProxy = true;
        entry.XdgOutputVersion = xdgOutput.Version;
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
        entry.HasXdgOutputProxy = false;
        releaseXdg?.Invoke();

        var releaseOut = entry.ReleaseOutputProxy;
        entry.ReleaseOutputProxy = null;
        releaseOut?.Invoke();
    }

    void CommitEntry(OutputEntry o)
    {
        // Need at least a current mode or an xdg logical size to form valid bounds.
        if (!o.HasCurrentMode && !(o.HasLogicalSize && o.LogicalWidth > 0 && o.LogicalHeight > 0))
            return;

        // Effective physical pixel size after 90/270-degree output transforms (wl_output.transform odd values).
        bool rotated = (o.Transform & 1) != 0;
        int effPxW = rotated ? o.ModeHeight : o.ModeWidth;
        int effPxH = rotated ? o.ModeWidth : o.ModeHeight;

        float x, y, width, height, scale;
        int intScale = Math.Max(1, o.IntegerScale);

        if (o.HasLogicalSize && o.LogicalWidth > 0 && o.LogicalHeight > 0)
        {
            x = o.HasLogicalPosition ? o.LogicalX : o.GeomX;
            y = o.HasLogicalPosition ? o.LogicalY : o.GeomY;
            width = o.LogicalWidth;
            height = o.LogicalHeight;

            if (o.HasCurrentMode && effPxW > 0)
            {
                float derived = effPxW / (float)o.LogicalWidth;
                // Guard against implausible ratios; otherwise preserve fractional scale (e.g. 1.25, 1.5, 2.0).
                scale = derived is >= 0.5f and <= 20f ? derived : intScale;
            }
            else
            {
                scale = intScale;
            }
        }
        else
        {
            x = o.GeomX;
            y = o.GeomY;
            scale = intScale;
            width = effPxW / scale;
            height = effPxH / scale;
        }

        float refreshHz = o.RefreshMillihertz > 0 ? o.RefreshMillihertz / 1000f : 0f;
        uint id = o.OutputObjectId != 0 ? o.OutputObjectId : o.GlobalName;
        var bounds = new Bounds(x, y, width, height);
        string name = !string.IsNullOrEmpty(o.OutputName)
            ? o.OutputName
            : !string.IsNullOrEmpty(o.XdgName)
                ? o.XdgName
                : $"wayland-output-{o.GlobalName}";
        string desc = !string.IsNullOrEmpty(o.OutputDescription)
            ? o.OutputDescription
            : o.XdgDescription ?? "";

        var prev = o.CommittedInfo;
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
            intScale,
            o.HasXdgOutput);

        o.Committed = true;
        o.CommittedInfo = info;

        // Only fire OnDisplaysChanged if the committed snapshot actually changed.
        if (prev is null || !InfoContentEquals(prev, info))
            RebuildSnapshot(fireChanged: true);
    }

    static bool InfoContentEquals(WaylandDisplayInfo a, WaylandDisplayInfo b) =>
        a.Display with { IsPrimary = false } == b.Display with { IsPrimary = false }
        && a.Name == b.Name
        && a.Description == b.Description
        && a.IntegerScale == b.IntegerScale
        && a.HasXdgOutput == b.HasXdgOutput;

    void RebuildSnapshot(bool fireChanged)
    {
        var committed = _outputs.Values
            .Where(o => o.Committed && o.CommittedInfo is not null)
            .OrderBy(o => o.RegistrationOrder)
            .ToList();

        if (committed.Count == 0)
        {
            bool hadAny = _displays.Length > 0;
            _displays = [];
            _displayInfos = [];
            if (fireChanged && hadAny) OnDisplaysChanged?.Invoke();
            return;
        }

        // Primary heuristic: output whose logical origin is (0, 0), else first registered committed output.
        int primaryIndex = committed.FindIndex(o => o.CommittedInfo!.Display.Bounds.Origin.X == 0 && o.CommittedInfo.Display.Bounds.Origin.Y == 0);
        if (primaryIndex < 0) primaryIndex = 0;

        var infos = new WaylandDisplayInfo[committed.Count];
        var displays = new PlatformDisplay[committed.Count];

        int dst = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < committed.Count; i++)
            {
                bool isPrimary = i == primaryIndex;
                if ((pass == 0) != isPrimary) continue;
                var baseInfo = committed[i].CommittedInfo!;
                var pd = baseInfo.Display with { IsPrimary = isPrimary };
                infos[dst] = baseInfo with { Display = pd };
                displays[dst] = pd;
                dst++;
            }
        }

        _displayInfos = infos;
        _displays = displays;

        if (fireChanged) OnDisplaysChanged?.Invoke();
    }
}
