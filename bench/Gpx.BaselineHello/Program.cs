using System.Diagnostics;

// Baseline for benchmarks: prints "GPX_READY {uptime_ns}" (CLOCK_UPTIME_RAW via Stopwatch, Frequency 1e9 on macOS) then
// exits (--exit, default) or sleeps until killed (--sleep) so idle memory/CPU of the bare runtime can be measured.
long t = Stopwatch.GetTimestamp();
Console.Error.WriteLine($"GPX_READY {{\"uptime_ns\":{t},\"stopwatch_hz\":{Stopwatch.Frequency}}}");
if (args.Length > 0 && args[0] == "--sleep") Thread.Sleep(Timeout.Infinite);
return 0;
