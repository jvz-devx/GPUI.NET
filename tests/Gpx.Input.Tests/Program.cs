using Gpx.Input.Tests;
using Gpx.Testing;

return TestRunner.Run("Gpx.Input.Tests", args,
    KeymapTests.Register,
    KeySequenceMatchTests.Register,
    TextEditModelTests.Register,
    TextEditRangeTests.Register,
    InteractionTests.Register,
    MouseDispatchStorageTests.Register,
    StyleIdentityTests.Register,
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
    C4ParityTests.Register); // lane C4
