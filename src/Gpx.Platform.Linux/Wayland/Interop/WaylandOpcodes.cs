// Strongly-typed Wayland request/event opcode constants and core protocol enum values for WL1/WL2/WL3.
// Keeps every caller free of magic opcode integers and aligned with WaylandInterfaces.cs.
namespace Gpx.Platform.Linux.Wayland.Interop;

internal static class WlDisplayOp
{
    public const uint Sync = 0;
    public const uint GetRegistry = 1;
}

internal static class WlDisplayEvt
{
    public const uint Error = 0;
    public const uint DeleteId = 1;
}

internal static class WlRegistryOp
{
    public const uint Bind = 0;
}

internal static class WlRegistryEvt
{
    public const uint Global = 0;
    public const uint GlobalRemove = 1;
}

internal static class WlCallbackEvt
{
    public const uint Done = 0;
}

internal static class WlCompositorOp
{
    public const uint CreateSurface = 0;
    public const uint CreateRegion = 1;
}

internal static class WlShmOp
{
    public const uint CreatePool = 0;
    public const uint Release = 1;
}

internal static class WlShmEvt
{
    public const uint Format = 0;
}

internal static class WlShmPoolOp
{
    public const uint CreateBuffer = 0;
    public const uint Destroy = 1;
    public const uint Resize = 2;
}

internal static class WlBufferOp
{
    public const uint Destroy = 0;
}

internal static class WlBufferEvt
{
    public const uint Release = 0;
}

internal static class WlSurfaceOp
{
    public const uint Destroy = 0;
    public const uint Attach = 1;
    public const uint Damage = 2;
    public const uint Frame = 3;
    public const uint SetOpaqueRegion = 4;
    public const uint SetInputRegion = 5;
    public const uint Commit = 6;
    public const uint SetBufferTransform = 7;
    public const uint SetBufferScale = 8;
    public const uint DamageBuffer = 9;
    public const uint Offset = 10;
}

internal static class WlSurfaceEvt
{
    public const uint Enter = 0;
    public const uint Leave = 1;
    public const uint PreferredBufferScale = 2;
    public const uint PreferredBufferTransform = 3;
}

internal static class WlRegionOp
{
    public const uint Destroy = 0;
    public const uint Add = 1;
    public const uint Subtract = 2;
}

internal static class WlSeatOp
{
    public const uint GetPointer = 0;
    public const uint GetKeyboard = 1;
    public const uint GetTouch = 2;
    public const uint Release = 3;
}

internal static class WlSeatEvt
{
    public const uint Capabilities = 0;
    public const uint Name = 1;
}

[Flags]
internal enum WlSeatCapability : uint
{
    None = 0,
    Pointer = 1,
    Keyboard = 2,
    Touch = 4,
}

internal static class WlPointerOp
{
    public const uint SetCursor = 0;
    public const uint Release = 1;
}

internal static class WlPointerEvt
{
    public const uint Enter = 0;
    public const uint Leave = 1;
    public const uint Motion = 2;
    public const uint Button = 3;
    public const uint Axis = 4;
    public const uint Frame = 5;
    public const uint AxisSource = 6;
    public const uint AxisStop = 7;
    public const uint AxisDiscrete = 8;
    public const uint AxisValue120 = 9;
    public const uint AxisRelativeDirection = 10;
}

internal static class WlKeyboardOp
{
    public const uint Release = 0;
}

internal static class WlKeyboardEvt
{
    public const uint Keymap = 0;
    public const uint Enter = 1;
    public const uint Leave = 2;
    public const uint Key = 3;
    public const uint Modifiers = 4;
    public const uint RepeatInfo = 5;
}

internal static class WlOutputOp
{
    public const uint Release = 0;
}

internal static class WlOutputEvt
{
    public const uint Geometry = 0;
    public const uint Mode = 1;
    public const uint Done = 2;
    public const uint Scale = 3;
    public const uint Name = 4;
    public const uint Description = 5;
}

