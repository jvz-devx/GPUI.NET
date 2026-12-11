using Gpx.ComponentKit.Tests;
using Gpx.Testing;

return TestRunner.Run("Gpx.Kit.Tests", args,
    BaseTests.Register,
    ComponentTests.Register,
    DataGridTests.Register,
    ReplayTests.Register,
    PaletteTests.Register,
    TreeTests.Register,
    AccessibilityTests.Register,
    PaletteRegressionTests.Register,
    RegistryTests.Register,
    KeyDisplayTests.Register,
    RenderCostTests.Register,
    SecureTextFieldTests.Register,
    WorkbenchLauncherTests.Register,
    RegressTextEditTests.Register,
    RegressKitTests.Register,
    RegressSuspectsKitTests.Register,
    FuzzTsvTests.Register,
    CoverageGapKitTests.Register,
    RadioGroupTests.Register);
