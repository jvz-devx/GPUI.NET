using Gpx;
using Gpx.ComponentKit;
using Gpx.Styling;

namespace GpxAppNamespace;

/// <summary>The main window's view. The view owns its state; Kit components render it and report changes back.</summary>
public sealed class MainView : IRender<MainView>
{
    public int Count { get; private set; }
    public bool DarkMode { get; private set; }

    public IIntoElement Render(Window window, Context<MainView> cx)
    {
        var colors = cx.KitTheme().Colors;
        string clicks = $"Clicked {Count} times";

        // Kit.Root paints the theme background and hosts dialogs, menus, popovers and toasts.
        return Kit.Root(Ui.Div().SizeFull().Flex().FlexCol().Gap(16).P(24).Bg(colors.Background).TextColor(colors.Foreground)
            .Child(Ui.Div().TextXl().Child("Hello from Gpx"))
            // Plain text is in the accessibility tree as StaticText; Id + Role + AriaLabel make this line one stable, named node.
            .Child(Ui.Div().Id("clicks").Role(AccessibilityRole.StaticText).AriaLabel(clicks).Child(clicks))
            .Child(Ui.Div().Flex().FlexRow().Gap(8)
                .Child(Kit.Button("Click me").OnClick(cx.Listener<ClickEvent>((self, _, _, c) => { self.Count++; c.Notify(); })))
                .Child(Kit.Button("Reset").Outline().OnClick(cx.Listener<ClickEvent>((self, _, _, c) => { self.Count = 0; c.Notify(); }))))
            .Child(Kit.Switch("dark-mode", DarkMode).Label("Dark mode").OnChange(cx.Listener<bool>((self, on, _, c) =>
            {
                self.DarkMode = on;
                c.SetKitAppearance(on ? ThemeAppearance.Dark : ThemeAppearance.Light);
                c.Notify();
            }))));
    }
}
