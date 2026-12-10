using System.Text;
using System.Text.Json.Serialization;
using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

[JsonSerializable(typeof(int[]))]
internal sealed partial class MacClipboardJson : JsonSerializerContext;

/// <summary>
/// Lane M2, SS6 clipboard parity on real NSPasteboards (upstream gpui_macos pasteboard.rs tests + platform.rs find pasteboard). Every test
/// runs on two private named pasteboards made for this process (never the general or the system Find pasteboard; the group asserts that
/// before the first write) and releases them at the end.
/// </summary>
static class MacClipboardTests
{
    static MacPlatform P => WindowTests.P;
    static IPlatformBackend IP => P;

    public static void Register(TestRegistry t) => t.Group("clipboard", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("M2/SS6: text items round-trip with and without metadata on a private pasteboard (never the general one)", () => WithPrivate(() =>
        {
            Assert.Null(IP.ReadFromClipboard(), "fresh private pasteboard is empty");
            var plain = ClipboardItem.FromString("1");
            IP.WriteToClipboard(plain);
            Assert.Equal(plain, IP.ReadFromClipboard());
            Assert.Equal("1", P.ReadClipboardText(), "the plain-text API sees the same pasteboard");
            Assert.True(!MacPlatform.PasteboardTypes().Contains(MacPasteboard.MetadataType), "no metadata types without metadata");

            var meta = ClipboardItem.FromStringWithJsonMetadata("2", new[] { 3, 4 }, MacClipboardJson.Default.Int32Array);
            IP.WriteToClipboard(meta);
            var back = IP.ReadFromClipboard();
            Assert.Equal(meta, back);
            Assert.Equal("[3,4]", back!.Metadata);
            Assert.SequenceEqual(new[] { 3, 4 }, ((ClipboardString)back.Entries[0]).MetadataJson(MacClipboardJson.Default.Int32Array)!);
            var types = MacPlatform.PasteboardTypes();
            Assert.True(types.Contains(MacPasteboard.StringType) && types.Contains(MacPasteboard.TextHashType) && types.Contains(MacPasteboard.MetadataType),
                string.Join(",", types));

            foreach (var s in new[] { "", "héllo\0世界🦀", "a\r\nb\nc" })
            {
                var item = ClipboardItem.FromString(s);
                IP.WriteToClipboard(item);
                Assert.Equal(item, IP.ReadFromClipboard(), $"round-trip of {s.Length} chars");
            }
        }));

        t.Test("M2/SS6: text written by another app reads without metadata; a stale metadata hash is dropped", () => WithPrivate(() =>
        {
            MacPlatform.SimulateForeignWrite(MacPasteboard.StringType, Encoding.UTF8.GetBytes("note copied in another program"));
            Assert.Equal(ClipboardItem.FromString("note copied in another program"), IP.ReadFromClipboard());

            IP.WriteToClipboard(ClipboardItem.FromStringWithMetadata("mine", "{\"k\":1}"));
            // Another writer replaces only the text type (the hash/metadata types stay): the hash no longer matches.
            MacPlatform.SimulateForeignAdd(MacPasteboard.StringType, Encoding.UTF8.GetBytes("theirs"));
            var item = IP.ReadFromClipboard();
            Assert.Equal(ClipboardItem.FromString("theirs"), item, "metadata dropped when the text hash is stale");
            Assert.Null(item!.Metadata);
        }));

        t.Test("M2/SS6: image items write their UTI; reading prefers PNG over TIFF like upstream's format order", () => WithPrivate(() =>
        {
            byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 1, 2, 3];
            var img = ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Png, png));
            IP.WriteToClipboard(img);
            var pngTypes = MacPlatform.PasteboardTypes();
            Assert.Equal("public.png", pngTypes[0], "written under its UTI (AppKit may add its own derived types after it): " + string.Join(", ", pngTypes));
            var back = IP.ReadFromClipboard();
            Assert.Equal(img, back);
            Assert.Equal(new ClipboardImage(ImageFormat.Png, png).Id, back!.Image!.Id, "image id = content hash");
            Assert.Null(back.Text, "an image item has no text");

            var report = new List<string>();
            foreach (var f in ImageFormats.All)
            {
                var one = ClipboardItem.FromImage(new ClipboardImage(f, [1, 2, (byte)f]));
                IP.WriteToClipboard(one);
                var got = IP.ReadFromClipboard();
                report.Add($"{f}: types=[{string.Join(", ", MacPlatform.PasteboardTypes())}] read={got}");
                Assert.Equal(one, got, $"{f} ({MacPasteboard.Uti(f)}) round-trip; AppKit adds derived types (TIFF) that convert to nothing for these bytes and are skipped: {report[^1]}");
            }
            Console.WriteLine("[clip] " + string.Join("\n[clip] ", report));

            MacPlatform.SimulateForeignWrite("public.tiff", [7, 7]);
            MacPlatform.SimulateForeignAdd("public.png", [9, 9]);
            Assert.Equal(ImageFormat.Png, IP.ReadFromClipboard()!.Image!.Format, "PNG first");
        }));

        t.Test("M2/SS6: a Finder file copy reads as paths + their text; a lone paths item is not written (as upstream)", () => WithPrivate(() =>
        {
            string[] paths = ["/tmp/gpx m2/a b.txt", "/tmp/c.txt"];
            MacPlatform.SimulateFileCopy(paths);
            var item = IP.ReadFromClipboard()!;
            Assert.Equal(2, item.Entries.Count, item.ToString());
            Assert.SequenceEqual(paths, item.Paths!);
            Assert.True(item.Entries[1] is ClipboardString { Text: "/tmp/gpx m2/a b.txt\n/tmp/c.txt" }, item.ToString());
            Assert.Equal("/tmp/gpx m2/a b.txt\n/tmp/c.txt", item.Text, "text = the string entry");

            IP.WriteToClipboard(ClipboardItem.FromString("keep"));
            long before = MacPlatform.PasteboardChangeCount();
            IP.WriteToClipboard(ClipboardItem.FromPaths(paths));
            Assert.Equal(before, MacPlatform.PasteboardChangeCount(), "nothing written");
            Assert.Equal("keep", IP.ReadFromClipboard()!.Text);
        }));

        t.Test("M2/SS6: several entries write one combined string (first metadata); an empty item clears", () => WithPrivate(() =>
        {
            IP.WriteToClipboard(new ClipboardItem(new ClipboardString("a", "m1"), new ClipboardImage(ImageFormat.Png, [1]), new ClipboardString("b", "m2")));
            Assert.Equal(ClipboardItem.FromStringWithMetadata("ab", "m1"), IP.ReadFromClipboard());
            IP.WriteToClipboard(new ClipboardItem());
            Assert.Equal(0, MacPlatform.PasteboardTypes().Count, "cleared");
            Assert.Null(IP.ReadFromClipboard());
            Assert.Null(P.ReadClipboardText());
        }));

        t.Test("M2/SS6: the Find pasteboard is separate (private in tests); async read completes with the same item; App wrappers", () => WithPrivate(() =>
        {
            Assert.True(MacPlatform.FindPasteboardName is { Length: > 0 } n && n != MacPlatform.PasteboardName, "private find pasteboard in use");
            IP.WriteToClipboard(ClipboardItem.FromString("clip"));
            Assert.Null(IP.ReadFromFindPasteboard(), "find pasteboard untouched by clipboard writes");
            var find = ClipboardItem.FromStringWithMetadata("needle", "{\"case\":true}");
            IP.WriteToFindPasteboard(find);
            Assert.Equal(find, IP.ReadFromFindPasteboard());
            Assert.Equal("clip", IP.ReadFromClipboard()!.Text, "clipboard untouched by find writes");
            Assert.True(MacPlatform.PasteboardTypes(find: true).Contains(MacPasteboard.MetadataType), "metadata on the find pasteboard too");

            var task = IP.ReadFromClipboardAsync();
            Assert.True(task.IsCompletedSuccessfully, "synchronous on macOS");
            Assert.Equal(ClipboardItem.FromString("clip"), task.Result);

            var app = Gpx.Application.New(P).App;
            app.WriteToClipboard(ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Gif, [4, 2])));
            Assert.Equal(ImageFormat.Gif, app.ReadFromClipboard()!.Image!.Format);
            app.WriteToFindPasteboard(ClipboardItem.FromString("again"));
            Assert.Equal("again", app.ReadFromFindPasteboard()!.Text);
            Assert.Null(app.ReadFromPrimary(), "no PRIMARY selection on macOS");
        }));
    });

    /// <summary>Runs f on fresh private pasteboards; restores the previous ones (or releases them) afterwards.</summary>
    static void WithPrivate(Action f)
    {
        _ = P;   // the platform exists (its constructor may select GPX_PASTEBOARD_NAME)
        var (prev, prevFind) = (MacPlatform.PasteboardName, MacPlatform.FindPasteboardName);
        var id = $"gpx.m2.clip.{Environment.ProcessId}.{Guid.NewGuid():N}";
        MacPlatform.UsePrivatePasteboards(id, id + ".find");
        try
        {
            Assert.True(MacPlatform.PasteboardName == id && MacPlatform.FindPasteboardName == id + ".find", "private pasteboards selected");
            f();
        }
        finally
        {
            if (prev is not null && prevFind is not null) MacPlatform.UsePrivatePasteboards(prev, prevFind);
            else MacPlatform.ReleasePrivatePasteboards();
        }
    }
}
