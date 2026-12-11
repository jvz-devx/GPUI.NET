using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Windowing;

internal sealed unsafe partial class WaylandWindow
{
    static Size LogicalSize(Size size) => new(WaylandWindowState.Dimension(size.Width), WaylandWindowState.Dimension(size.Height));
    bool IsOpaque => Decorations.Kind == WindowDecorations.Server && _background == WindowBackgroundAppearance.Opaque;

    void CreateToplevel()
    {
        _top = _xdg.MarshalNewObject(XdgSurfaceOp.GetToplevel, WaylandInterfaces.XdgToplevel, listener: OnToplevel);
        if (_options.Kind is WindowKind.Dialog or WindowKind.Floating or WindowKind.PopUp && _parent?._top is {} parentTop)
            _top.MarshalVoid(XdgToplevelOp.SetParent, [FromObject(parentTop.Handle)]);
        if (_options.Kind == WindowKind.Dialog && _connection.Globals.XdgWmDialog is {} manager)
        {
            _dialog = manager.MarshalNewObject(XdgWmDialogV1Op.GetXdgDialog, WaylandInterfaces.XdgDialogV1,
                [FromNewId(), FromObject(_top.Handle)]);
            _dialog.MarshalVoid(XdgDialogV1Op.SetModal);
        }
        SetTitle(Title);
        _top.MarshalString(XdgToplevelOp.SetAppId, _options.AppId ?? "gpx");
        SetSizeLimits();
        if (_options.Kind != WindowKind.PopUp && _connection.Globals.DecorationManager is {} decorations)
        {
            _decoration = decorations.MarshalNewObject(ZxdgDecorationManagerV1Op.GetToplevelDecoration,
                WaylandInterfaces.ZxdgToplevelDecorationV1, [FromNewId(), FromObject(_top.Handle)],
                listener: (_, op, args) =>
                {
                    if (op == ZxdgToplevelDecorationV1Evt.Configure)
                        _pendingMode = args.UInt(0) == 2 ? WindowDecorations.Server : WindowDecorations.Client;
                });
            RequestDecorations(_options.Decorations);
        }
        if (_options.StartState == WindowStartState.Maximized) _top.MarshalVoid(XdgToplevelOp.SetMaximized);
        if (_options.StartState == WindowStartState.Fullscreen) _top.MarshalVoid(XdgToplevelOp.SetFullscreen, [FromObject(0)]);
    }

    void SetSizeLimits()
    {
        var min = _options.Resizable ? _options.MinSize ?? Size.Zero : ContentSize;
        var max = _options.Resizable ? new Size(WaylandWindowState.TextureLimit, WaylandWindowState.TextureLimit) : ContentSize;
        _top!.MarshalVoid(XdgToplevelOp.SetMinSize, [FromInt((int)Math.Clamp(min.Width, 0, max.Width)),
            FromInt((int)Math.Clamp(min.Height, 0, max.Height))]);
        _top.MarshalVoid(XdgToplevelOp.SetMaxSize, [FromInt((int)max.Width), FromInt((int)max.Height)]);
    }

    void CreatePopup(WaylandProxy shell)
    {
        var positioner = MakePositioner(shell, ContentSize);
        try
        {
            _popup = _xdg.MarshalNewObject(XdgSurfaceOp.GetPopup, WaylandInterfaces.XdgPopup,
                [FromNewId(), FromObject(_parent!._xdg.Handle), FromObject(positioner.Handle)], listener: OnPopup);
            if (_options.Popup!.Grab && (_parent._popup == null || _parent._grabbed) &&
                _connection.Serials.LatestInputSerial is {} press && _connection.Globals.Seat is {} seat)
            {
                _popup.MarshalVoid(XdgPopupOp.Grab, [FromObject(seat.Handle), FromUInt(press)]);
                _grabbed = true;
            }
        }
        finally { positioner.MarshalDestroy(XdgPositionerOp.Destroy); }
    }