[Flags]
internal enum WlOutputModeFlags : uint
{
    None = 0,
    Current = 0x1,
    Preferred = 0x2,
}

internal static class WlDataDeviceManagerOp
{
    public const uint CreateDataSource = 0;
    public const uint GetDataDevice = 1;
}

internal static class WlDataDeviceOp
{
    public const uint StartDrag = 0;
    public const uint SetSelection = 1;
    public const uint Release = 2;
}

internal static class WlDataDeviceEvt
{
    public const uint DataOffer = 0;
    public const uint Enter = 1;
    public const uint Leave = 2;
    public const uint Motion = 3;
    public const uint Drop = 4;
    public const uint Selection = 5;
}

internal static class WlDataSourceOp
{
    public const uint Offer = 0;
    public const uint Destroy = 1;
    public const uint SetActions = 2;
}

internal static class WlDataSourceEvt
{
    public const uint Target = 0;
    public const uint Send = 1;
    public const uint Cancelled = 2;
    public const uint DndDropPerformed = 3;
    public const uint DndFinished = 4;
    public const uint Action = 5;
}

internal static class WlDataOfferOp
{
    public const uint Accept = 0;
    public const uint Receive = 1;
    public const uint Destroy = 2;
    public const uint Finish = 3;
    public const uint SetActions = 4;
}

internal static class WlDataOfferEvt
{
    public const uint Offer = 0;
    public const uint SourceActions = 1;
    public const uint Action = 2;
}

internal static class XdgWmBaseOp
{
    public const uint Destroy = 0;
    public const uint CreatePositioner = 1;
    public const uint GetXdgSurface = 2;
    public const uint Pong = 3;
}

internal static class XdgWmBaseEvt
{
    public const uint Ping = 0;
}

internal static class XdgPositionerOp
{
    public const uint Destroy = 0;
    public const uint SetSize = 1;
    public const uint SetAnchorRect = 2;
    public const uint SetAnchor = 3;
    public const uint SetGravity = 4;
    public const uint SetConstraintAdjustment = 5;
    public const uint SetOffset = 6;
    public const uint SetReactive = 7;
    public const uint SetParentSize = 8;
    public const uint SetParentConfigure = 9;
}

internal static class XdgSurfaceOp
{
    public const uint Destroy = 0;
    public const uint GetToplevel = 1;
    public const uint GetPopup = 2;
    public const uint SetWindowGeometry = 3;
    public const uint AckConfigure = 4;
}

internal static class XdgSurfaceEvt
{
    public const uint Configure = 0;
}

internal static class XdgToplevelOp
{
    public const uint Destroy = 0;
    public const uint SetParent = 1;
    public const uint SetTitle = 2;
    public const uint SetAppId = 3;
    public const uint ShowWindowMenu = 4;
    public const uint Move = 5;
    public const uint Resize = 6;
    public const uint SetMaxSize = 7;
    public const uint SetMinSize = 8;
    public const uint SetMaximized = 9;
    public const uint UnsetMaximized = 10;
    public const uint SetFullscreen = 11;
    public const uint UnsetFullscreen = 12;
    public const uint SetMinimized = 13;
}

internal static class XdgToplevelEvt
{
    public const uint Configure = 0;
    public const uint Close = 1;
    public const uint ConfigureBounds = 2;
    public const uint WmCapabilities = 3;
}

internal static class XdgPopupOp
{
    public const uint Destroy = 0;
    public const uint Grab = 1;
    public const uint Reposition = 2;
}

internal static class XdgPopupEvt
{
    public const uint Configure = 0;
    public const uint PopupDone = 1;
    public const uint Repositioned = 2;
}

internal static class XdgWmDialogV1Op
{
    public const uint Destroy = 0;
    public const uint GetXdgDialog = 1;
}

internal static class XdgDialogV1Op
{
    public const uint Destroy = 0;
    public const uint SetModal = 1;
    public const uint UnsetModal = 2;
}

internal static class WpFractionalScaleManagerV1Op
{
    public const uint Destroy = 0;
    public const uint GetFractionalScale = 1;
}

