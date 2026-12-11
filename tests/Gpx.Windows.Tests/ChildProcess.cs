using System.Diagnostics;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Interop;
using Gpx.Platform.Windows.Rendering;
using Gpx.Renderer.Wgpu;

namespace Gpx.Windows.Tests;

/// <summary>A white full-size view for child-process windows.</summary>
sealed class ChildView : IRender<ChildView>
{
    public IIntoElement Render(Window window, Context<ChildView> cx) => Ui.Div().SizeFull().Bg(Rgba.White);
}

/// <summary>Scenarios that need their own process (process exit, UI thread apartment): the exe restarts itself with
/// <c>--gpx-child &lt;scenario&gt;</c>, prints "child: ..." lines, and the parent asserts on them and the exit code.</summary>
#pragma warning disable CA1416 // every scenario runs only on Windows
static unsafe partial class ChildProcess
{
    public const string Flag = "--gpx-child";

    /// <summary>Runs one scenario in this (child) process and returns its exit code.</summary>
    public static int Run(string scenario)
    {
        try
        {
            if (scenario == "execution-mode") // pure .NET: also on Linux
            {
                Console.WriteLine($"child: mode={WindowsEnvironment.ExecutionMode} dynamic-code={System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}");
                return 0;
            }
            if (!OperatingSystem.IsWindows()) { Console.WriteLine("child: Windows only"); return 2; }
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME"))) Environment.SetEnvironmentVariable("GPX_PASTEBOARD_NAME", "gpx-windows-tests-child");
            return scenario switch
            {
                "quit-default" => Quit(QuitMode.Default),
                "quit-lastwindow" => Quit(QuitMode.LastWindowClosed),
                "quit-explicit" => Quit(QuitMode.Explicit),
                "ole-mta" => OleOnMtaThread(),
                "render-fallback" => RenderFallback(),
                "clipboard-isolated" => ClipboardIsolated(),
                _ => 64,
            };
        }
        catch (Exception e) { Console.WriteLine("child: exception " + e); return 70; }
    }

    /// <summary>Posts WM_CLOSE to one hidden window after 200 ms and reports whether Application.Run returned by itself; a 2 s timer
    /// quits explicitly and prints "still-running-after-close".</summary>
    static int Quit(QuitMode mode)
    {
        Renderers.Register(new WgpuRendererFactory());
        var platform = new WindowsPlatform();
        var app = Application.New(platform);
        if (mode != QuitMode.Default) app.App.SetQuitMode(mode);
        bool closed = false;
        app.Run(cx =>
        {
            cx.OnWindowClosed((_, _) => { closed = true; Console.WriteLine("child: window-closed"); });
            cx.OpenWindow(new WindowOptions { Title = "gpx-quit-child", Show = false, Focus = false, Bounds = new Bounds(40, 40, 200, 120) },
                (w, c) => c.New(() => new ChildView()));
            var native = platform.LastOpenedPlatformWindow as WindowsWindow ?? throw new InvalidOperationException("no native window");
            Console.WriteLine($"child: mode={mode} renderer={native.RendererName} ole={platform.DragDropMode}");
            platform.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(200),
                () => { Console.WriteLine("child: post WM_CLOSE"); User32.PostMessageW(native.Hwnd, WM.CLOSE, 0, 0); });
            platform.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(2000),
                () => { Console.WriteLine($"child: still-running-after-close windows={cx.Windows.Count}"); cx.Quit(); });
        });
        Console.WriteLine($"child: run-returned closed={closed}");
        return closed ? 0 : 3;
    }

    /// <summary>Creates the platform on an MTA thread (a Main without [STAThread]) and prints the drag-and-drop mode.</summary>
    static int OleOnMtaThread()
    {
        string? mode = null; int hr = 0; ApartmentState apt = ApartmentState.Unknown;
        var t = new Thread(() =>
        {
            apt = Thread.CurrentThread.GetApartmentState();
            var p = new WindowsPlatform();
            mode = p.DragDropMode; hr = p.OleInitializeResult;
        });
        t.SetApartmentState(ApartmentState.MTA);
        t.Start(); t.Join();
        Console.WriteLine($"child: apartment={apt} ole-hr=0x{hr:X8} drag-drop-mode={mode}");
        return 0;
    }

    /// <summary>Opens a wgpu-preferring window with the forced preflight failure from the environment, draws one frame and quits.
    /// The frame is drawn from the next dispatcher turn: inside the launch callback an update is open, and core defers platform frame
    /// requests until it ends (0bc7a6f7), so a DrawNow there draws nothing yet.</summary>
    static int RenderFallback()
    {
        Renderers.Register(new WgpuRendererFactory());
        var platform = new WindowsPlatform();
        int code = 4;
        Application.New(platform).Run(cx =>
        {
            cx.OpenWindow(new WindowOptions { Title = "gpx-fallback-child", Show = false, Focus = false, Bounds = new Bounds(40, 40, 160, 100), Renderer = RendererPreference.Wgpu },
                (w, c) => c.New(() => new ChildView()));
            var native = platform.LastOpenedPlatformWindow as WindowsWindow ?? throw new InvalidOperationException("no native window");
            platform.Dispatcher.DispatchAfter(TimeSpan.Zero, () =>
            {
                native.DrawNow();
                var img = native.CaptureFrame();
                Console.WriteLine($"child: renderer={native.RendererName} draws={native.DrawCount} capture={(img is null ? "none" : img.Width + "x" + img.Height)}");
                Console.WriteLine("child: reason=" + (native.FallbackReason ?? "-"));
                code = native.RendererName == "software-gdi" && native.DrawCount > 0 && img is not null ? 0 : 5;
                cx.Quit();
            });
        });
        Console.WriteLine("child: run-returned");
        return code;
    }

    /// <summary>Starts this test exe again with <c>--gpx-child scenario</c>; null exit code = killed after the timeout.</summary>
    public static (int? Exit, string Stdout, string Stderr) Spawn(string scenario, IReadOnlyDictionary<string, string?>? env = null, int timeoutMs = 60_000)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        // Under "dotnet Gpx.Windows.Tests.dll" the process is dotnet: pass the app path (argv[0]) first. Apphost and Native AOT: the exe.
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) psi.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        psi.ArgumentList.Add(Flag);
        psi.ArgumentList.Add(scenario);
        psi.Environment["GPX_NO_ACTIVATE"] = "1";
        psi.Environment["GPX_PASTEBOARD_NAME"] = "gpx-windows-tests-child";
        psi.Environment.Remove(RendererSelection.ForceFailureVariable);
        if (env is not null) foreach (var (k, v) in env) { if (v is null) psi.Environment.Remove(k); else psi.Environment[k] = v; }
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Process.Start returned null");
        var so = p.StandardOutput.ReadToEndAsync();
        var se = p.StandardError.ReadToEndAsync();
        int? exit = null;
        if (p.WaitForExit(timeoutMs)) { p.WaitForExit(); exit = p.ExitCode; }
        else { try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } p.WaitForExit(5000); }
        so.Wait(5000); se.Wait(5000);
        return (exit, so.IsCompletedSuccessfully ? so.Result : "", se.IsCompletedSuccessfully ? se.Result : "");
    }
}
#pragma warning restore CA1416
