using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class DiskAssetTests
{
    public static void Register(TestRegistry tests)
    {
        // 8806747: Load accepted sibling-prefix escapes ("../root2/x" from ".../root") and List had no containment check.
        tests.Test("regress/assets: FileAssetSource loads and lists only paths inside its root", () =>
        {
            var parent = Directory.CreateTempSubdirectory("gpx-assets-boundary-");
            try
            {
                var root = parent.CreateSubdirectory("root");
                root.CreateSubdirectory("nested");
                File.WriteAllBytes(Path.Combine(parent.CreateSubdirectory("root2").FullName, "secret.bin"), [0x01]);
                File.WriteAllBytes(Path.Combine(parent.FullName, "parent.bin"), [0x02]);
                File.WriteAllBytes(Path.Combine(root.FullName, "inside.bin"), [0x03]);
                var source = new FileAssetSource(root.FullName);
                void Check(string path, bool rooted)
                {
                    string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, root.FullName));
                    bool inside = !rooted && (full == root.FullName || full.StartsWith(root.FullName + Path.DirectorySeparatorChar, StringComparison.Ordinal));
                    var load = source.Load(path);
                    if (inside && File.Exists(full)) Assert.SequenceEqual(File.ReadAllBytes(full), Assert.NotNull(load), path);
                    else Assert.Null(load, $"Load({path})");
                    var list = source.List(path);
                    IEnumerable<string> expected = inside && Directory.Exists(full) ? Directory.GetFiles(full, "*", SearchOption.AllDirectories)
                        .Select(f => Path.GetRelativePath(root.FullName, f).Replace('\\', '/')).Order(StringComparer.Ordinal) : [];
                    Assert.SequenceEqual(expected, list, $"List({path})");
                }
                // The inputs of the example this property replaced run first: the relative sibling-prefix and parent escapes,
                // absolute paths into the sibling, and the in-root paths through "nested/.." (Load gives 0x03, List gives inside.bin).
                foreach (string path in new[] { "../root2/secret.bin", "../parent.bin", "../root2", "../", "nested/../inside.bin", "nested/../" })
                    Check(path, rooted: false);
                foreach (string path in new[] { Path.Combine(parent.FullName, "root2", "secret.bin"), Path.Combine(parent.FullName, "root2") })
                    Check(path, rooted: true);
                string[] segments = [".", "..", "..", "root", "root2", "root2", "nested", "inside.bin", "secret.bin", "parent.bin", ""];
                Prop.ForAll(g => (Rooted: g.Chance(0.2), Path: string.Join("/", g.List(1, 4, g => g.Pick(segments)))),
                    c => Check(c.Rooted ? parent.FullName + "/" + c.Path : c.Path, c.Rooted));
            }
            finally { parent.Delete(recursive: true); }
        });
        RegisterAssets(tests);
    }

    static void RegisterAssets(TestRegistry tests) => tests.Group("disk-assets", group =>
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
