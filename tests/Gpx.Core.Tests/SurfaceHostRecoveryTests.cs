using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class SurfaceHostRecoveryTests
{
    public static void Register(TestRegistry tests) => tests.Group("surface host recovery", tests =>
    {
        tests.Test("one submission survives an unsupported renderer and draws on a fresh host", () =>
        {
            var platform = new SwitchingPlatform();
            var core = new AppCore(platform);
            using var source = SurfaceSource.Create(core.Root);
            var window = Window.Open(core, new WindowOptions(), (_, app) =>
                app.New(() => new FnView((_, _, _) => Ui.Surface(source).Size(16)))).Window;
            var first = new FakeHost();
            platform.Window.SurfaceHost = first;
            window.Draw();
            var frame = source.TryBeginFrame()!;
            frame.Pixels.Fill(42);
            Assert.True(frame.Submit());
            window.Draw();
            Assert.Equal(frame.Generation, platform.Window.DrawnGeneration);
            Assert.Equal(1, first.Uploads);

            var target = source.TryCreateNativeTarget(out _)!;
            Assert.True(source.PresentNative(target));
            platform.Window.SurfaceHost = null;
            window.Draw();
            Assert.Equal(SurfaceStatus.Unsupported, source.Status);
            Assert.True(source.LastError is not null);
            Assert.Equal(0ul, platform.Window.DrawnGeneration);

            var replacement = new FakeHost();
            platform.Window.SurfaceHost = replacement;
            window.Draw();
            Assert.Equal(frame.Generation, replacement.Generation);
            Assert.Equal(frame.Generation, platform.Window.DrawnGeneration);
            Assert.Equal((byte)42, replacement.Pixel);
            Assert.Equal(SurfaceStatus.Active, source.Status);
            Assert.True(source.LastError is null);
            Assert.False(target.IsValid);
            Assert.False(source.PresentNative(target));
            Assert.True(source.NativeTarget is null);
            window.Draw();
            Assert.Equal(1, replacement.Uploads);
            Assert.True(source.TryCreateNativeTarget(out _) is { IsValid: true });
            window.Close();
        });
    });

    sealed class FakeHost : ISurfaceHost, INativeSurfaceHost
    {
        public int Uploads;
        public ulong Generation;
        public byte Pixel;

        public void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
        {
            Uploads++;
            Generation = generation;
            Pixel = rgba[0];
        }

        public void DestroySurface(SurfaceId id) => Generation = 0;
        public INativeSurfaceTarget CreateNativeTarget(SurfaceId id, IntSize size) => new FakeTarget(id, size);
    }

    sealed class FakeTarget(SurfaceId id, IntSize size) : INativeSurfaceTarget
    {
        public SurfaceId Id => id;
        public IntSize Size => size;
        public string Backend => "fake";
        public bool IsValid { get; private set; } = true;
        public bool Present(ulong generation) => IsValid;
        public void Dispose() => IsValid = false;
    }

    sealed class SwitchingPlatform : IPlatformBackend
    {
        readonly HeadlessPlatform _headless = new();
        public SwitchingWindow Window { get; } = new();
        public IPlatformDispatcher Dispatcher => _headless.Dispatcher;
        public IPlatformTextSystem TextSystem => _headless.TextSystem;
        public string Name => "surface-test";
        public void Run(Action launch) => launch();
        public void Quit() { }
        public void Activate(bool ignoringOtherApps) { }
        public void Hide() { }
        public IPlatformWindow OpenWindow(WindowOptions options) => Window;
        public void OnQuit(Action callback) { }
        public void OnReopen(Action callback) { }
        public void SetMenus(IReadOnlyList<PlatformMenu> menus) { }
        public Action<IAction>? OnMenuAction { get; set; }
        public string? ReadClipboardText() => null;
        public void WriteClipboardText(string text) { }
        public void SetCursorStyle(CursorStyle style) { }
    }

    sealed class SwitchingWindow : IPlatformWindow
    {
        public Size ContentSize => new(32, 32);
        public float ScaleFactor => 1;
        public Point MousePosition => default;
        public Modifiers Modifiers => default;
        public bool IsActive => true;
        public string RendererName => SurfaceHost is null ? "unsupported" : "fake";
        public ISurfaceHost? SurfaceHost { get; set; }
        public IPlatformAtlas SpriteAtlas { get; } = new HeadlessAtlas();
        public ulong DrawnGeneration { get; private set; }
        public Action<RequestFrameOptions>? OnRequestFrame { get; set; }
        public Func<PlatformInput, DispatchEventResult>? OnInput { get; set; }
        public Action<bool>? OnActiveStatusChange { get; set; }
        public Action<Size, float>? OnResize { get; set; }
        public Func<bool>? OnShouldClose { get; set; }
        public Action? OnClose { get; set; }
        public void SetTitle(string title) { }
        public void Activate() { }
        public void Minimize() { }
        public void Zoom() { }
        public void Resize(Size contentSize) { }
        public void Close() { }
        public void RequestFrame() { }
        public void SetInputHandler(IPlatformInputHandler? handler) { }
        public RgbaImage? CaptureFrame() => null;
        public void Dispose() { }

        public void Draw(Scene scene)
        {
            DrawnGeneration = scene.Surfaces.Count == 1 && SurfaceHost is FakeHost host &&
                scene.Surfaces[0].Generation == host.Generation ? host.Generation : 0;
        }
    }
}
