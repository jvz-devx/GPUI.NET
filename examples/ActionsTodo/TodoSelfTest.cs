using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace ActionsTodoExample;

static class TodoSelfTest
{
    public static void Run(SelfTestRunner t, App cx, Entity<TodoStore> store,
        WindowHandle<TodoListView> main, IPlatformWindow mainNative, WindowHandle<SummaryView> summary, IPlatformWindow summaryNative)
    {
        t.Start(cx, async cx =>
        {
            var mw = main.Window;
            TodoListView L() => main.Read(cx);
            TodoStore S() => store.Read(cx);
            async Task Settle() { await SelfTestRunner.Frames(mw); await SelfTestRunner.Frames(summary.Window); }
            await Settle();
            t.Renderer(mainNative);

            // 1. Type into the focused TextInput through AppKit key events (ASCII) and the IME path (non-ASCII), enter submits.
            t.Check("focus:input-initially", L().Input.Read(cx).FocusHandle.IsFocused(mw), "TextInput has focus at start");
            mainNative.SimulateKeystrokes("b u y space m i l k");
            mainNative.SimulateKeystrokes("enter");
            await Settle();
            t.Check("type+enter:adds-item", S().Items.Count == 1 && S().Items[0].Title == "buy milk",
                $"store items: [{string.Join(", ", S().Items.Select(i => i.Title))}]");
            mainNative.SimulateImeInsert("Grüße 日本 🎉");
            mainNative.SimulateKeystrokes("secondary-enter");
            await Settle();
            t.Check("ime-text+cmd-enter:adds-item", S().Items.Count == 2 && S().Items[1].Title == "Grüße 日本 🎉",
                $"second item: {(S().Items.Count > 1 ? S().Items[1].Title : "(missing)")}");
            mainNative.SimulateImeInsert("third");
            mainNative.SimulateClick(Probe.CenterOf("add"));
            await Settle();
            t.Check("click:add-button", S().Items.Count == 3, $"count={S().Items.Count}");

            // 2. Both windows rendered the shared state.
            t.Check("shared-state:both-windows-rendered", L().Rendered == (3, 0) && summary.Read(cx).Rendered == (3, 0),
                $"list rendered {L().Rendered}, summary rendered {summary.Read(cx).Rendered}");
            t.Check("events:summary-subscription", summary.Read(cx).Log.Count == 3, $"summary log: [{string.Join(" | ", summary.Read(cx).Log)}]");

            // 3. Tab moves focus from the text field to the list; keyboard selection + toggle + delete.
            mainNative.SimulateKeystrokes("tab");
            await Settle();
            t.Check("tab:focus-moves-to-list", L().ListFocus.IsFocused(mw), $"list focused={L().ListFocus.IsFocused(mw)}, input text=“{L().Input.Read(cx).Text}”");
            mainNative.SimulateKeystrokes("up up");   // selection was the last added item (2) → 0
            mainNative.SimulateKeystrokes("down");
            await Settle();
            t.Check("key:up/down-selection", L().Selected == 1, $"selected={L().Selected}");
            mainNative.SimulateKeystrokes("space");
            await Settle();
            t.Check("key:space-toggles", S().Items[1].Done && summary.Read(cx).Rendered.Done == 1,
                $"item1 done={S().Items[1].Done}, summary rendered {summary.Read(cx).Rendered}");

            // 4. Click a checkbox in the list window.
            mainNative.SimulateClick(Probe.CenterOf("todo-check-0"));
            await Settle();
            t.Check("click:checkbox", S().Items[0].Done && S().DoneCount == 2, $"done={S().DoneCount}");

            // 5. Second summary window from a button; edit the store from there; the list window follows.
            mainNative.SimulateClick(Probe.CenterOf("open-summary"));
            await Settle();
            var native3 = Platform(t).Windows[^1];
            t.Fact("summaryWindowsAfterButton", SummaryView.OpenCount);
            t.Check("window:open-second-summary", SummaryView.OpenCount == 2 && Platform(t).Windows.Count == 3,
                $"summary views={SummaryView.OpenCount}, native windows={Platform(t).Windows.Count}");
            await SelfTestRunner.Frames(mw);
            await SelfTestRunner.Delay(150);
            native3.SimulateClick(Probe.CenterOf("all-done-2"));
            await Settle();
            t.Check("window2-edit:all-done", S().DoneCount == 3 && L().Rendered == (3, 3), $"store done={S().DoneCount}, list rendered {L().Rendered}");
            native3.SimulateClick(Probe.CenterOf("clear-done-2"));
            await Settle();
            t.Check("window2-edit:clear-done", S().Items.Count == 0 && L().Rendered == (0, 0) && summary.Read(cx).Rendered == (0, 0),
                $"store items={S().Items.Count}, list rendered {L().Rendered}, summary #1 rendered {summary.Read(cx).Rendered}");

            // 6. Close the second summary window with cmd-w; its view entity is released, other windows keep working.
            // The window closes on the key down; Simulate* calls on a closed window are no-ops (A, 2026-12-05), so the key up is harmless.
            native3.SimulateKeystrokes("secondary-w");
            await Settle();
            await SelfTestRunner.Delay(100);
            t.Check("window:close-releases-view", SummaryView.OpenCount == 1 && Platform(t).Windows.Count == 2,
                $"summary views={SummaryView.OpenCount}, native windows={Platform(t).Windows.Count}");
            mainNative.SimulateClick(Probe.CenterOf("input")); // clicking the text field focuses it
            await Settle();
            t.Check("click:focuses-input", L().Input.Read(cx).FocusHandle.IsFocused(mw), "text field focused after click");
            mainNative.SimulateImeInsert("after close");
            mainNative.SimulateKeystrokes("enter");
            await Settle();
            t.Check("after-close:still-shared", S().Items.Count == 1 && summary.Read(cx).Rendered == (1, 0),
                $"items={S().Items.Count}, summary rendered {summary.Read(cx).Rendered}");

            float s = mainNative.ScaleFactor;
            t.Capture("todo-main", mainNative,
                new SelfTestRunner.PixelProbe("background", 3, 3, 0xfafafa, 3));
            t.Capture("todo-summary", summaryNative,
                new SelfTestRunner.PixelProbe("background", 3, 3, 0xf6f8fa, 3));
        }, TimeSpan.FromSeconds(40));
    }

    static MacPlatform Platform(SelfTestRunner t) => t.Platform;
}