    WaylandProxy MakePositioner(WaylandProxy shell, Size size)
    {
        var p = PopupPosition.From(_options.Popup!, _parent!.ScreenBounds);
        var positioner = shell.MarshalNewObject(XdgWmBaseOp.CreatePositioner, WaylandInterfaces.XdgPositioner);
        try
        {
            positioner.MarshalVoid(XdgPositionerOp.SetSize, [FromInt((int)size.Width), FromInt((int)size.Height)]);
            positioner.MarshalVoid(XdgPositionerOp.SetAnchorRect, [FromInt(p.X), FromInt(p.Y), FromInt(p.Width), FromInt(p.Height)]);
            positioner.MarshalVoid(XdgPositionerOp.SetAnchor, [FromUInt(p.Anchor)]);
            positioner.MarshalVoid(XdgPositionerOp.SetGravity, [FromUInt(p.Gravity)]);
            positioner.MarshalVoid(XdgPositionerOp.SetConstraintAdjustment, [FromUInt(p.Adjust)]);
            positioner.MarshalVoid(XdgPositionerOp.SetOffset, [FromInt(p.OffsetX), FromInt(p.OffsetY)]);
            if (positioner.Version >= 3) positioner.MarshalVoid(XdgPositionerOp.SetReactive);
            return positioner;
        }
        catch { positioner.MarshalDestroy(XdgPositionerOp.Destroy); throw; }
    }

    void OnToplevel(WaylandProxy proxy, uint op, WlEventArgs args)
    {
        switch (op)
        {
            case XdgToplevelEvt.Configure:
                _pendingSize = new Size(args.Int(0), args.Int(1));
                _pendingState = WaylandWindowState.Decode(args.Array<uint>(2), proxy.Version);
                break;
            case XdgToplevelEvt.WmCapabilities:
                _controls = WaylandWindowState.Controls(args.Array<uint>(0));
                break;
            case XdgToplevelEvt.Close:
                if (OnShouldClose?.Invoke() != false) Close();
                break;
        }
    }

    void OnPopup(WaylandProxy proxy, uint op, WlEventArgs args)
    {
        if (op == XdgPopupEvt.Configure) _pendingSize = new(args.Int(2), args.Int(3));
        if (op == XdgPopupEvt.PopupDone) Close();
    }

    void OnXdg(WaylandProxy proxy, uint op, WlEventArgs args)
    {
        if (op != XdgSurfaceEvt.Configure || _closed) return;
        bool first = !IsConfigured;
        var wasVisible = Visibility;
        var previous = ContentSize;
        var previousChrome = Decorations;
        var previousActive = _state.Activated;
        var wasTiled = _state.Maximized || _state.Fullscreen;
        _state = _pendingState;
        _mode = _pendingMode;
        if (_pendingSize is {} size)
        {
            var fallback = wasTiled && !IsMaximized && !IsFullscreen ? _restoreSize : ContentSize;
            ContentSize = LogicalSize(new(size.Width > 0 ? size.Width : fallback.Width, size.Height > 0 ? size.Height : fallback.Height));
            _pendingSize = null;
        }
        if (!IsMaximized && !IsFullscreen) _restoreSize = ContentSize;
        proxy.MarshalVoid(XdgSurfaceOp.AckConfigure, [FromUInt(args.UInt(0))]);
        // A factory may configure its Vulkan swapchain in its constructor.
        SetGeometry();
        if (first)
        {
            if (!StartRenderer()) return;
        }
        else _renderer?.Resize(BufferGeometry.Pixels, ScaleFactor);
        if (first || previous != ContentSize || previousChrome != Decorations) SetOpaqueRegion();
        if (first) _frames.Configure();
        if (_top != null && (first || previousActive != _state.Activated)) SetActiveState(_state.Activated);
        if (!_closed && wasVisible != Visibility) OnVisibilityChange?.Invoke(Visibility);
        if (!_closed && (first || previous != ContentSize)) OnResize?.Invoke(ContentSize, ScaleFactor);
        if (!_closed) ForceFrame();
    }

    void AttachScaleObjects()
    {
        if (_connection.Globals.Viewporter is {} viewporter)
            _viewport = viewporter.MarshalNewObject(WpViewporterOp.GetViewport, WaylandInterfaces.WpViewport,
                [FromNewId(), FromObject(WlSurfaceHandle)]);
        if (_viewport != null && _connection.Globals.FractionalScaleManager is {} manager)
            _fractional = manager.MarshalNewObject(WpFractionalScaleManagerV1Op.GetFractionalScale, WaylandInterfaces.WpFractionalScaleV1,
                [FromNewId(), FromObject(WlSurfaceHandle)], listener: (_, op, args) =>
                {
                    if (op != WpFractionalScaleV1Evt.PreferredScale) return;
                    _fractionalScale = args.UInt(0);
                    RefreshOutputs();
                });
        RefreshOutputs();
    }

