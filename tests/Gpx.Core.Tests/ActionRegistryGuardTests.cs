using Gpx.Testing;

namespace Gpx.Core.Tests;

// ActionRegistry used to overwrite a name silently, so a keymap entry built whichever type registered last
// (analyzer catalog GPX8003: Editor.Copy and Terminal.Copy share the default name "Tests::Copy").
static class ActionRegistryGuardTests
{
#pragma warning disable GPX8003 // the deliberate collision the guard tests rely on
    static class Editor { public sealed record Copy : IAction; }
    static class Terminal { public sealed record Copy : IAction; }
#pragma warning restore GPX8003
    sealed record Save : IAction;
    // Unsealed, as records are unless the author writes sealed; their factories need arguments.
    record MoveBy(int Lines) : IAction;
    record Scroll(int Rows) : IAction;

    public static void Register(TestRegistry tests)
    {
        tests.Test("guards/action-registry: a name keeps its first type, another type throws, the same type re-registers", () =>
            Prop.ForAll(g => g.List(1, 12, g => (Type: g.Int(0, 2), Name: g.Pick<string?>(null, "a::X", "a::Y"), Form: g.Int(0, 2))), ops =>
            {
                var registry = new ActionRegistry();
                var owner = new Dictionary<string, Type>(StringComparer.Ordinal);
                var nameOf = new Dictionary<Type, string>();
                foreach (var (typeIndex, explicitName, form) in ops)
                {
                    IAction sample = typeIndex switch { 0 => new Editor.Copy(), 1 => new Terminal.Copy(), _ => new Save() };
                    var type = sample.GetType();
                    string name = explicitName ?? sample.Name;
                    Action register = sample switch
                    {
                        Editor.Copy a => Registration(registry, explicitName, form, a),
                        Terminal.Copy a => Registration(registry, explicitName, form, a),
                        Save a => Registration(registry, explicitName, form, a),
                        _ => throw new InvalidOperationException(),
                    };
                    bool conflict = owner.TryGetValue(name, out var first) && first != type;
                    if (conflict)
                    {
                        var error = Assert.Throws<ArgumentException>(register);
                        Assert.True(error.Message.Contains($"'{name}'") && error.Message.Contains("Fix:"), error.Message);
                    }
                    else
                    {
                        register();
                        owner[name] = type;
                        nameOf[type] = name;
                    }
                    foreach (var (n, t) in owner) Assert.Equal(t, registry.Build(n).GetType(), n);
                    foreach (var (t, n) in nameOf) Assert.Equal(n, registry.NameOf(t), t.Name);
                }
            }));

        tests.Test("guards/action-registry: two action types with the same default name cannot both register", () =>
        {
            Assert.Equal(((IAction)new Editor.Copy()).Name, ((IAction)new Terminal.Copy()).Name);
            var registry = new ActionRegistry();
            registry.Register(new Editor.Copy());
            var error = Assert.Throws<ArgumentException>(() => registry.Register(new Terminal.Copy()));
            Assert.True(error.Message.Contains("Editor+Copy") && error.Message.Contains("Terminal+Copy"), error.Message);
            Assert.Equal(typeof(Editor.Copy), registry.Build(((IAction)new Editor.Copy()).Name).GetType());
        });

        // Gap in 55b6c522: the conflict was keyed on the declared type, so Register<IAction>(...) never conflicted.
        tests.Test("regress/action-registry: factories declared as IAction keep a name's first runtime type like concrete ones", () =>
            Prop.ForAll(g => g.List(1, 12, g => (Type: g.Int(0, 2), Name: g.Pick<string?>(null, "a::X", "a::Y"), Form: g.Int(0, 2), Declared: g.Bool())), ops =>
            {
                var registry = new ActionRegistry();
                var owner = new Dictionary<string, Type>(StringComparer.Ordinal);
                var nameOf = new Dictionary<Type, string>();
                foreach (var (typeIndex, explicitName, form, declared) in ops)
                {
                    IAction sample = typeIndex switch { 0 => new Editor.Copy(), 1 => new Terminal.Copy(), _ => new Save() };
                    var type = sample.GetType();
                    string name = explicitName ?? sample.Name;
                    Action register = declared ? Registration<IAction>(registry, explicitName, form, sample) : sample switch
                    {
                        Editor.Copy a => Registration(registry, explicitName, form, a),
                        Terminal.Copy a => Registration(registry, explicitName, form, a),
                        Save a => Registration(registry, explicitName, form, a),
                        _ => throw new InvalidOperationException(),
                    };
                    if (owner.TryGetValue(name, out var first) && first != type) Assert.Throws<ArgumentException>(register);
                    else { register(); owner[name] = type; nameOf[type] = name; }
                    foreach (var (n, t) in owner) Assert.Equal(t, registry.Build(n).GetType(), n);
                    foreach (var (t, n) in nameOf) Assert.Equal(n, registry.NameOf(t), t.Name);
                }
            }));

#pragma warning disable GPX8003 // the deliberate conflicts these tests check at run time
        // R13-REVIEW5 finding 3: 33dd5829 let a factory that needs arguments replace (or be replaced under) a name before its first
        // build, so a second registration of another type under the name went through. Its type is unknown, so the name is refused.
        tests.Test("regress/action-registry: an IAction factory that needs arguments is checked on build, and nothing else takes its name", () =>
        {
            var args = System.Text.Json.JsonDocument.Parse("{}").RootElement;
            var registry = new ActionRegistry();
            registry.Register<IAction>("a::X", a => a is null ? throw new ArgumentException("needs arguments") : new Save());
            Assert.Null(registry.NameOf(typeof(Save)), "unknown until the first build");
            Assert.Throws<ArgumentException>(() => registry.Register<IAction>("a::X", a => a is null ? throw new ArgumentException("needs arguments") : new Editor.Copy()));
            Assert.Throws<ArgumentException>(() => registry.Register<IAction>("a::X", _ => new Terminal.Copy()));
            Assert.Throws<ArgumentException>(() => registry.Register("a::X", () => new Save()));
            Assert.Equal(typeof(Save), registry.Build("a::X", args).GetType());
            Assert.Equal("a::X", registry.NameOf(typeof(Save)));
            registry.Register("a::X", () => new Save()); // its type is now known: the same type re-registers
            Assert.Throws<ArgumentException>(() => registry.Register<IAction>("a::X", a => a is null ? throw new ArgumentException("needs arguments") : new Save()));
            Assert.Equal(typeof(Save), registry.Build("a::X", args).GetType());
            registry.Register<IAction>("a::Y", a => a is null ? throw new ArgumentException("needs arguments") : a.Value.ValueKind == System.Text.Json.JsonValueKind.Object ? new Save() : new Editor.Copy());
            Assert.Equal(typeof(Save), registry.Build("a::Y", args).GetType());
            var error = Assert.Throws<ActionBuildException>(() => registry.Build("a::Y", System.Text.Json.JsonDocument.Parse("1").RootElement));
            Assert.True(error.Message.Contains("'a::Y'") && error.Message.Contains("Fix:"), error.Message);
        });

        // R13-REVIEW5 finding 3: Register<MoveBy>("editor::Move", ...) then Register<Scroll>("editor::Move", ...) with unsealed records
        // whose factories need arguments replaced the first silently, and Register called the factories to learn their type.
        tests.Test("regress/action-registry: a taken name refuses every registration not known to build its type, and the first one stays", () =>
            Prop.ForAll(g => g.List(1, 14, g => (Kind: g.Int(0, 5), Name: g.Pick("a::X", "a::Y"), Build: g.Chance(0.3))), ops =>
            {
                var args = System.Text.Json.JsonDocument.Parse("""{"lines":2,"rows":3}""").RootElement;
                var registry = new ActionRegistry();
                int calls = 0;
                // Per name: the type its registration is known to build (null until built when unknown) and the type it does build.
                var model = new Dictionary<string, (Type? Owner, Type Builds)>(StringComparer.Ordinal);
                foreach (var (kind, name, build) in ops)
                {
                    Type builds = kind switch { 0 or 3 => typeof(MoveBy), 1 or 5 => typeof(Scroll), _ => typeof(Save) };
                    Type? known = kind is 3 or 5 ? null : builds;
                    Action register = kind switch
                    {
                        0 => () => registry.Register<MoveBy>(name, a => { calls++; return new MoveBy(a!.Value.GetProperty("lines").GetInt32()); }),
                        1 => () => registry.Register<Scroll>(name, a => { calls++; return new Scroll(a!.Value.GetProperty("rows").GetInt32()); }),
                        2 => () => registry.Register<Save>(name, _ => { calls++; return new Save(); }),
                        3 => () => registry.Register<IAction>(name, a => { calls++; return new MoveBy(a!.Value.GetProperty("lines").GetInt32()); }),
                        4 => () => registry.Register<IAction>(name, _ => { calls++; return new Save(); }),
                        _ => () => registry.Register<IAction>(name, a => { calls++; return new Scroll(a!.Value.GetProperty("rows").GetInt32()); }),
                    };
                    int before = calls;
                    bool replaces = !model.TryGetValue(name, out var first) || first.Owner is { } owner && known == owner;
                    if (replaces) { register(); model[name] = (known, builds); }
                    else
                    {
                        var error = Assert.Throws<ArgumentException>(register);
                        Assert.True(error.Message.Contains($"'{name}'") && error.Message.Contains("Fix:"), error.Message);
                    }
                    // Only a factory declared as IAction is called (once, with null arguments) to learn its type.
                    Assert.Equal(kind >= 3 ? 1 : 0, calls - before, $"factory calls during Register (kind {kind})");
                    Assert.Equal(string.Join(",", model.Keys.Order()), string.Join(",", registry.Names.Order()), "registered names");
                    if (!build) continue;
                    foreach (var (n, entry) in model.ToArray())
                    {
                        Assert.Equal(entry.Builds, registry.Build(n, args).GetType(), $"{n} builds the first registration's type");
                        model[n] = (entry.Builds, entry.Builds);
                    }
                }
                foreach (var (n, entry) in model) Assert.Equal(entry.Builds, registry.Build(n, args).GetType(), $"{n} builds the first registration's type");
            }, cases: 300));
#pragma warning restore GPX8003
    }

    // Each public Register overload, with the action's concrete type as A.
    static Action Registration<A>(ActionRegistry registry, string? name, int form, A sample) where A : IAction => (name, form) switch
    {
        (null, 0) => () => registry.Register(sample),
        (null, _) => () => registry.Register(() => sample),
        (_, 0) => () => registry.Register(name, () => sample),
        _ => () => registry.Register(name, _ => sample),
    };
}
