// Window-bound test context (GPUI: VisualTestContext in gpui/src/app/test_context.rs; behavior mirrored, code written fresh).
namespace Gpx.Headless;

/// <summary>
/// A <see cref="TestAppContext"/> bound to one window (GPUI: VisualTestContext): input simulation, updates and drawing without
/// passing the window each time. Create it with <see cref="TestAppContext.AddWindowView{V}"/> or
/// <see cref="TestAppContext.AddEmptyWindow"/>.
/// <code>
/// using var cx = TestAppContext.New();
/// var (view, vcx) = cx.AddWindowView((w, c) => new Counter());
/// vcx.SimulateClick(vcx.BoundsOf("increment")!.Value.Center);
/// Assert.Equal(1, vcx.Read(view).Count);
/// </code>
/// </summary>
public sealed class VisualTestContext
{
    internal VisualTestContext(TestAppContext cx, Window window)
    {
        cx.ThrowIfDisposed();
        window.CheckApp(cx.App); Cx = cx; Window = window;
    }

    /// <summary>The app-level test context.</summary>
    public TestAppContext Cx { get; }
    /// <summary>The bound window.</summary>
    public Window Window { get; }
    /// <summary>The app.</summary>
    public App App => Cx.App;
    /// <summary>The headless platform window (resize, activation, scene, capture).</summary>
    public HeadlessWindow PlatformWindow => Cx.PlatformWindow(Window);

