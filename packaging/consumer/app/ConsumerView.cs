using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;

namespace GpxConsumer;

/// <summary>The consumer's only view: a few Gpx.Kit components with app-owned state and anchors the self-test can click.</summary>
public sealed class ConsumerView : IRender<ConsumerView>
{
    public int Clicks { get; private set; }
    public bool Notify { get; private set; }
    public bool Accepted { get; private set; }
    public KitAnchor ButtonAnchor { get; } = new();
    public KitAnchor SwitchAnchor { get; } = new();
    public KitAnchor CheckboxAnchor { get; } = new();

    public IIntoElement Render(Window window, Context<ConsumerView> cx)
    {
        var c = cx.KitTheme().Colors;
        return Kit.Root(Ui.Div().Id("root").SizeFull().Flex().FlexCol().Gap(12).P(16).Bg(c.Background).TextColor(c.Foreground)
            // Id + Role + label: the click count is in the accessibility tree, so the Gpx.Testing consumer tests (packaging/consumer/uitests) can find it.
            .Child(Ui.Div().Id("count").Role(AccessibilityRole.StaticText).AriaLabel($"{Clicks} click(s)").AccessibilityId("count").Child($"Gpx consumer: {Clicks} click(s)"))
            .Child(Ui.Div().Flex().FlexRow().ItemsCenter().Gap(12)
                .Child(Kit.Button("Click me").Id("click").OnClick((_, w, _) => { Clicks++; w.Refresh(); }).AnchoredBy(ButtonAnchor)))
            .Child(Kit.Switch("notify", Notify).Label("Notifications").OnChange((v, w, _) => { Notify = v; w.Refresh(); }).AnchoredBy(SwitchAnchor))
            .Child(Kit.Checkbox("accept", Accepted).Label("Accept").OnChange((v, w, _) => { Accepted = v; w.Refresh(); }).AnchoredBy(CheckboxAnchor)));
    }
}