    void OnSurface(WaylandProxy proxy, uint op, WlEventArgs args)
    {
        switch (op)
        {
            case WlSurfaceEvt.Enter: _outputs.Add(args.Object(0)); break;
            case WlSurfaceEvt.Leave: _outputs.Remove(args.Object(0)); break;
            case WlSurfaceEvt.PreferredBufferScale: _preferredScale = args.Int(0); break;
            default: return;
        }
        RefreshOutputs();
    }

    WaylandDisplayInfo? CurrentOutput()
    {
        var displays = _connection.Displays.DisplayInfos;
        return displays.Where(d => _outputs.Contains(d.OutputProxyHandle)).MaxBy(d => d.IntegerScale)
            ?? displays.FirstOrDefault(d => d.Display.Id == _options.DisplayId) ?? displays.FirstOrDefault();
    }

    internal void RefreshOutputs()
    {
        if (_closed) return;
        float refreshHz = CurrentOutput()?.Display.RefreshHz ?? 0;
        _pacing.OutputRefreshNs = refreshHz > 0 ? (long)(1e9 / refreshHz) : 0;
        var scale = WaylandWindowState.Scale(_fractionalScale, _preferredScale, CurrentOutput()?.IntegerScale ?? 1);
        scale = Math.Min(scale, WaylandWindowState.TextureLimit);
        if (ScaleFactor == scale) return;
        ScaleFactor = scale;
        _host.OnScaleChanged?.Invoke(this);
        if (IsConfigured) ApplyResize();
    }

    WaylandBufferGeometry BufferGeometry => WaylandBufferGeometry.For(ContentSize, ScaleFactor, _fractional != null, _viewport != null);

    internal IntSize DevicePixelSize => BufferGeometry.Pixels;

    void SetGeometry()
    {
        var geometry = BufferGeometry;
        _xdg.MarshalVoid(XdgSurfaceOp.SetWindowGeometry, [FromInt(0), FromInt(0), FromInt(LogicalWidth), FromInt(LogicalHeight)]);
        if (_surface.Version >= 3) _surface.MarshalVoid(WlSurfaceOp.SetBufferScale, [FromInt(geometry.BufferScale)]);
        if (geometry.ViewportDestination is {} size)
            _viewport!.MarshalVoid(WpViewportOp.SetDestination, [FromInt(size.Width), FromInt(size.Height)]);
    }

    void SetOpaqueRegion()
    {
        WaylandProxy? region = null;
        try
        {
            if (IsOpaque && _connection.Globals.Compositor is {} compositor)
            {
                region = compositor.MarshalNewObject(WlCompositorOp.CreateRegion, WaylandInterfaces.WlRegion, versionOverride: 1);
                region.MarshalVoid(WlRegionOp.Add, [FromInt(0), FromInt(0), FromInt(LogicalWidth), FromInt(LogicalHeight)]);
            }
            _surface.MarshalVoid(WlSurfaceOp.SetOpaqueRegion, [FromObject(region?.Handle ?? 0)]);
            if (_renderer is ISurfaceTransparency surface) surface.RequestTransparency(!IsOpaque);
        }
        finally { region?.MarshalDestroy(WlRegionOp.Destroy); }
    }

    public void Resize(Size contentSize)
    {
        if (_closed) return;
        var size = LogicalSize(contentSize);
        if (_popup != null)
        {
            if (IsConfigured && _popup.Version >= 3 && _connection.Globals.XdgWmBase is {} shell)
            {
                var positioner = MakePositioner(shell, size);
                try { _popup.MarshalVoid(XdgPopupOp.Reposition, [FromObject(positioner.Handle), FromUInt(++_repositionToken)]); }
                finally { positioner.MarshalDestroy(XdgPositionerOp.Destroy); }
            }
            return; // the compositor picks the final constrained size
        }
        ContentSize = size;
        if (!IsMaximized && !IsFullscreen) _restoreSize = size;
        if (!_options.Resizable) SetSizeLimits();
        if (IsConfigured) ApplyResize();
    }

    void ApplyResize()
    {
        SetGeometry();
        SetOpaqueRegion();
        _renderer?.Resize(BufferGeometry.Pixels, ScaleFactor);
        OnResize?.Invoke(ContentSize, ScaleFactor);
        ForceFrame();
    }
}
