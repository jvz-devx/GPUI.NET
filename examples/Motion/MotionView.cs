using Gpx;
using Gpx.ComponentKit;
using Gpx.Examples;

namespace MotionExample;

/// <summary>Three animated bars. GPUI equivalents: with_animation (gpui/src/elements/animation.rs, examples/animation.rs) and
/// with_spring. An animation asks for frames only while it runs; when nothing moves the window draws nothing.</summary>
public sealed class MotionView : IRender<MotionView>
{
    public const float TrackWidth = 400;
    public static readonly TimeSpan FillDuration = TimeSpan.FromMilliseconds(300);

    public int Runs { get; private set; }            // each run gets a new element id, which restarts the animation
    public bool Busy { get; private set; }
    public float SpringTarget { get; private set; }  // 0..1

    public IIntoElement Render(Window window, Context<MotionView> cx)
    {
        var c = cx.KitTheme().Colors;
        var self = cx.Entity;
        void Do(App app, Action<MotionView> f) => self.Update(app, (v, c2) => { f(v); c2.Notify(); });
        IIntoElement Track(string probe, IIntoElement bar) =>
            Ui.Div().W(Length.Px(TrackWidth)).H(Length.Px(24)).Bg(c.Muted).RoundedMd().Child(Probe.Wrap(probe, bar));
        Div Bar() => Ui.Div().H(Length.Px(24)).Bg(c.Primary).RoundedMd();

        // 1. one-shot, eased: 0 → 400 px in 300 ms after each click
        IIntoElement fill = Runs == 0
            ? Bar().W(Length.Px(0))
            : Bar().WithAnimation(("fill", Runs), new Animation(FillDuration).WithEasing(Easing.EaseOutQuint()),
                (d, t) => d.W(Length.Px(TrackWidth * t)));

        // 2. repeating while busy; when Busy turns off the element is plain again and frames stop
        IIntoElement pulse = Busy
            ? Bar().WithAnimation("pulse", new Animation(TimeSpan.FromMilliseconds(800)).Repeat().WithEasing(Easing.Bounce(Easing.EaseInOut)),
                (d, t) => d.W(Length.Px(40 + (TrackWidth - 40) * t)))
            : Bar().W(Length.Px(40));

        // 3. spring toward the chosen target; changing the target mid-flight keeps the velocity
        IIntoElement spring = Bar().WithSpring("spring", new SpringAnimation(SpringConfig.Default).From(0).To(SpringTarget * TrackWidth).WithEpsilon(0.25f),
            (d, x) => d.W(Length.Px(Math.Max(0, x))));

        static Div Label(string s) => Ui.Div().W(Length.Px(220)).Child(s);
        return Ui.Div().SizeFull().Flex().FlexCol().Gap4().P6().Bg(c.Background).TextColor(c.Foreground)
            .Child(Ui.Div().TextLg().Child("Motion"))
            .Child(Ui.Div().Flex().ItemsCenter().Gap3()
                .Child(Label("One-shot, ease-out (300 ms)"))
                .Child(Track("fill-bar", fill))
                .Child(Probe.Wrap("run", Kit.Button("Run").Small().Id("run").OnClick((_, _, app) => Do(app, v => v.Runs++)))))
            .Child(Ui.Div().Flex().ItemsCenter().Gap3()
                .Child(Label("Repeating while busy"))
                .Child(Track("pulse-bar", pulse))
                .Child(Probe.Wrap("busy", Kit.Switch("busy", Busy).Label("Busy").OnChange((on, _, app) => Do(app, v => v.Busy = on)))))
            .Child(Ui.Div().Flex().ItemsCenter().Gap3()
                .Child(Label("Spring"))
                .Child(Track("spring-bar", spring))
                .Child(Probe.Wrap("spring-0", Kit.Button("0%").Outline().Small().Id("spring-0").OnClick((_, _, app) => Do(app, v => v.SpringTarget = 0))))
                .Child(Probe.Wrap("spring-100", Kit.Button("100%").Outline().Small().Id("spring-100").OnClick((_, _, app) => Do(app, v => v.SpringTarget = 1)))))
            .Child(Ui.Div().TextSm().TextColor(c.MutedForeground)
                .Child($"frames drawn: {window.Diagnostics.Frames:N0} (stays put while nothing moves)"));
    }
}
