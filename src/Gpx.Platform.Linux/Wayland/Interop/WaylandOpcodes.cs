// Strongly-typed Wayland request/event opcode constants and core protocol enum values for the Wayland protocols Gpx binds.
// Keeps every caller free of magic opcode integers and aligned with WaylandInterfaces.cs.
namespace Gpx.Platform.Linux.Wayland.Interop;

internal static class WlDisplayOp { public const uint Sync = 0, GetRegistry = 1; }
internal static class WlDisplayEvt { public const uint Error = 0, DeleteId = 1; }

internal static class WlRegistryOp { public const uint Bind = 0; }
internal static class WlRegistryEvt { public const uint Global = 0, GlobalRemove = 1; }

internal static class WlCallbackEvt { public const uint Done = 0; }

internal static class WlCompositorOp { public const uint CreateSurface = 0, CreateRegion = 1; }

internal static class WlShmOp { public const uint CreatePool = 0, Release = 1; }
internal static class WlShmEvt { public const uint Format = 0; }

internal static class WlShmPoolOp { public const uint CreateBuffer = 0, Destroy = 1, Resize = 2; }

internal static class WlBufferOp { public const uint Destroy = 0; }
internal static class WlBufferEvt { public const uint Release = 0; }

internal static class WlSurfaceOp { public const uint Destroy = 0, Attach = 1, Damage = 2, Frame = 3, SetOpaqueRegion = 4, SetInputRegion = 5,
    Commit = 6, SetBufferTransform = 7, SetBufferScale = 8, DamageBuffer = 9, Offset = 10; }
internal static class WlSurfaceEvt { public const uint Enter = 0, Leave = 1, PreferredBufferScale = 2, PreferredBufferTransform = 3; }

internal static class WlRegionOp { public const uint Destroy = 0, Add = 1, Subtract = 2; }

internal static class WlSeatOp { public const uint GetPointer = 0, GetKeyboard = 1, GetTouch = 2, Release = 3; }
internal static class WlSeatEvt { public const uint Capabilities = 0, Name = 1; }

[Flags] internal enum WlSeatCapability : uint { None = 0, Pointer = 1, Keyboard = 2, Touch = 4 }

internal static class WlPointerOp { public const uint SetCursor = 0, Release = 1; }
internal static class WlPointerEvt { public const uint Enter = 0, Leave = 1, Motion = 2, Button = 3, Axis = 4, Frame = 5, AxisSource = 6,
    AxisStop = 7, AxisDiscrete = 8, AxisValue120 = 9, AxisRelativeDirection = 10; }

internal static class WlKeyboardOp { public const uint Release = 0; }
internal static class WlKeyboardEvt { public const uint Keymap = 0, Enter = 1, Leave = 2, Key = 3, Modifiers = 4, RepeatInfo = 5; }

internal static class WlOutputOp { public const uint Release = 0; }
internal static class WlOutputEvt { public const uint Geometry = 0, Mode = 1, Done = 2, Scale = 3, Name = 4, Description = 5; }

[Flags] internal enum WlOutputModeFlags : uint { None = 0, Current = 0x1, Preferred = 0x2 }

internal static class WlDataDeviceManagerOp { public const uint CreateDataSource = 0, GetDataDevice = 1; }

internal static class WlDataDeviceOp { public const uint StartDrag = 0, SetSelection = 1, Release = 2; }
internal static class WlDataDeviceEvt { public const uint DataOffer = 0, Enter = 1, Leave = 2, Motion = 3, Drop = 4, Selection = 5; }

internal static class WlDataSourceOp { public const uint Offer = 0, Destroy = 1, SetActions = 2; }
internal static class WlDataSourceEvt { public const uint Target = 0, Send = 1, Cancelled = 2, DndDropPerformed = 3, DndFinished = 4, Action = 5; }

internal static class WlDataOfferOp { public const uint Accept = 0, Receive = 1, Destroy = 2, Finish = 3, SetActions = 4; }
internal static class WlDataOfferEvt { public const uint Offer = 0, SourceActions = 1, Action = 2; }

internal static class XdgWmBaseOp { public const uint Destroy = 0, CreatePositioner = 1, GetXdgSurface = 2, Pong = 3; }
internal static class XdgWmBaseEvt { public const uint Ping = 0; }

internal static class XdgPositionerOp { public const uint Destroy = 0, SetSize = 1, SetAnchorRect = 2, SetAnchor = 3, SetGravity = 4,
    SetConstraintAdjustment = 5, SetOffset = 6, SetReactive = 7, SetParentSize = 8, SetParentConfigure = 9; }

