using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX1002: an Entity&lt;T&gt; used as an element when T does not implement IRender&lt;T&gt;.</summary>
public static class Gpx1002Tests
{
    const string Store = """

        sealed class Store { public int Count; }
        sealed class StoreView : IRender<StoreView> { public IIntoElement Render(Window window, Context<StoreView> cx) => Ui.Div(); }
        """;

    public static void Register(TestRegistry t) => t.Group("GPX1002", t =>
    {
        t.Test("runs and throws: a model entity as a child fails the first layout", () => BorrowEvidence.Throws("""
            using Gpx;
            using Gpx.Headless;

            sealed class Store { public int Count; }

            sealed class Panel(Entity<Store> store) : IRender<Panel>
            {
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div().Child({|GPX1002:store|});
            }

            public static class Probe
            {
                public static void Run()
                {
                    using var app = TestAppContext.New();
                    app.OpenWindow<Panel>((w, a) => { var store = a.New(() => new Store()); return a.New(() => new Panel(store)); });
                    app.Draw();
                }
            }
            """, "InvalidOperationException", "does not implement IRender<Store>"));

        t.Test("reported: child, return value, local, lambda result, IntoElement and ToAnyView", () => Verify.Diagnostics("""
            using Gpx;

            static class Probe
            {
                static IIntoElement Make(Entity<Store> store) => {|GPX1002:store|};

                public static void Run(Entity<Store> store, Img img)
                {
                    var div = Ui.Div().Child({|GPX1002:store|});
                    IIntoElement element = {|GPX1002:store|};
                    img.WithFallback(() => {|GPX1002:store|});
                    _ = {|GPX1002:store.IntoElement|}();
                    _ = {|GPX1002:store.ToAnyView|}();
                    div.Child((IIntoElement){|GPX1002:store|});
                }
            }
            """ + Store));

        t.Test("reported: collections, arrays and element type arguments", () => Verify.Diagnostics("""
            using Gpx;

            static class Probe
            {
                public static void Run(Entity<Store> store, List<Entity<Store>> stores, Entity<Store>[] array)
                {
                    Ui.Div().Children({|GPX1002:stores|});
                    Ui.Div().Children({|GPX1002:array|});
                    Ui.Div().Children({|GPX1002:store|}, {|GPX1002:store|});
                    _ = {|GPX1002:store.WithAnimation|}(new ElementId("pulse"), new Animation(TimeSpan.FromSeconds(1)), (e, t) => e);
                    _ = {|GPX1002:Ui.UniformList|}(new ElementId("rows"), 3, (range, w, app) => stores);
                    Func<Entity<Store>> make = () => store;
                    Func<IIntoElement> later = {|GPX1002:make|};
                }
            }
            """ + Store));

        t.Test("not reported: views, abstract and interface types, object, type parameters and other conversions", () => Verify.Diagnostics("""
            using Gpx;

            abstract class Page { }
            interface IPage { }
            abstract class Base<TSelf> : IRender<TSelf> where TSelf : class { public IIntoElement Render(Window window, Context<TSelf> cx) => Ui.Div(); }
            sealed class Derived : Base<Derived> { }

            static class Probe
            {
                static Div Wrap<T>(Entity<T> entity) where T : class => Ui.Div().Child(entity);

                public static void Run(Entity<StoreView> view, Entity<Page> page, Entity<IPage> ipage, Entity<object> any, Entity<Derived> derived, Entity<Store> store, App app)
                {
                    Ui.Div().Child(view).Child(page).Child(ipage).Child(any).Child(derived).Child(view.ToAnyView());
                    AnyEntity untyped = store;
                    object boxed = store;
                    List<AnyEntity> all = [store];
                    _ = store.Read(app).Count;
                }
            }
            """ + Store));
    });
}