    /// <summary>Runs f with the window and app inside an effect batch, then runs until parked (GPUI: VisualTestContext::update).</summary>
    public R Update<R>(Func<Window, App, R> f)
    {
        Cx.ThrowIfDisposed();
        var r = Window.Handle.Update(App, f);
        Cx.RunUntilParked();
        return r;
    }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void Update(Func<Window, App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Runs f with the window and app, then runs until parked.</summary>
    public void Update(Action<Window, App> f) => Update<bool>((w, a) => { f(w, a); return true; });
    /// <summary>Updates an entity, then runs until parked.</summary>
    public R Update<T, R>(Entity<T> entity, Func<T, Context<T>, R> f) where T : class
    {
        var r = Cx.Update(app => entity.Update(app, f));
        Cx.RunUntilParked();
        return r;
    }
    /// <summary>Reads an entity.</summary>
    public T Read<T>(Entity<T> entity) where T : class => Cx.Read(entity);

    /// <summary>Runs queued work and pending frames until idle.</summary>
    public void RunUntilParked() => Cx.RunUntilParked();
    /// <summary>Advances the virtual clock and runs until parked.</summary>
    public void AdvanceClock(TimeSpan by) => Cx.AdvanceClock(by);

    /// <summary>Types keystrokes ("cmd-s", "a b c") into the window.</summary>
    public void SimulateKeystrokes(string keystrokes) { Cx.SimulateKeystrokes(keystrokes, Window); Cx.RunUntilParked(); }
    /// <summary>Inserts text as if typed (input handler path).</summary>
    public void SimulateInput(string text) { Cx.SimulateInput(text, Window); Cx.RunUntilParked(); }
    /// <summary>Moves the mouse.</summary>
    public void SimulateMouseMove(Point position, MouseButton? pressed = null, Modifiers modifiers = default) { Cx.SimulateMouseMove(position, pressed, modifiers, Window); Cx.RunUntilParked(); }
    /// <summary>Clicks at position.</summary>
    public void SimulateClick(Point position, Modifiers modifiers = default, MouseButton button = MouseButton.Left) { Cx.SimulateClick(position, modifiers, button, Window); Cx.RunUntilParked(); }
    /// <summary>Scrolls by a pixel delta at position.</summary>
    public void SimulateScroll(Point position, Point pixelDelta, Modifiers modifiers = default) { Cx.SimulateScroll(position, pixelDelta, modifiers, Window); Cx.RunUntilParked(); }
    /// <summary>Dispatches an action from the focused element. Returns false when nothing handled it.</summary>
    public bool DispatchAction(IAction action) { var r = Cx.DispatchAction(action, Window); Cx.RunUntilParked(); return r; }
    /// <summary>Simulates the window becoming active.</summary>
    public void ActivateWindow() { Cx.SimulateWindowActivation(true, Window); Cx.RunUntilParked(); }
    /// <summary>Simulates the window losing activation (GPUI: deactivate_window).</summary>
    public void DeactivateWindow() { Cx.SimulateWindowActivation(false, Window); Cx.RunUntilParked(); }
    /// <summary>Resizes the window content (logical px) and runs until parked.</summary>
    public void Resize(Size size, float? scaleFactor = null) { PlatformWindow.SimulateResize(size, scaleFactor ?? PlatformWindow.ScaleFactor); Cx.RunUntilParked(); }

    /// <summary>The last scene presented by the window.</summary>
    public Scene? Scene => Cx.Scene(Window);
    /// <summary>Rasterizes the last presented scene (GPUI: capture_screenshot) with the software rasterizer.</summary>
    public RgbaImage? CaptureScreenshot() => Cx.Capture(Window);

    /// <summary>
    /// Draws one element on its own (GPUI: VisualTestContext::draw): lays it out with space, prepaints it at origin, paints
    /// and presents it, and returns its bounds. The next refresh renders the root view again.
    /// </summary>
    public Bounds Draw(Point origin, AvailableSize space, Func<Window, App, IIntoElement> build)
    {
        Cx.ThrowIfDisposed();
        var b = Window.DrawElementForTest(build, origin, space);
        return b;
    }
    /// <summary>Draws one element at the window origin with the window's size as available space.</summary>
    public Bounds Draw(Func<Window, App, IIntoElement> build)
    {
        Cx.ThrowIfDisposed();
        return Draw(Point.Zero, AvailableSize.Definite(Window.ViewportSize), build);
    }

    /// <summary>
    /// Bounds of the first element (in paint order) whose own id is id, from a fresh full frame (GPUI: debug_bounds; Gpx
    /// uses element ids instead of debug selectors). Null when no element has that id.
    /// </summary>
    public Bounds? BoundsOf(ElementId id)
    {
        var all = AllBoundsOf(id);
        return all.Count > 0 ? all[0] : null;
    }

    /// <summary>Bounds of every element whose own id is id (list rows share ids under different parents).</summary>
    public IReadOnlyList<Bounds> AllBoundsOf(ElementId id)
    {
        Cx.ThrowIfDisposed();
        var diag = Window.Diagnostics;
        bool was = diag.Enabled;
        diag.Enabled = true;
        try
        {
            Cx.Draw(Window);
            return diag.Nodes.Where(n => n.Id is { } g && g.Last.Equals(id)).Select(n => n.Bounds).ToArray();
        }
        finally { diag.Enabled = was; }
    }
}

public sealed partial class TestAppContext
{
    /// <summary>Opens a window whose root view build creates, and returns the view with a context bound to the window
    /// (GPUI: add_window_view).</summary>
    public (Entity<V> View, VisualTestContext Cx) AddWindowView<V>(Func<Window, Context<V>, V> build, WindowOptions? options = null) where V : class, IRender<V>
    {
        var handle = OpenWindow((w, app) => app.New<V>(c => build(w, c)), options);
        return (handle.RootView, new VisualTestContext(this, handle.Window));
    }

    /// <summary>Opens a window with an empty root view (GPUI: add_empty_window); draw elements into it with
    /// <see cref="VisualTestContext.Draw(Point, AvailableSize, Func{Window, App, IIntoElement})"/>.</summary>
    public VisualTestContext AddEmptyWindow(WindowOptions? options = null)
    {
        var handle = OpenWindow((w, app) => app.New(() => new EmptyTestView()), options);
        return new VisualTestContext(this, handle.Window);
    }

    /// <summary>A context bound to an already open window.</summary>
    public VisualTestContext ForWindow(Window window) => new(this, window);

    sealed class EmptyTestView : IRender<EmptyTestView>
    {
        /// <inheritdoc/>
        public IIntoElement Render(Window window, Context<EmptyTestView> cx) => Ui.Empty();
    }
}