internal static class WpFractionalScaleV1Op
{
    public const uint Destroy = 0;
}

internal static class WpFractionalScaleV1Evt
{
    public const uint PreferredScale = 0;
}

internal static class WpViewporterOp
{
    public const uint Destroy = 0;
    public const uint GetViewport = 1;
}

internal static class WpViewportOp
{
    public const uint Destroy = 0;
    public const uint SetSource = 1;
    public const uint SetDestination = 2;
}

internal static class WpCursorShapeManagerV1Op
{
    public const uint Destroy = 0;
    public const uint GetPointer = 1;
    public const uint GetTabletToolV2 = 2;
}

internal static class WpCursorShapeDeviceV1Op
{
    public const uint Destroy = 0;
    public const uint SetShape = 1;
}

internal static class ZxdgDecorationManagerV1Op
{
    public const uint Destroy = 0;
    public const uint GetToplevelDecoration = 1;
}

internal static class ZxdgToplevelDecorationV1Op
{
    public const uint Destroy = 0;
    public const uint SetMode = 1;
    public const uint UnsetMode = 2;
}

internal static class ZxdgToplevelDecorationV1Evt
{
    public const uint Configure = 0;
}

internal static class XdgActivationV1Op
{
    public const uint Destroy = 0;
    public const uint GetActivationToken = 1;
    public const uint Activate = 2;
}

internal static class XdgActivationTokenV1Op
{
    public const uint SetSerial = 0;
    public const uint SetAppId = 1;
    public const uint SetSurface = 2;
    public const uint Commit = 3;
    public const uint Destroy = 4;
}

internal static class XdgActivationTokenV1Evt
{
    public const uint Done = 0;
}

internal static class ZxdgOutputManagerV1Op
{
    public const uint Destroy = 0;
    public const uint GetXdgOutput = 1;
}

internal static class ZxdgOutputV1Op
{
    public const uint Destroy = 0;
}

internal static class ZxdgOutputV1Evt
{
    public const uint LogicalPosition = 0;
    public const uint LogicalSize = 1;
    public const uint Done = 2;
    public const uint Name = 3;
    public const uint Description = 4;
}

internal static class ZwpPrimarySelectionDeviceManagerV1Op
{
    public const uint CreateSource = 0;
    public const uint GetDevice = 1;
    public const uint Destroy = 2;
}

internal static class ZwpPrimarySelectionDeviceV1Op
{
    public const uint SetSelection = 0;
    public const uint Destroy = 1;
}

internal static class ZwpPrimarySelectionDeviceV1Evt
{
    public const uint DataOffer = 0;
    public const uint Selection = 1;
}

internal static class ZwpPrimarySelectionSourceV1Op
{
    public const uint Offer = 0;
    public const uint Destroy = 1;
}

internal static class ZwpPrimarySelectionSourceV1Evt
{
    public const uint Send = 0;
    public const uint Cancelled = 1;
}

internal static class ZwpPrimarySelectionOfferV1Op
{
    public const uint Receive = 0;
    public const uint Destroy = 1;
}

internal static class ZwpPrimarySelectionOfferV1Evt
{
    public const uint Offer = 0;
}

internal static class ZwpTextInputManagerV3Op
{
    public const uint Destroy = 0;
    public const uint GetTextInput = 1;
}

internal static class ZwpTextInputV3Op
{
    public const uint Destroy = 0;
    public const uint Enable = 1;
    public const uint Disable = 2;
    public const uint SetSurroundingText = 3;
    public const uint SetTextChangeCause = 4;
    public const uint SetContentType = 5;
    public const uint SetCursorRectangle = 6;
    public const uint Commit = 7;
}

internal static class ZwpTextInputV3Evt
{
    public const uint Enter = 0;
    public const uint Leave = 1;
    public const uint PreeditString = 2;
    public const uint CommitString = 3;
    public const uint DeleteSurroundingText = 4;
    public const uint Done = 5;
}
