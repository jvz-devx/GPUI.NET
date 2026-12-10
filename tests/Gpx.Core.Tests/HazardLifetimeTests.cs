using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// R11 lifetime hunt: callbacks must not outlive the entity, window or app that registered them.
static class HazardLifetimeTests
{
    public static void Register(TestRegistry tests)
    {
        // fix "R11-HAZ: Cancel app-level observers when the entity that registered them is released"
        tests.Test("regress/lifetime: app observers registered from an entity context stop when the entity is released", () =>
            Prop.ForAll(g => (Kind: g.Int(0, 5), FireBefore: g.Bool(), Owned: g.Bool()), input =>
            {
                using var test = TestAppContext.New();
                int calls = 0, fired = 0;
                Subscription? sub = null;
                var parent = test.New(() => new Counter());
                var observer = test.Update(app =>
                {
                    if (input.Owned) return parent.Update(app, (_, cx) => cx.New<Counter>(c => { sub = Observe(c, input.Kind, () => calls++); return new Counter(); }));
                    return app.New<Counter>(c => { sub = Observe(c, input.Kind, () => calls++); return new Counter(); });
                });
                test.RunUntilParked();
                if (input.FireBefore)
                {
                    Fire(test, input.Kind, ref fired);
                    Assert.Equal(1, calls, "a live entity's observer runs");
                }
                test.Update(app => (input.Owned ? (AnyEntity)parent : observer).Release(app));
                test.RunUntilParked();
                int before = calls;
                Fire(test, input.Kind, ref fired);
                Assert.Equal(before, calls, $"observer kind {input.Kind} ran after its entity was released");
                Assert.False(sub!.IsActive, "subscription still active after its entity was released");
            }, cases: 60));

        // fix "R11-HAZ: Load cached images outside the requesting spawn's scope"
        tests.Test("regress/lifetime: an image first requested from a cancelled spawn still finishes loading", () =>
            Prop.ForAll(g => (DelayMs: g.Int(1, 5000), Pixels: g.Int(1, 8)), input =>
            {
                using var test = TestAppContext.New();
                var source = ImageSource.Bytes($"cancelled-{input.Pixels}", HeadlessPng.Encode(new RgbaImage(input.Pixels, 1, new byte[input.Pixels * 4])));
                var owner = test.New(() => new Counter());
                test.Update(app => owner.Update(app, (_, cx) => cx.Spawn(async (_, a) =>
                {
                    try { await a.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(input.DelayMs)); }
                    catch (OperationCanceledException) { a.PreloadImage(source); }
                })));
                test.RunUntilParked();
                test.Update(app => owner.Release(app));
                test.RunUntilParked();
                Assert.True(test.App.ImageState(source) != ImageLoadState.None, "the cancelled spawn's cleanup requested the image");
                test.AdvanceClock(TimeSpan.FromSeconds(10));
                test.RunUntilParked();
                Assert.Equal(ImageLoadState.Loaded, test.App.ImageState(source), "a shared image load must not die with the requesting spawn");
            }, cases: 40));
    }

    sealed class Marker;
    sealed class Spawned;

    static Subscription Observe(Context<Counter> cx, int kind, Action hit) => kind switch
    {
        0 => cx.ObserveGlobal<Marker>(_ => hit()),
        1 => cx.ObserveAppearance(_ => hit()),
        2 => cx.ObserveKeyboardLayout(_ => hit()),
        3 => cx.OnThermalStateChange(_ => hit()),
        4 => cx.OnPowerModeChange(_ => hit()),
        _ => cx.ObserveNew<Spawned>((_, _, _) => hit()),
    };

    static void Fire(TestAppContext test, int kind, ref int fired)
    {
        bool flip = (fired++ & 1) == 0;
        switch (kind)
        {
            case 0: test.Update(app => app.SetGlobal(new Marker())); break;
            case 1: test.Platform.SimulateAppearanceChange(flip ? WindowAppearance.Dark : WindowAppearance.Light); break;
            case 2: test.Platform.SimulateKeyboardLayoutChange(new KeyboardLayout(flip ? "a" : "b", "layout")); break;
            case 3: test.Platform.SimulateThermalStateChange(flip ? ThermalState.Serious : ThermalState.Fair); break;
            case 4: test.Platform.SimulatePowerModeChange(flip ? PowerMode.LowPower : PowerMode.HighPower); break;
            default: test.Update(app => app.New(() => new Spawned())); break;
        }
        test.RunUntilParked();
    }
}
