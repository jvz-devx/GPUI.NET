/// A switch for the app theme.
module Gpx.FSharp.Tests.Samples.ThemeSwitch

open Gpx
open Gpx.ComponentKit
open Gpx.Styling
open Gpx.FSharp

type ThemeView() =
    interface IRender<ThemeView> with
        member _.Render(_, cx) =
            let theme = cx.Theme()

            Ui.Div().P4().Bg(theme.Colors.Background).TextColor(theme.Colors.Text)
                .Child(
                    Kit.Switch("dark", (theme.Appearance = ThemeAppearance.Dark)).Label("Dark theme")
                        .OnChange(fun dark _ cx -> cx.SetTheme(if dark then Theme.Dark else Theme.Light))
                )
