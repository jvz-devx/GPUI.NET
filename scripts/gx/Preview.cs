using System.Diagnostics;
using System.Text.RegularExpressions;

internal static partial class DevLoop
{
    const string PreviewUsage = "gx preview [file-or-type] [--project PATH] [--line N]";
    const string PreviewHost = "tools/Gpx.Preview/Gpx.Preview.csproj";

    static async Task<int> Preview(string[] args)
    {
        if (args is ["-h" or "--help"]) { Console.WriteLine(PreviewUsage); return 0; }
        string cwd = Environment.GetEnvironmentVariable("GPX_PREVIEW_CWD") ?? Root;
        string? target = null, project = null;
        int line = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--project" && i + 1 < args.Length) project = Path.GetFullPath(args[++i], cwd);
            else if (args[i] == "--line")
            {
                if (++i == args.Length || !int.TryParse(args[i], out line) || line < 1) throw new ArgumentException(PreviewUsage);
            }
            else if (args[i].StartsWith('-') || target != null) throw new ArgumentException(PreviewUsage);
            else target = args[i];
        }
        var dir = cwd;
        if (target?.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) == true)
        {
            var file = Path.GetFullPath(target, cwd);
            if (File.Exists(file) || Path.GetFileName(target) != target)
            {
                target = file;
                dir = Path.GetDirectoryName(file)!;
            }
        }
        if (project == null)
        {
            for (var parent = new DirectoryInfo(dir); parent != null && parent.Exists; parent = parent.Parent)
            {
                // Some examples link a common folder into a per-platform launcher.
                var launcher = parent.FullName + (Host == "windows" ? "Win" : Host == "linux" ? "Linux" : "Mac");
                if (parent.Parent?.FullName == Path.Combine(Root, "examples") && Directory.Exists(launcher) &&
                    (Host != "macos" || !parent.EnumerateFiles("*.csproj").Any()))
                {
                    project = launcher;
                    break;
                }
                if (parent.EnumerateFiles("*.csproj").Any()) { project = parent.FullName; break; }
                if (parent.FullName == Root) break;
            }
        }
        if (Directory.Exists(project))
        {
            var files = Directory.GetFiles(project, "*.csproj");
            project = files.Length == 1 ? files[0] : null;
        }
        if (!File.Exists(project) || !project.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Specify one app with --project path/to/App.csproj, or pass its .cs file.");
        var name = await Execute(["msbuild", project, "-getProperty:AssemblyName", "-nologo"], capture: true);
        if (name.Code != 0) { Console.Error.WriteLine(name.Output); return name.Code; }
        var session = Directory.CreateTempSubdirectory("gpx-preview-");
        try { return await WatchPreview(project, name.Output.Trim(), target ?? "", line, session.FullName); }
        finally { session.Delete(true); }
    }

    static async Task<int> WatchPreview(string project, string assembly, string target, int line, string session)
    {
        Process Start(string[] args, bool watch)
        {
            var info = new ProcessStartInfo(Dotnet) { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in args) info.ArgumentList.Add(arg);
            info.Environment["DOTNET_WATCH_RESTART_ON_RUDE_EDIT"] = "1";
            info.Environment["DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER"] = "1";
            info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
            if (watch) info.Environment["GpxPreviewProject"] = project;
            return Process.Start(info)!;
        }

        using var watcher = Start(["watch", "--non-interactive", "--project", PreviewHost, "run", "--",
            session, assembly, target, line.ToString()], true);
        Process? fallback = null;
        bool ready = false, closed = false;
        var gate = new object();
        static void Stop(Process? p) { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); }
        async Task Read(StreamReader stream, bool watch)
        {
            while (await stream.ReadLineAsync() is { } text)
            {
                Console.Error.WriteLine(text);
                lock (gate)
                {
                    if (text.StartsWith("GPX_PREVIEW_CLOSED"))
                    {
                        closed = true;
                        Stop(watcher);
                    }
                    if (text.StartsWith("GPX_PREVIEW_READY"))
                    {
                        ready = true;
                        Stop(fallback);
                    }
                    if (!watch || text.StartsWith("GPX_")) continue;
                    // The SDK prints diagnostics on either stream. Keep the whole log in the terminal.
                    var message = Regex.Replace(text, @"\x1B\[[0-9;]*m", "");
                    var path = Path.Combine(session, "error");
                    // Undoing a broken edit can restore the exact running IL. There is no metadata update then.
                    if (message.StartsWith("dotnet watch") && message.Contains("No managed code changes to apply"))
                        File.Delete(path);
                    if (!Regex.IsMatch(message, @"\berror [A-Z]+\d+:")) continue;
                    File.WriteAllText(path + ".tmp", message);
                    File.Move(path + ".tmp", path, true);
                    if (!ready && fallback == null)
                    {
                        // A broken first build has no app yet. Run the same host without the broken reference.
                        fallback = Start(["run", "--project", PreviewHost, "--", session], false);
                        _ = Read(fallback.StandardOutput, false);
                        _ = Read(fallback.StandardError, false);
                    }
                }
            }
        }

        void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; Stop(watcher); }
        Console.CancelKeyPress += Cancel;
        try
        {
            await Task.WhenAll(Read(watcher.StandardOutput, true), Read(watcher.StandardError, true), watcher.WaitForExitAsync());
            return closed ? 0 : watcher.ExitCode;
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
            Stop(fallback);
            fallback?.Dispose();
        }
    }
}
