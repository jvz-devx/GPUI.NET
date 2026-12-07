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

        group.Test("FileAssetSource rejects sibling prefixes and parent traversal for Load and List", () =>
        {
            var parent = Directory.CreateTempSubdirectory("gpx-assets-boundary-");
            try
            {
                var root = parent.CreateSubdirectory("root");
                var sibling = parent.CreateSubdirectory("root2");
                root.CreateSubdirectory("nested");
                string outside = Path.Combine(sibling.FullName, "secret.bin");
                File.WriteAllBytes(outside, [0x01]);
                File.WriteAllBytes(Path.Combine(parent.FullName, "parent.bin"), [0x02]);
                File.WriteAllBytes(Path.Combine(root.FullName, "inside.bin"), [0x03]);

                var source = new FileAssetSource(root.FullName);
                Assert.Null(source.Load("../root2/secret.bin"));
                Assert.Null(source.Load("../parent.bin"));
                Assert.Null(source.Load(outside));
                Assert.Equal(0, source.List("../root2").Count);
                Assert.Equal(0, source.List("../").Count);
                Assert.Equal(0, source.List(sibling.FullName).Count);
                Assert.SequenceEqual(new byte[] { 0x03 }, Assert.NotNull(source.Load("nested/../inside.bin")));
                Assert.SequenceEqual(new[] { "inside.bin" }, source.List("nested/../"));
            }
            finally { parent.Delete(recursive: true); }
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
