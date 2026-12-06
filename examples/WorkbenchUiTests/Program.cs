using Gpx.Testing;

namespace WorkbenchUiTests;

/// <summary>
/// Runs the Workbench UI tests. Default: headless (deterministic; run it twice with GPX_TESTING_ARTIFACTS set and the artifacts match
/// byte for byte apart from metadata.json's writtenAtUtc). --real-window: the same scenarios in a background NSWindow
/// (GPX_NO_ACTIVATE=1 required; GPX_PASTEBOARD_NAME optional: without it the driver uses a private pasteboard it names itself; nothing
/// is activated, no global input, no captures, never the general pasteboard).
/// Other arguments go to the test runner (--filter, --results, --list).
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        bool real = args.Contains("--real-window");
        var rest = args.Where(a => a != "--real-window").ToArray();
        string mode = real ? "real" : "headless";
        Func<string, Wb> open = real ? Wb.Real : Wb.Headless;
        return TestRunner.Run(real ? "WorkbenchUiTests (real window, background)" : "WorkbenchUiTests (headless)", rest, t => t.Group("workbench-" + mode, t =>
        {
            void Case(string name, Action<Wb> body) => t.Test(name, () =>
            {
                using var wb = open(name);
                wb.Ui.Run(() => body(wb));
            });
            Case("palette-runs-command", Scenarios.PaletteRunsCommand);
            Case("grid-edit-commit", Scenarios.GridEditCommit);
            Case("grid-double-click-opens-editor", Scenarios.DoubleClickOpensEditor);
            // Found by this suite, fixed by root (coord/issues/T-root-datagrid-dblclick-focus.md, root-T-datagrid-dblclick-fixed.md).
            Case("grid-double-click-focuses-editor", Scenarios.DoubleClickFocusesEditor);
            Case("focus-restore", Scenarios.FocusRestore);
            Case("tsv-copy-paste", Scenarios.TsvCopyPaste);
            if (real)
                t.Test("private-pasteboard", () =>
                {
                    // Lane T2: the app under test must never reach the user's general pasteboard. The driver names a private one
                    // itself when GPX_PASTEBOARD_NAME is unset; the app's own copy (tsv-copy-paste) goes there.
                    using var wb = open("private-pasteboard");
                    var name = Gpx.Platform.Mac.MacPlatform.PasteboardName;
                    var env = Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME");
                    if (name is null || Gpx.Platform.Mac.MacPlatform.FindPasteboardName is null) throw new Exception("the clipboard is the general pasteboard");
                    if (string.IsNullOrEmpty(env) ? !name.StartsWith("dev.gpx.testing.", StringComparison.Ordinal) : name != env)
                        throw new Exception($"unexpected pasteboard name {name} (GPX_PASTEBOARD_NAME={env ?? "unset"})");
                    wb.Ui.Clipboard.WriteText("t2-private");
                    if (wb.Ui.Clipboard.ReadText() != "t2-private") throw new Exception("private pasteboard round trip failed");
                    Console.WriteLine($"note private-pasteboard: {(string.IsNullOrEmpty(env) ? "generated" : "from GPX_PASTEBOARD_NAME")}");
                });
        }));
    }
}
