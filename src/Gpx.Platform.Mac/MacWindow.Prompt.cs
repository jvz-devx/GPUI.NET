using System.Runtime.InteropServices;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// NSAlert sheet prompts. Behaviour follows gpui_macos window.rs fn prompt; the code is original.
internal sealed unsafe partial class MacWindow
{
    sealed class PendingAlert(MacWindow window, nint alert, TaskCompletionSource<int> result)
    {
        public readonly MacWindow Window = window;
        public nint Alert = alert;
        public readonly TaskCompletionSource<int> Result = result;
    }

    // Keyed by an id passed to the shim as ctx, so a sheet that ends after its window went away finds nothing and does nothing.
    static readonly Dictionary<int, PendingAlert> s_alerts = new();
    static int s_alertIds;
    int _alertId;   // the prompt currently shown on this window; 0 = none

    /// <summary>A new prompt or closing the window cancels the one still shown. Null (Gpx then draws its in-window prompt) when the
    /// window is closed or there are no answers.</summary>
    public Task<int>? Prompt(PromptLevel level, string message, string? detail, IReadOnlyList<PromptButton> answers)
    {
        ArgumentNullException.ThrowIfNull(message); ArgumentNullException.ThrowIfNull(answers);
        if (_closed || _native == 0 || answers.Count == 0) return null;
        Callbacks.EnsureInstalled();
        CancelPrompt();
        nint alert = CreateAlert(level, message, detail, answers);
        var result = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id = ++s_alertIds;
        s_alerts[id] = new PendingAlert(this, alert, result);
        _alertId = id;
        if (N.gpx_alert_begin(_native, alert, id) == 0)
        {
            Finish(id, -1);
            return null;
        }
        return result.Task;
    }

    static nint CreateAlert(PromptLevel level, string message, string? detail, IReadOnlyList<PromptButton> answers)
    {
        int n = answers.Count;
        var lens = new int[n]; var kinds = new int[n];
        var all = new System.Text.StringBuilder();
        for (int i = 0; i < n; i++)
        {
            string label = answers[i].Label ?? "";
            lens[i] = label.Length; all.Append(label);
            kinds[i] = answers[i].Kind switch { PromptButtonKind.Ok => 0, PromptButtonKind.Cancel => 1, _ => 2 };
        }
        string labels = all.ToString(), d = detail ?? "";
        int lv = level switch { PromptLevel.Warning => 1, PromptLevel.Critical => 2, _ => 0 };
        fixed (char* m = message) fixed (char* dt = d) fixed (char* l = labels) fixed (int* ln = lens) fixed (int* k = kinds)
            return N.gpx_alert_create(lv, m, message.Length, dt, d.Length, l, ln, k, n);
    }

    void CancelPrompt()
    {
        int id = _alertId;
        if (id == 0 || !s_alerts.TryGetValue(id, out var p)) return;
        N.gpx_alert_abort(p.Alert);   // usually calls back synchronously (index -1)
        Finish(id, -1);
    }

    internal static void HandleAlertDone(int id, int index) => Finish(id, index);

    static void Finish(int id, int index)
    {
        if (!s_alerts.Remove(id, out var p)) return;
        if (p.Window._alertId == id) p.Window._alertId = 0;
        nint a = p.Alert; p.Alert = 0;
        if (a != 0) N.gpx_alert_release(a);
        if (index >= 0) p.Result.TrySetResult(index);
        else p.Result.TrySetCanceled();
    }

    T? WithAlert<T>(Func<nint, T> f) =>
        _alertId != 0 && s_alerts.TryGetValue(_alertId, out var p) && p.Alert != 0 ? f(p.Alert) : default;

    /// <summary>"style=…;message=…;detail=…;buttons=Label#index(esc)|…;focus=…;sheet=1;parent=1" or "". Style is NSAlertStyle.</summary>
    internal string DescribePrompt() => WithAlert(a =>
    {
        char* buf = stackalloc char[2048];
        int n = N.gpx_alert_describe(a, buf, 2048);
        return new string(buf, 0, Math.Min(n, 2048));
    }) ?? "";

    /// <summary>False when no sheet is shown.</summary>
    internal bool ClickPromptButton(int index) => WithAlert(a => N.gpx_alert_click(a, index) != 0);

    /// <summary>Return cannot be driven this way: AppKit gives it to the default button only in a key window, which a background test
    /// app's sheet is not.</summary>
    internal bool SendPromptKey(char key) => WithAlert(a => N.gpx_alert_key(a, (ushort)key) != 0);
}
