using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential: the decoded image cache keeps completed images in a linked recency list with a running byte total, moves an
// image to the end when it is requested again (skipping the move when it is already last) and evicts from the front while the
// total is over DecodedImageCacheBudget. The reference keeps a plain list of keys and sums their sizes on every trim. Operations
// go through the public App API: PreloadImage of decoded and loaded sources, DropImage, ImageState and the budget setter.
static class DifferentialImageCacheTests
{
    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("image cache: random preload, drop and budget sequences keep the images a scan of a recency list keeps", () =>
            Prop.ForAll(g => new Case(Enumerable.Range(0, Keys).Select(_ => (g.Int(1, 8), g.Int(1, 8))).ToArray(), g.List(1, 50, NextOp)), x =>
            {
                using var cx = TestAppContext.New(seed: 1);
                cx.Platform.ImageDecoder = bytes => Image(x.Sides[bytes[0]]);
                var app = cx.App;
                var model = new List<int>();   // least recently requested first
                long? budget = app.DecodedImageCacheBudget;
                int loads = 0;
                long Bytes(int key) => 4L * x.Sides[key].Item1 * x.Sides[key].Item2;

                void Trim()
                {
                    if (budget is not { } limit) return;
                    while (model.Count > 0 && model.Sum(Bytes) > limit) model.RemoveAt(0);
                }

                void Request(int key)
                {
                    if (model.Remove(key)) { model.Add(key); return; }
                    if (key >= Decoded) loads++;
                    if (Bytes(key) > budget) return;
                    model.Add(key);
                    Trim();
                }

                for (int step = 0; step < x.Ops.Count; step++)
                {
                    var op = x.Ops[step];
                    switch (op)
                    {
                        case Preload p:
                            app.PreloadImage(Source(p.Key, x.Sides));
                            Request(p.Key);
                            break;
                        case PreloadThenDrop p:
                            // A load still running when its image is dropped completes into nothing.
                            // A decoded source completes at once and can evict others first.
                            app.PreloadImage(Source(p.Key, x.Sides));
                            if (model.Contains(p.Key) || p.Key < Decoded) Request(p.Key);
                            else loads++;
                            app.DropImage(Source(p.Key, x.Sides));
                            model.Remove(p.Key);
                            break;
                        case Drop d:
                            app.DropImage(Source(d.Key, x.Sides));
                            model.Remove(d.Key);
                            break;
                        case SetBudget b:
                            app.DecodedImageCacheBudget = budget = b.Bytes;
                            Trim();
                            break;
                    }
                    cx.RunUntilParked();
                    string where = $"step {step} ({op})";
                    for (int key = 0; key < Keys; key++)
                        Assert.Equal(model.Contains(key) ? ImageLoadState.Loaded : ImageLoadState.None, app.ImageState(Source(key, x.Sides)),
                            $"{where}: image {key}");
                    Assert.Equal(model.Sum(Bytes), app.Core.Images.DecodedBytes, $"{where}: decoded bytes");
                    Assert.Equal(loads, app.Core.Images.Loads, $"{where}: background loads");
                }
            }, cases: 200));
    });

    // Keys below Decoded are sources that carry their decoded image; the rest load bytes in the background and decode them.
    const int Keys = 8, Decoded = 4;

    static DecodedImage Image((int W, int H) side) =>
        new([new ImageFrame(new RgbaImage(side.W, side.H, new byte[side.W * side.H * 4]), TimeSpan.Zero)]);

    static ImageSource Source(int key, (int, int)[] sides) => key < Decoded
        ? ImageSource.Image(Image(sides[key]), $"decoded-{key}")
        : ImageSource.Bytes($"loaded-{key}", [(byte)key]);

    sealed record Case((int W, int H)[] Sides, List<Op> Ops)
    {
        public override string ToString() =>
            $"sides [{string.Join(", ", Sides.Select(s => $"{s.W}x{s.H}"))}] ops [{string.Join(", ", Ops)}]";
    }

    abstract record Op;
    sealed record Preload(int Key) : Op;
    sealed record PreloadThenDrop(int Key) : Op;
    sealed record Drop(int Key) : Op;
    sealed record SetBudget(long? Bytes) : Op;

    static Op NextOp(Gen g) => g.Int(0, 11) switch
    {
        < 7 => new Preload(g.Int(0, Keys - 1)),
        7 => new PreloadThenDrop(g.Int(0, Keys - 1)),
        < 10 => new Drop(g.Int(0, Keys - 1)),
        _ => new SetBudget(g.Chance(0.1) ? null : g.Int(0, 900)),
    };
}
