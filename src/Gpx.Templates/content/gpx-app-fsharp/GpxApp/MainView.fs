namespace GpxAppNamespace

open Gpx
open Gpx.ComponentKit
open Gpx.FSharp
open Gpx.Styling

/// The main window's view. The view owns its state; Kit components render it and report changes back.
type MainView() =
    member val Count = 0 with get, private set
    member val DarkMode = false with get, private set

    interface IRender<MainView> with
        member this.Render(_, cx) =
            let colors = cx.KitTheme().Colors
            // string: with the .NET 10 SDK, any other type in an interpolation hole is formatted through reflection, and the
            // Native AOT publish warns.
            let clicks = $"Clicked {string this.Count} times"

            // Kit.Root paints the theme background and hosts dialogs, menus, popovers and toasts.
            Kit.Root(
                Ui.Div().SizeFull().Flex().FlexCol().Gap(16f).P(24f).Bg(colors.Background).TextColor(colors.Foreground)
                    .Child(Ui.Div().TextXl().Child("Hello from Gpx"))
                    // Plain text is in the accessibility tree as StaticText; Id + Role + AriaLabel make this line one stable, named node.
                    .Child(Ui.Div().Id("clicks").Role(AccessibilityRole.StaticText).AriaLabel(clicks).Child(clicks))
                    .Child(
                        Ui.Div().Flex().FlexRow().Gap(8f)
                            .Child(
                                Kit.Button("Click me").OnClick(cx.Listen(fun self _ _ cx ->
                                    self.Count <- self.Count + 1
                                    cx.Notify()))
                            )
                            .Child(
                                Kit.Button("Reset").Outline().OnClick(cx.Listen(fun self _ _ cx ->
                                    self.Count <- 0
                                    cx.Notify()))
                            )
                    )
                    .Child(
                        Kit.Switch("dark-mode", this.DarkMode).Label("Dark mode").OnChange(cx.Listen(fun self on _ cx ->
                            self.DarkMode <- on
                            cx.SetKitAppearance(if on then ThemeAppearance.Dark else ThemeAppearance.Light)
                            cx.Notify()))
                    )
            )
