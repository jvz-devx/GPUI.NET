using System.Reflection;
using Gpx.Desktop;
using Gpx.DevTools;

namespace Gpx.Previewing;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        var directory = args[0];
        var assembly = args.Length > 1 ? Assembly.Load(new AssemblyName(args[1])) : null;
        var view = new PreviewView(assembly == null ? [] : PreviewItem.Discover(assembly),
            args.ElementAtOrDefault(2), args.Length > 3 ? int.Parse(args[3]) : 0);
        using var errors = new FileSystemWatcher(directory, "error");
        DesktopApp.Run(app =>
        {
            view.ApplyTheme(app);
            var main = app.OpenWindow(new WindowOptions { Title = "Gpx Preview", Bounds = PreviewItem.WindowBounds(Environment.GetEnvironmentVariable("GPX_PREVIEW_SLOT")) },
                (_, c) => c.New(() => view));
            Inspector.Install(main.Window);
            app.OnWindowClosed((a, id) =>
            {
                if (id != main.Id) return;
                Console.Error.WriteLine("GPX_PREVIEW_CLOSED");
                a.Quit();
            });

            // gx relays watch diagnostics. Read the file after the atomic rename, on Gpx's UI thread.
            var ui = SynchronizationContext.Current!;
            void ShowError()
            {
                if (!main.IsOpen) return;
                try
                {
                    using var file = File.Open(Path.Combine(directory, "error"), FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(file);
                    view.Diagnostic = reader.ReadToEnd();
                }
                catch (FileNotFoundException) { view.Diagnostic = null; }
                catch (IOException) { return; }
                Console.Error.WriteLine(view.Diagnostic == null ? "GPX_PREVIEW_CLEAR" : $"GPX_PREVIEW_ERROR {view.Diagnostic}");
                main.Window.Refresh();
            }
            errors.Renamed += (_, _) => ui.Post(_ => ShowError(), null);
            errors.Created += (_, _) => ui.Post(_ => ShowError(), null);
            errors.Changed += (_, _) => ui.Post(_ => ShowError(), null);
            errors.Deleted += (_, _) => ui.Post(_ => ShowError(), null);
            errors.EnableRaisingEvents = true;
            if (assembly == null) ShowError();
            else
            {
                HotReload.Updated += _ => view.Reload(PreviewItem.Discover(assembly), app);
                Console.Error.WriteLine($"GPX_PREVIEW_READY {assembly.GetName().Name} {Environment.ProcessId} {view.Selected}");
            }
            if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") app.Activate(true);
        });
    }
}
