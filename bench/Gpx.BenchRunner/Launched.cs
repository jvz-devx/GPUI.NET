using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Gpx.BenchRunner;

/// <summary>One output line of a launched process, stamped on receipt with the shared monotonic clock.</summary>
sealed record OutLine(long RecvNs, bool IsErr, string Text)
{
    /// <summary>"TAG {json}" lines (GPX_FIRST_PRESENT, GPX_DIAG ...).</summary>
    public bool TryTag(string tag, out JsonObject? payload)
    {
        payload = null;
        int i = Text.IndexOf(tag + " ", StringComparison.Ordinal);
        if (i < 0) return false;
        payload = Json.TryParse(Text[(i + tag.Length + 1)..].Trim()) as JsonObject;
        return payload is not null;
    }
}

/// <summary>A process launched by the driver with redirected stdout/stderr, line capture and guaranteed cleanup.</summary>
sealed class Launched : IDisposable
{
    public readonly Process Proc;
    public readonly long SpawnNs;      // clock right before Process.Start
    public readonly long StartedNs;    // clock right after Process.Start returned
    readonly List<OutLine> _lines = [];
    readonly object _gate = new();
    public string Label { get; }
    bool _group;

    Launched(Process p, long spawn, long started, string label) { Proc = p; SpawnNs = spawn; StartedNs = started; Label = label; }

    /// <summary>On macOS and Linux, starts file in its OWN process group (perl setpgrp + exec, so pid == pgid): Stop() signals the
    /// whole group, which also reaches grandchildren that outlive their parent (e.g. dotnet-watch.dll after the dotnet watch
    /// launcher exits). On Windows, or with group false (perf: one process, and no wrapper start-up in the measured launch time),
    /// starts it directly; Stop() then kills the process tree.</summary>
    public static Launched Start(string file, IEnumerable<string> args, IDictionary<string, string?> env, string label, string? cwd = null,
        bool group = true)
    {
        group &= !OperatingSystem.IsWindows();
        var psi = new ProcessStartInfo(group ? "/usr/bin/perl" : file)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false,
        };
        if (cwd is not null) psi.WorkingDirectory = cwd;
        if (group)
        {
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add("setpgrp(0,0); exec { $ARGV[0] } @ARGV or die \"exec $ARGV[0]: $!\\n\";");
            psi.ArgumentList.Add(file);
        }
        foreach (var a in args) psi.ArgumentList.Add(a);
        foreach (var kv in env) { if (kv.Value is null) psi.Environment.Remove(kv.Key); else psi.Environment[kv.Key] = kv.Value; }
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        Launched? self = null;
        var pending = new List<OutLine>();
        void Add(bool err, string? s)
        {
            if (s is null) return;
            var l = new OutLine(Clock.UptimeNs(), err, s);
            if (self is null) { lock (pending) pending.Add(l); return; }
            lock (self._gate) { self._lines.Add(l); Monitor.PulseAll(self._gate); }
        }
        p.OutputDataReceived += (_, e) => Add(false, e.Data);
        p.ErrorDataReceived += (_, e) => Add(true, e.Data);
        long t0 = Clock.UptimeNs();
        p.Start();
        long t1 = Clock.UptimeNs();
        self = new Launched(p, t0, t1, label) { _group = group };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        lock (pending) lock (self._gate) self._lines.InsertRange(0, pending);
        return self;
    }

    public List<OutLine> Lines() { lock (_gate) return [.. _lines]; }

    /// <summary>Waits until a line matches (returns it) or the process exits / timeout passes (returns null).</summary>
    public OutLine? WaitLine(Func<OutLine, bool> pred, TimeSpan timeout, int startIndex = 0)
    {
        var deadline = DateTime.UtcNow + timeout;
        lock (_gate)
        {
            int i = startIndex;
            while (true)
            {
                for (; i < _lines.Count; i++) if (pred(_lines[i])) return _lines[i];
                if (HasExited && _drained) return null;
                var left = deadline - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) return null;
                Monitor.Wait(_gate, left < TimeSpan.FromMilliseconds(100) ? left : TimeSpan.FromMilliseconds(100));
                // Bounded drain: a grandchild can keep the pipes open after the direct child exited (seen with dotnet watch).
                if (HasExited && !_drained) { Monitor.Exit(_gate); try { Proc.WaitForExit(2000); } finally { Monitor.Enter(_gate); } _drained = true; }
            }
        }
    }
    bool _drained;

    public OutLine? WaitTag(string tag, TimeSpan timeout, out JsonObject? payload, int startIndex = 0)
    {
        JsonObject? found = null;
        var l = WaitLine(x => x.TryTag(tag, out found), timeout, startIndex);
        payload = found;
        return l;
    }

    public bool HasExited { get { try { return Proc.HasExited; } catch { return true; } } }

    /// <summary>Waits for exit; returns the exit code or null on timeout.</summary>
    public int? WaitExit(TimeSpan timeout)
    {
        if (!Proc.WaitForExit(timeout)) return null;
        Proc.WaitForExit(2000); // drain async readers (bounded)
        return Proc.ExitCode;
    }

    /// <summary>SIGTERM, then SIGKILL after grace. Returns how it ended: "exited", "term", "kill".</summary>
    public string Stop(TimeSpan? grace = null)
    {
        string group = "-" + Proc.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string how;
        if (HasExited) how = "exited";
        else if (!_group) { try { Proc.Kill(entireProcessTree: true); } catch { } how = "kill"; }
        else
        {
            Sh.Run("/bin/kill", "-TERM", group);
            how = Proc.WaitForExit(grace ?? TimeSpan.FromSeconds(3)) ? "term" : "kill";
        }
        // Always clear the whole group (grandchildren too), then a bounded drain.
        if (_group) Sh.Run("/bin/kill", "-KILL", group);
        try { if (!Proc.HasExited) Proc.Kill(entireProcessTree: true); } catch { }
        Proc.WaitForExit(3000);
        return how;
    }

    public void SaveLog(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var w = new StreamWriter(path);
        foreach (var l in Lines()) w.WriteLine($"{(l.RecvNs - SpawnNs) / 1e6:F3}ms {(l.IsErr ? "E" : "O")} {l.Text}");
    }

    public void Dispose() { Stop(); Proc.Dispose(); }
}
