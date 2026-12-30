using System.Runtime.CompilerServices;
using Gpx;
using Gpx.ComponentKit;
using Gpx.Styling;
using Gpx.Testing;

namespace GpxAppNamespace.Tests;

// Each test opens the view in its own headless session: same layout, input and accessibility tree as the real window, on a virtual
// clock. Locators find elements the way a user does, by role and accessible name.
public sealed class MainViewTests
{
    static UiSession Open(out Entity<MainView> view, [CallerMemberName] string test = "") =>
        UiSession.OpenHeadless<MainView>((_, _) => new MainView(), out view, new UiTestOptions { TestName = test }, new Size(480, 320));

    [Fact]
    public void ClickMeCountsClicks()
    {
        using var ui = Open(out var view);
        var button = ui.GetByRole(AccessibilityRole.Button, "Click me");

        button.Click();
        button.Click();

        ui.Expect(ui.GetByRole(AccessibilityRole.StaticText, "Clicked 2 times")).ToBeVisible();
        Assert.Equal(2, view.Read(ui.App).Count);
    }

    [Fact]
    public void ResetGoesBackToZero()
    {
        using var ui = Open(out _);
        ui.GetByRole(AccessibilityRole.Button, "Click me").Click();

        ui.GetByRole(AccessibilityRole.Button, "Reset").Click();

        ui.Expect(ui.GetByRole(AccessibilityRole.StaticText, "Clicked 0 times")).ToBeVisible();
    }

    [Fact]
    public void DarkModeSwitchChangesTheTheme()
    {
        using var ui = Open(out var view);
        var darkMode = ui.GetByRole(AccessibilityRole.Switch, "Dark mode");

        darkMode.Click();

        ui.Expect(darkMode).ToBeChecked();
        Assert.True(view.Read(ui.App).DarkMode);
        Assert.Equal(ThemeAppearance.Dark, ui.App.KitTheme().Appearance);
    }
}
