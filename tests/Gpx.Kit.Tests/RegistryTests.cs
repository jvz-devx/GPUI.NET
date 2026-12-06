using System.Security.Cryptography;
using System.Text.Json;
using Gpx.Testing;

namespace Gpx.ComponentKit.Tests;

/// <summary>
/// The ./gx add copy-source registry (src/Gpx.Kit/registry.json) stays in sync with the component files: every listed file exists,
/// its sha256 matches fileHashes (update the hash when you change a component), every type it lists is declared in its files,
/// requires/aliases point at real entries, and every file in Components/ is either listed or explained in notCopyable.
/// </summary>
static class RegistryTests
{
    // src/Gpx.Kit as of this build: the csproj copies registry.json and Components/*.cs to testdata/src/Gpx.Kit/ next to the binary
    // (build and publish), so a published test binary checks the same files without the source checkout; else the checkout's.
    static string KitDir() => Path.GetDirectoryName(TestFiles.Find("src/Gpx.Kit/registry.json"))!;

    static string Sha256(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    public static void Register(TestRegistry t) => t.Group("registry", t =>
    {
        t.Test("registry.json matches the component sources (files, sha256, types, requires, aliases)", () =>
        {
            var kit = KitDir();
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(kit, "registry.json")));
            var root = doc.RootElement;
            var components = root.GetProperty("components");
            var hashes = root.GetProperty("fileHashes");
            var order = root.GetProperty("order").EnumerateArray().Select(e => e.GetString()!).ToList();
            var ids = components.EnumerateObject().Select(p => p.Name).ToList();
            Assert.SequenceEqual(ids.OrderBy(x => x), order.OrderBy(x => x), "order lists every component once");
            var listed = new HashSet<string>();
            var stale = new List<string>();
            foreach (var c in components.EnumerateObject())
            {
                var files = c.Value.GetProperty("files").EnumerateArray().Select(e => e.GetString()!).ToList();
                Assert.True(files.Count > 0, c.Name + " lists no files");
                var text = "";
                foreach (var f in files)
                {
                    var path = Path.Combine(kit, f);
                    Assert.True(File.Exists(path), $"{c.Name}: {f} does not exist");
                    listed.Add(f);
                    text += File.ReadAllText(path);
                    if (!hashes.TryGetProperty(f, out var h)) stale.Add(f + " (no hash)");
                    else if (h.GetString() != Sha256(path)) stale.Add($"{f} (registry {h.GetString()![..12]}…, file {Sha256(path)[..12]}…)");
                }
                foreach (var type in c.Value.GetProperty("types").EnumerateArray().Select(e => e.GetString()!))
                    Assert.True(new[] { "class ", "enum ", "record ", "struct " }.Any(k => text.Contains(k + type + " ") || text.Contains(k + type + "<") || text.Contains(k + type + "(") || text.Contains(k + type + "\n") || text.Contains(k + type + "\r")),
                        $"{c.Name}: type {type} is not declared in {string.Join(", ", files)}");
                foreach (var req in c.Value.GetProperty("requires").EnumerateArray().Select(e => e.GetString()!))
                    Assert.True(ids.Contains(req), $"{c.Name} requires unknown entry {req}");
            }
            Assert.True(stale.Count == 0, "fileHashes out of date (a component changed; update src/Gpx.Kit/registry.json): " + string.Join("; ", stale));
            foreach (var a in root.GetProperty("aliases").EnumerateObject())
                Assert.True(ids.Contains(a.Value.GetString()!), $"alias {a.Name} points at unknown entry {a.Value.GetString()}");
            var notCopyable = root.GetProperty("notCopyable").EnumerateObject().Select(p => p.Name).ToList();
            foreach (var file in Directory.GetFiles(Path.Combine(kit, "Components"), "*.cs"))
            {
                var rel = "Components/" + Path.GetFileName(file);
                var stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                Assert.True(listed.Contains(rel) || notCopyable.Contains(stem), $"{rel} is neither in the registry nor in notCopyable");
            }
            Assert.SequenceEqual(listed.OrderBy(x => x), hashes.EnumerateObject().Select(p => p.Name).OrderBy(x => x), "fileHashes has exactly the listed files");
        });
    });
}
