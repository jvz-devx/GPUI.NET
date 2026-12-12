using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

sealed record OpenPaletteAction : IAction;

static class PaletteTests
{
    public static void Register(TestRegistry t)
    {
        t.Group("palette", t =>
        {
            t.Test("query lifetime follows the mounted palette through dismissal and window close", () =>
            {
                bool mounted = false, open = false, closeWindow = false;
                int dismissed = 0, ran = 0;
                using var cx = H.Open((_, _) =>
                {
                    var body = Div();
                    if (mounted)
                        body.Child(Kit.CommandPalette("palette", open)
                            .Commands(Kit.Command("Open file").OnRun((_, _) => ran++))
                            .OnOpenChange((v, w, _) =>
                            {
                                dismissed++;
                                mounted = open = v;
                                if (closeWindow) w.Close(); else w.Refresh();
                            }));
                    return body;
                });
                var window = cx.Window!;
                int baseline = cx.App.EntityCount;
                void Show(bool mount, bool show)
                {
                    mounted = mount;
                    open = show;
                    window.Refresh();
                    cx.RunUntilParked();
                }
                for (int i = 0; i < 3; i++)
                {
                    Show(true, true);
                    Assert.Equal(baseline + 1, cx.App.EntityCount);
                    cx.SimulateInput("file");
                    cx.SimulateKeystrokes(i == 0 ? "enter" : "escape");
                    Assert.Equal(i + 1, dismissed);
                    Assert.Equal(baseline, cx.App.EntityCount, "unmount releases the query");
                }
                Assert.Equal(1, ran);
                Show(true, true);
                cx.SimulateInput("file");
                Show(true, false);
                Show(false, false);
                Assert.Equal(baseline, cx.App.EntityCount, "unmount after closing releases the query");
                closeWindow = true;
                Show(true, true);
                cx.SimulateKeystrokes("escape");
                Assert.True(window.IsClosed);
                Assert.Equal(4, dismissed);
                Assert.Equal(0, cx.App.EntityCount, "closing in OnOpenChange releases both root and query");
            });

            t.Test("ranking: prefix > word start > initials > substring > subsequence; no match is filtered out", () =>
            {
                Command[] cmds = [Kit.Command("Toggle sidebar"), Kit.Command("Open file"), Kit.Command("Close other files"), Kit.Command("Reopen closed tab"), Kit.Command("Format document")];
                Assert.SequenceEqual(new[] { "Open file", "Reopen closed tab" }, CommandPalette.Filter(cmds, "open").Select(c => c.Title));
                Assert.Equal("Open file", CommandPalette.Filter(cmds, "of")[0].Title);
                Assert.Equal("Close other files", CommandPalette.Filter(cmds, "files")[0].Title);
                Assert.Equal(0, CommandPalette.Filter(cmds, "zzz").Count);
                Assert.Equal(cmds.Length, CommandPalette.Filter(cmds, "  ").Count);
            });

            t.Test("open by key binding, type, arrows, Enter runs and focus returns; Escape closes", () =>
            {
                bool open = false;
                var ran = new List<string>();
                var opener = new KitAnchor();
                var cx = H.Open((w, app) => Div().Id("app").KeyContext("PaletteApp").P(10)
                    .OnAction<OpenPaletteAction>((_, w2, _) => { open = true; w2.Refresh(); })
                    .Child(Kit.Button("Start").AnchoredBy(opener))
                    .Child(Kit.CommandPalette("palette", open)
                        .Commands(Kit.Command("Open file").OnRun((_, _) => ran.Add("open")),
                                  Kit.Command("Save file").OnRun((_, _) => ran.Add("save")),
                                  Kit.Command("Show toast").OnRun((_, _) => ran.Add("toast")))
                        .OnOpenChange((v, w2, _) => { open = v; w2.Refresh(); })));
                cx.Update(app => app.BindKeys(new KeyBinding("cmd-k", new OpenPaletteAction(), "PaletteApp")));
                cx.SimulateClick(H.Center(opener));
                var start = cx.Window!.FocusedHandle;
                cx.SimulateKeystrokes("cmd-k");
                Assert.True(open, "cmd-k opens");
                Assert.True(H.HasOverlay(cx, "palette"));
                Assert.False(Equals(start, cx.Window!.FocusedHandle), "query field has focus");
                cx.SimulateInput("file");
                cx.SimulateKeystrokes("down enter");
                Assert.SequenceEqual(new[] { "save" }, ran, "down moved to the second match");
                Assert.False(open);
                Assert.True(Equals(start, cx.Window!.FocusedHandle), "focus returns to the button");

                cx.SimulateKeystrokes("cmd-k");
                Assert.True(open);
                cx.SimulateKeystrokes("escape");
                Assert.False(open, "escape closes");
                Assert.True(Equals(start, cx.Window!.FocusedHandle), "focus returns after escape");
            });
        });
    }
}
