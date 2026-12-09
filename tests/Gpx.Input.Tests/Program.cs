using Gpx.Input.Tests;
using Gpx.Testing;

return TestRunner.Run("Gpx.Input.Tests", args,
    KeymapTests.Register,
    TextEditModelTests.Register,
    TextEditRangeTests.Register,
    InteractionTests.Register,
    CachedViewInteractionTests.Register,
    CachedGroupStyleTests.Register,
    MouseDispatchStorageTests.Register,
    FocusKeyboardTests.Register,
    ComponentTests.Register,
    MoreInteractionTests.Register,
    ReplayTests.Register,
    GridTests.Register,
    SurfaceInputTests.Register,
    AccessibilityTests.Register,
    ExternalInputTests.Register,
    KeyListenerTests.Register,
    UnfocusedKeyDispatchTests.Register,
    SecureTextTests.Register,
    RecorderSecureFocusTests.Register,
    KeymapAndPointerTests.Register);
