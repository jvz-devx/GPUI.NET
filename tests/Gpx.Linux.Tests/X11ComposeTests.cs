using Gpx.Platform.Linux.Input;
using Gpx.Platform.Linux.Input.Ime;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class X11ComposeTests
{
    const uint Acute = 0xfe51, Grave = 0xfe50;

    public static void Register(TestRegistry t) => t.Group("ime/compose", t =>
    {
        t.Test("dead key marks once and composed key replaces the mark", () =>
        {
            using var compose = new X11Compose(new Engine(ComposeStatus.Composing, ComposeStatus.Composed), "fake");
            var h = new ImeTests.FakeHandler { Text = "ab", Selection = new(0, 1) };
            var first = compose.Press(Acute, h);
            Assert.True(first.ReplacesKeyChar);
            Assert.Null(first.KeyChar);
            Assert.Equal("´b", h.Text);
            Assert.Equal(new Utf16Range(0, 1), h.Marked);
            var second = compose.Press('e', h);
            Assert.True(second.ReplacesKeyChar);
            Assert.Equal("é", second.KeyChar);
            Assert.Equal("eacute", second.KeyName);
            // The window inserts the result only after dispatching the key. A compose engine cannot insert it twice.
            Assert.SequenceEqual(["mark:´@-"], h.Log);
            h.ReplaceTextInRange(null, second.KeyChar!);
            Assert.Equal("éb", h.Text);
            Assert.Null(h.Marked);
        });
        t.Test("cancel replays the cancelling key and commits the previous accent", () =>
        {
            var engine = new Engine(ComposeStatus.Composing, ComposeStatus.Cancelled, ComposeStatus.Composing);
            using var compose = new X11Compose(engine, "fake");
            var h = new ImeTests.FakeHandler();
            compose.Press(Acute, h);
            var cancel = compose.Press(Grave, h);
            Assert.False(cancel.ReplacesKeyChar);
            Assert.SequenceEqual([Acute, Grave, Grave], engine.Fed);
            Assert.Equal("´`", h.Text);
            Assert.True(compose.FocusOut(h));
            Assert.Equal("´", h.Text);
            Assert.Null(h.Marked);
        });
        t.Test("focus loss deletes the preedit and mouse press commits it once", () =>
        {
            var engine = new Engine(ComposeStatus.Composing, ComposeStatus.Composing);
            using var compose = new X11Compose(engine, "fake");
            var h = new ImeTests.FakeHandler();
            compose.Press(Acute, h);
            Assert.True(compose.FocusOut(h));
            Assert.Equal("", h.Text);
            compose.Press(Grave, h);
            Assert.True(compose.MouseDown(h));
            Assert.False(compose.MouseDown(h));
            Assert.Equal("`", h.Text);
            Assert.Null(h.Marked);
            Assert.Equal(2, engine.Resets);
        });
        t.Test("IM preedit or commit takes over a pending local accent", () =>
        {
            using var compose = new X11Compose(new Engine(ComposeStatus.Composing, ComposeStatus.Composing), "fake");
            var target = new ImeTests.FakeTarget();
            using var im = new ImeController(target, compose.Reset);
            compose.Press(Acute, target.Handler);
            im.Preedit("に", 1);
            Assert.False(compose.MouseDown(target.Handler));
            im.Commit("日");
            compose.Press(Grave, target.Handler);
            im.Commit("本");
            Assert.False(compose.MouseDown(target.Handler));
            Assert.Equal("日本", target.Handler.Text);
            Assert.Null(target.Handler.Marked);
        });
        t.Test("missing table leaves ordinary keys and an unrelated mark alone", () =>
        {
            using var compose = new X11Compose(null, "unavailable");
            var h = new ImeTests.FakeHandler { Text = "x", Marked = new(0, 1) };
            Assert.False(compose.Press('a', h).ReplacesKeyChar);
            Assert.False(compose.FocusOut(h));
            Assert.False(compose.MouseDown(h));
            Assert.Equal(new Utf16Range(0, 1), h.Marked);
            Assert.Equal(0, h.Log.Count);
        });
        t.LinuxTest("xkbcommon reads a private table and returns the full multibyte result", () =>
        {
            if (!OperatingSystem.IsLinux()) return;
            string expected = new string('é', 41);
            using var compose = new X11Compose(XkbComposeEngine.FromText(
                $"<Multi_key> <a> <b> : \"{expected}\"\n<dead_acute> <e> : \"é\" eacute\n"), "test table");
            var h = new ImeTests.FakeHandler();
            Assert.Equal(ComposeStatus.Composing, compose.Press(0xff20, h).Status);
            Assert.Equal(ComposeStatus.Composing, compose.Press('a', h).Status);
            var result = compose.Press('b', h);
            Assert.Equal(ComposeStatus.Composed, result.Status);
            Assert.Equal(expected, result.KeyChar);
            Assert.Null(result.KeyName);
            compose.Press(Acute, h);
            Assert.Equal("´", h.Text);
            Assert.Equal("eacute", compose.Press('e', h).KeyName);
        });
    });

    sealed class Engine(params ComposeStatus[] steps) : IComposeEngine
    {
        public readonly List<uint> Fed = [];
        public int Resets;
        public ComposeStatus Status { get; private set; }
        public string? Utf8 => Status == ComposeStatus.Composed ? "é" : null;
        public uint Keysym => Status == ComposeStatus.Composed ? 0x00e9u : 0u;
        public string? KeysymName(uint keysym) => keysym == 0x00e9 ? "eacute" : null;
        public void Feed(uint keysym) { Status = steps[Fed.Count]; Fed.Add(keysym); }
        public void Reset() { Resets++; Status = ComposeStatus.Nothing; }
        public void Dispose() { }
    }
}