internal static class XdgSurfaceOp { public const uint Destroy = 0, GetToplevel = 1, GetPopup = 2, SetWindowGeometry = 3, AckConfigure = 4; }
internal static class XdgSurfaceEvt { public const uint Configure = 0; }

internal static class XdgToplevelOp { public const uint Destroy = 0, SetParent = 1, SetTitle = 2, SetAppId = 3, ShowWindowMenu = 4, Move = 5,
    Resize = 6, SetMaxSize = 7, SetMinSize = 8, SetMaximized = 9, UnsetMaximized = 10, SetFullscreen = 11, UnsetFullscreen = 12, SetMinimized = 13; }
internal static class XdgToplevelEvt { public const uint Configure = 0, Close = 1, ConfigureBounds = 2, WmCapabilities = 3; }

internal static class XdgPopupOp { public const uint Destroy = 0, Grab = 1, Reposition = 2; }
internal static class XdgPopupEvt { public const uint Configure = 0, PopupDone = 1, Repositioned = 2; }

internal static class XdgWmDialogV1Op { public const uint Destroy = 0, GetXdgDialog = 1; }

internal static class XdgDialogV1Op { public const uint Destroy = 0, SetModal = 1, UnsetModal = 2; }

internal static class WpFractionalScaleManagerV1Op { public const uint Destroy = 0, GetFractionalScale = 1; }

internal static class WpFractionalScaleV1Op { public const uint Destroy = 0; }
internal static class WpFractionalScaleV1Evt { public const uint PreferredScale = 0; }

internal static class WpViewporterOp { public const uint Destroy = 0, GetViewport = 1; }

internal static class WpViewportOp { public const uint Destroy = 0, SetSource = 1, SetDestination = 2; }

internal static class WpCursorShapeManagerV1Op { public const uint Destroy = 0, GetPointer = 1, GetTabletToolV2 = 2; }

internal static class WpCursorShapeDeviceV1Op { public const uint Destroy = 0, SetShape = 1; }

internal static class ZxdgDecorationManagerV1Op { public const uint Destroy = 0, GetToplevelDecoration = 1; }

internal static class ZxdgToplevelDecorationV1Op { public const uint Destroy = 0, SetMode = 1, UnsetMode = 2; }
internal static class ZxdgToplevelDecorationV1Evt { public const uint Configure = 0; }

internal static class XdgActivationV1Op { public const uint Destroy = 0, GetActivationToken = 1, Activate = 2; }

internal static class XdgActivationTokenV1Op { public const uint SetSerial = 0, SetAppId = 1, SetSurface = 2, Commit = 3, Destroy = 4; }
internal static class XdgActivationTokenV1Evt { public const uint Done = 0; }

internal static class ZxdgOutputManagerV1Op { public const uint Destroy = 0, GetXdgOutput = 1; }

internal static class ZxdgOutputV1Op { public const uint Destroy = 0; }
internal static class ZxdgOutputV1Evt { public const uint LogicalPosition = 0, LogicalSize = 1, Done = 2, Name = 3, Description = 4; }

internal static class ZwpPrimarySelectionDeviceManagerV1Op { public const uint CreateSource = 0, GetDevice = 1, Destroy = 2; }

internal static class ZwpPrimarySelectionDeviceV1Op { public const uint SetSelection = 0, Destroy = 1; }
internal static class ZwpPrimarySelectionDeviceV1Evt { public const uint DataOffer = 0, Selection = 1; }

internal static class ZwpPrimarySelectionSourceV1Op { public const uint Offer = 0, Destroy = 1; }
internal static class ZwpPrimarySelectionSourceV1Evt { public const uint Send = 0, Cancelled = 1; }

internal static class ZwpPrimarySelectionOfferV1Op { public const uint Receive = 0, Destroy = 1; }
internal static class ZwpPrimarySelectionOfferV1Evt { public const uint Offer = 0; }

internal static class ZwpTextInputManagerV3Op { public const uint Destroy = 0, GetTextInput = 1; }

internal static class ZwpTextInputV3Op { public const uint Destroy = 0, Enable = 1, Disable = 2, SetSurroundingText = 3, SetTextChangeCause = 4,
    SetContentType = 5, SetCursorRectangle = 6, Commit = 7; }
internal static class ZwpTextInputV3Evt { public const uint Enter = 0, Leave = 1, PreeditString = 2, CommitString = 3, DeleteSurroundingText = 4,
    Done = 5; }
