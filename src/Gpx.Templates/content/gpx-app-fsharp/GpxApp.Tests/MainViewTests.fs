/// Each test opens the view in its own headless session: same layout, input and accessibility tree as the real window, on a
/// virtual clock. Locators find elements the way a user does, by role and accessible name.
module GpxAppNamespace.Tests.MainViewTests

open Gpx
open Gpx.ComponentKit
open Gpx.Styling
open Gpx.Testing
open GpxAppNamespace
open Xunit

let private openView test =
    UiSession.OpenHeadless<MainView>((fun _ _ -> MainView()), options = UiTestOptions(TestName = test), windowSize = Size(480f, 320f))

// F# does not turn a string into the TextMatch that GetByRole takes, so the name is spelled out.
let private find (ui: UiSession) role name = ui.GetByRole(role, TextMatch.Exact name)

[<Fact>]
let ``click me counts clicks`` () =
    let ui, view = openView "click me counts clicks"
    use ui = ui
    let button = find ui AccessibilityRole.Button "Click me"

    button.Click()
    button.Click()

    ui.Expect(find ui AccessibilityRole.StaticText "Clicked 2 times").ToBeVisible()
    Assert.Equal(2, view.Read(ui.App).Count)

[<Fact>]
let ``reset goes back to zero`` () =
    let ui, _ = openView "reset goes back to zero"
    use ui = ui
    (find ui AccessibilityRole.Button "Click me").Click()

    (find ui AccessibilityRole.Button "Reset").Click()

    ui.Expect(find ui AccessibilityRole.StaticText "Clicked 0 times").ToBeVisible()

[<Fact>]
let ``dark mode switch changes the theme`` () =
    let ui, view = openView "dark mode switch changes the theme"
    use ui = ui
    let darkMode = find ui AccessibilityRole.Switch "Dark mode"

    darkMode.Click()

    ui.Expect(darkMode).ToBeChecked()
    Assert.True(view.Read(ui.App).DarkMode)
    Assert.Equal(ThemeAppearance.Dark, ui.App.KitTheme().Appearance)
