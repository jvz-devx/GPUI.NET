using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;
using static Gpx.StyleTests.H;

namespace Gpx.StyleTests;

/// <summary>Typed theme tokens and runtime switching (.NET convenience; GPUI has no built-in theme).</summary>
static class ThemeTests
{
    static IIntoElement CardView(Context<FnView> c) =>
        Ui.Div().Flex().P4().Apply(c.Theme().AppRoot()).SizeFull()
            .Child(Ui.Div().Apply(c.Theme().Card()).W(120).H(40).Child("hi"));

    static Quad? Find(Scene s, Rgba bg)
    {
        foreach (var q in s.Quads.AsSpan()) if (q.Background.Kind == BackgroundKind.Solid && q.Background.Color0 == bg) return q;
        return null;
    }
    static List<Bounds> Geometry(Scene s) => s.Quads.AsSpan().ToArray().OrderBy(q => q.Order).Select(q => q.Bounds)
        .Concat(s.Shadows.AsSpan().ToArray().Select(q => q.Bounds)).Concat(s.MonochromeSprites.AsSpan().ToArray().Select(q => q.Bounds)).ToList();

    public static void Register(TestRegistry t) => t.Group("theme", t =>
    {
        t.Test("default theme is Light; SetTheme re-renders every window with the new tokens", () =>
        {
            var (cx, _) = Open((v, w, c) => CardView(c));
            Assert.Equal(Theme.Light, cx.App.Theme());
            Assert.True(Find(cx.Scene()!, Theme.Light.Colors.Surface) is not null, "card uses the light surface");
            cx.Update(app => app.SetTheme(Theme.Dark));
            cx.RunUntilParked();
            var s = cx.Scene()!;
            Assert.True(Find(s, Theme.Dark.Colors.Surface) is not null, "card uses the dark surface after the switch");
            Assert.True(Find(s, Theme.Light.Colors.Surface) is null, "no light surface left");
            Assert.Equal(Theme.Dark.Colors.Text, s.MonochromeSprites[0].Color, "text color token follows the theme");
            cx.Dispose();
        });
        t.Test("switching light → dark changes paint only: identical geometry, different colors", () =>
        {
            var (cx, _) = Open((v, w, c) => CardView(c));
            var light = cx.Scene()!;
            cx.Update(app => app.SetTheme(Theme.Dark)); cx.RunUntilParked();
            var dark = cx.Scene()!;
            Assert.SequenceEqual(Geometry(light), Geometry(dark));
            Assert.NotEqual(Snapshot.Text(light), Snapshot.Text(dark));
            cx.Dispose();
        });
        t.Test("a spacing token change relayouts (card padding 1rem → 2rem moves the text)", () =>
        {
            var (cx, _) = Open((v, w, c) => CardView(c));
            float x0 = cx.Scene()!.MonochromeSprites[0].Bounds.Left;
            cx.Update(app => app.SetTheme(Theme.Light with { Name = "Roomy", Spacing = new ThemeSpacing { Md = Length.Rems(2) } }));
            cx.RunUntilParked();
            float x1 = cx.Scene()!.MonochromeSprites[0].Bounds.Left;
            Assert.Near(16, x1 - x0, 0.01f, "root p_4 is fixed; card padding token 1rem → 2rem moves the text by 16px");
            cx.Dispose();
        });
        t.Test("ObserveTheme fires with the new theme; setting the same theme is a no-op", () =>
        {
            var (cx, _) = Open((v, w, c) => CardView(c));
            var seen = new List<string>();
            var sub = cx.App.ObserveTheme((th, _) => seen.Add(th.Name));
            cx.Update(app => app.SetTheme(Theme.Dark)); cx.RunUntilParked();
            int draws = cx.PlatformWindow().DrawCount;
            cx.Update(app => app.SetTheme(Theme.Dark)); cx.RunUntilParked();
            Assert.Equal(draws, cx.PlatformWindow().DrawCount, "same theme: no new frame");
            Assert.Equal(Theme.Light, cx.Update(app => app.ToggleTheme()));
            cx.RunUntilParked();
            Assert.SequenceEqual(["Gpx Dark", "Gpx Light"], seen);
            sub.Dispose();
            cx.Update(app => app.SetTheme(Theme.Dark)); cx.RunUntilParked();
            Assert.Equal(2, seen.Count, "disposed subscription stops notifications");
            cx.Dispose();
        });
        t.Test("themes are immutable records: with-expressions derive variants", () =>
        {
            var rose = Theme.Light with { Name = "Rose", Colors = Theme.Light.Colors with { Accent = Rgba.FromRgb(0xE11D48) } };
            Assert.Equal(Rgba.FromRgb(0x2563EB), Theme.Light.Colors.Accent);
            Assert.Equal(Rgba.FromRgb(0xE11D48), rose.Colors.Accent);
            Assert.Equal(Theme.Light.Spacing, rose.Spacing);
            Assert.Equal(Theme.Light.Typography, Theme.Dark.Typography);
        });
        t.Test("theme presets resolve to the documented tokens", () =>
        {
            var th = Theme.Light;
            var card = th.Card().Build();
            Assert.Equal(Background.Solid(th.Colors.Surface), card.Background);
            Assert.Equal(th.Colors.Border, card.BorderColor);
            Assert.Equal(th.Radii.Md, card.RadiusTopLeft);
            Assert.Equal(th.Spacing.Md, card.PaddingLeft);
            Assert.True(card.BoxShadows is { Count: > 0 }, "card has the shadow_sm layers");
            var btn = th.ButtonPrimary().Then(th.ButtonPrimaryHover()).Build();
            Assert.Equal(Background.Solid(th.Colors.AccentHover), btn.Background);
            Assert.Equal(th.Colors.TextOnAccent, btn.Text.Color);
            Assert.Equal(CursorStyle.PointingHand, btn.Cursor);
        });
    });
}
