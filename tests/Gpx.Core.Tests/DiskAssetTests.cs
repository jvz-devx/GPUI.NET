using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class DiskAssetTests
{
    public static void Register(TestRegistry tests) => tests.Group("disk-assets", group =>
    {
        group.Test("FileAssetSource reads bytes and lists sorted root-relative paths", () =>
        {
            var root = Directory.CreateTempSubdirectory("gpx-assets-");
            try
            {
                Directory.CreateDirectory(Path.Combine(root.FullName, "icons", "nested"));
                byte[] expected = [0x00, 0x7f, 0xff];
                File.WriteAllBytes(Path.Combine(root.FullName, "icons", "z.bin"), expected);
                File.WriteAllBytes(Path.Combine(root.FullName, "icons", "nested", "a.bin"), [0x01]);
                File.WriteAllBytes(Path.Combine(root.FullName, "outside-icons.bin"), [0x02]);

                var source = new FileAssetSource(root.FullName);
                Assert.SequenceEqual(expected, Assert.NotNull(source.Load("icons/z.bin")));
                Assert.SequenceEqual(new[] { "icons/nested/a.bin", "icons/z.bin" }, source.List("icons"));
                Assert.Null(source.Load("icons/missing.bin"));
                Assert.Equal(0, source.List("missing").Count);
            }
            finally { root.Delete(recursive: true); }
        });

        group.Test("App.LoadAsset prefers its provider and falls back to disk on a miss", () =>
        {
            var root = Directory.CreateTempSubdirectory("gpx-assets-");
            try
            {
                using var context = TestAppContext.New();
                var path = Path.Combine(root.FullName, "image.bin");
                byte[] disk = [0x02];
                byte[] bundled = [0x03];
                File.WriteAllBytes(path, disk);

                Assert.SequenceEqual(disk, Assert.NotNull(context.App.LoadAsset(path)), "no provider");
                context.App.AssetSource = new MemoryAssetSource().Add(path, bundled);
                Assert.SequenceEqual(bundled, Assert.NotNull(context.App.LoadAsset(path)), "provider wins");
                context.App.AssetSource = new MemoryAssetSource();
                Assert.SequenceEqual(disk, Assert.NotNull(context.App.LoadAsset(path)), "provider miss falls back to disk");
                Assert.Null(context.App.LoadAsset(Path.Combine(root.FullName, "missing.bin")));
            }
            finally { root.Delete(recursive: true); }
        });
    });
}
