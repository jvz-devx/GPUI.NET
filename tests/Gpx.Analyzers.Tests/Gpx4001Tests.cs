using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX4001: a Spawn body that uses a captured Context&lt;T&gt;, writes through captured leased state, or writes to the entity's own
/// fields through <c>this</c>. No code fix: moving statements into <c>weak.TryUpdate</c> changes when (and whether) they run, and
/// statements around awaits can't move at all.</summary>
public static class Gpx4001Tests
{
    public static void Register(TestRegistry t) => t.Group("GPX4001", t =>
    {
        t.Test("the catalog example: a this-write and a captured context in a view's Spawn body", () => Verify.NoCodeFix("""
            using Gpx;

            sealed class Doc : IRender<Doc>
            {
                public string Text = "";
                public int Loads;

                public IIntoElement Render(Window window, Context<Doc> cx) => Ui.Div().Child(Text);

                static Task<string> ReadFile() => Task.FromResult("text");

                public void Load(Context<Doc> cx) => cx.Spawn(async (weak, app) =>
                {
                    var text = await app.BackgroundExecutor.Run(ReadFile);
                    {|GPX4001:this.Text|} = text;
                    {|GPX4001:Loads|}++;
                    {|GPX4001:cx|}.Notify();
                });
            }
            """));

        t.Test("captured state and context of an Update callback, compound assignments and nested member writes", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Inner { public int Value; }
            sealed class Model { public int Count; public Inner Inner = new(); public string Name = ""; }

            static class Probe
            {
                public static void Check(Entity<Model> model, App app) => model.Update(app, (state, cx) =>
                {
                    cx.Spawn(async (weak, a) =>
                    {
                        await Task.Yield();
                        {|GPX4001:state.Count|} += 1;
                        {|GPX4001:state.Inner.Value|} = 2;
                        {|GPX4001:state.Name|} ??= "x";
                        var id = {|GPX4001:cx|}.EntityId;
                    });
                });
            }
            """));

        t.Test("the WeakEntity path, reads, non-entity state and App.Spawn from a non-entity type stay clean", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Model { public int Count; }

            sealed class Kit
            {
                public bool Open;

                public void Close(App app) => app.Spawn(async a =>
                {
                    await Task.Yield();
                    Open = false;
                });
            }

            sealed class Doc : IRender<Doc>
            {
                public int Count;
                readonly string _path = "p";
                public IIntoElement Render(Window window, Context<Doc> cx) => Ui.Div();

                public void Load(Context<Doc> cx, Entity<Model> model) => cx.Spawn(async (weak, app) =>
                {
                    string path = _path;
                    int seen = Count;
                    model.Update(app, (m, c) => m.Count = seen);
                    await Task.Yield();
                    weak.TryUpdate(app, (self, c) => { self.Count++; c.Notify(); });
                    var local = new Model();
                    local.Count = 1;
                });
            }
            """));

        t.Test("blind spots stay silent: method calls on state, helper objects and lambdas nested in the body", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Model { public List<int> Items = []; public void Reset() => Items.Clear(); }

            static class Probe
            {
                public static void Check(Entity<Model> model, App app) => model.Update(app, (state, cx) =>
                    cx.Spawn(async (weak, a) =>
                    {
                        await Task.Yield();
                        state.Reset();
                        state.Items.Add(1);
                        Action later = () => state.Items = [];
                    }));
            }
            """));

        // R13 review 5, minor 7: a deconstruction, a ref argument and a context kept in a local went unreported.
        t.Test("reported: deconstruction and ref or out writes, and a context alias declared outside the body", () => Verify.Diagnostics("""
            using System.Threading;
            using Gpx;

            sealed class Doc : IRender<Doc>
            {
                public int A, B, Hits, Parsed;
                public IIntoElement Render(Window window, Context<Doc> cx) => Ui.Div();

                public void Load(Context<Doc> cx)
                {
                    var c = cx;
                    Context<Doc> again = c;
                    c = again;
                    cx.Spawn(async (weak, app) =>
                    {
                        await Task.Yield();
                        ({|GPX4001:A|}, {|GPX4001:this.B|}) = (1, 2);
                        Interlocked.Increment(ref {|GPX4001:Hits|});
                        int.TryParse("3", out {|GPX4001:Parsed|});
                        {|GPX4001:c|}.Notify();
                        {|GPX4001:again|}.Notify();
                    });
                }
            }
            """));

        t.Test("not reported: deconstruction into locals, ref to a local, and a context local declared in a nested callback", () => Verify.Diagnostics("""
            using System.Threading;
            using Gpx;

            sealed class Doc : IRender<Doc>
            {
                public int A;
                public IIntoElement Render(Window window, Context<Doc> cx) => Ui.Div();

                public void Load(Context<Doc> cx)
                {
                    cx.Spawn(async (weak, app) =>
                    {
                        await Task.Yield();
                        var (x, y) = (1, 2);
                        int hits = x + y;
                        Interlocked.Increment(ref hits);
                        weak.TryUpdate(app, (self, inner) => { var mine = inner; (self.A, hits) = (hits, 0); mine.Notify(); });
                    });
                }
            }
            """));

        t.Test("adversarial rewrites keep every report", () => ThreadVariants.Check("""
            using Gpx;

            sealed class Model { public int Count; }

            static class Probe
            {
                public static void Check(Entity<Model> model, App app) => model.Update(app, (state, cx) =>
                    cx.Spawn(async (weak, a) =>
                    {
                        await Task.Yield();
                        {|GPX4001:state.Count|}++;
                        {|GPX4001:cx|}.Notify();
                        weak.TryUpdate(a, (s, c) => s.Count++);
                    }));
            }
            """, ["model", "app", "state", "cx", "weak", "a"]));
    });
}
