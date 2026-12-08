namespace Gpx;

/// <summary>Process-wide reporting for exceptions caught at a platform callback boundary or in spawned work.</summary>
public static class CallbackDiagnostics
{
    static int s_exceptionCount;
    static Exception? s_lastException;
    static Action<Exception>? s_handler;
    static bool s_failFast;

    /// <summary>Number of reported exceptions, including unobserved Spawn faults reported at finalization.</summary>
    public static int CallbackExceptionCount => Volatile.Read(ref s_exceptionCount);

    /// <summary>The most recently reported exception, if any.</summary>
    public static Exception? LastCallbackException => Volatile.Read(ref s_lastException);

    /// <summary>Receives each failure on the reporting thread. Null writes to standard error. The handler must be thread-safe.</summary>
    public static Action<Exception>? OnCallbackException
    {
        get => Volatile.Read(ref s_handler);
        set => Volatile.Write(ref s_handler, value);
    }

    /// <summary>Terminates the process after reporting a callback failure or an unobserved Spawn fault. Off by default.</summary>
    public static bool FailFastOnCallbackException
    {
        get => Volatile.Read(ref s_failFast);
        set => Volatile.Write(ref s_failFast, value);
    }

    internal static void Report(string platform, string operation, Exception error)
    {
        Volatile.Write(ref s_lastException, error);
        Interlocked.Increment(ref s_exceptionCount);
        try
        {
            if (OnCallbackException is { } handler) handler(error);
            else WriteError();
        }
        catch { WriteError(); }

        if (FailFastOnCallbackException) Environment.FailFast($"[{platform}] {operation}", error);

        void WriteError()
        {
            try { Console.Error.WriteLine($"[{platform}] {operation}: {error}"); }
            catch { }
        }
    }
}
