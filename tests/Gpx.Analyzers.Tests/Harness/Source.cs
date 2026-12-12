namespace Gpx.Analyzers.Tests;

/// <summary>Wrap marked snippets in the same declarations as a standalone probe. Preserve blank lines and
/// indentation: some fixes use the source line number, and the harness compares the entire fixed file.</summary>
internal static class Source
{
    public const string Gpx = "using Gpx;\n\n";
    public const string Headless = "using Gpx;\nusing Gpx.Headless;\n\n";
    public const string Counter = "sealed class Counter { public int Count; }";
    public const string WithCounter = Gpx + Counter + "\n\n";
    public const string WithModel = Gpx + "sealed class Model { public int Count; }\n";
    public const string Feed = """
        static class Feed
        {
            public static async IAsyncEnumerable<int> Items() { await Task.Yield(); yield return 1; }
        }
        """ + "\n\n";

    public static string Probe(string members) => Probe(Gpx, members);

    public static string Probe(string prelude, params string[] members) =>
        prelude + Block("static class Probe", members);

    public static string Check(string parameters, string body, string prelude = Gpx) =>
        Probe(prelude, Block($"public static void Check({parameters})", body));

    public static string Run(string parameters, string body, string prelude = Gpx) =>
        Probe(prelude, Block($"public static void Run({parameters})", body));

    public static string View(string name, string members) => Gpx + Renderer(name, members);

    public static string Renderer(string name, string members) => Block($"sealed class {name} : IRender<{name}>", members);

    public static string Render(string statements, string view = "View", string window = "w") =>
        Block($"public IIntoElement Render(Window {window}, Context<{view}> cx)", statements);

    public static string RenderView(string name, string body, string window = "window", string members = "") =>
        Renderer(name, members + Render(body, name, window));

    public static string App(string types, string statements)
    {
        string run = Block("public static void Run()", "using var app = TestAppContext.New();\n" + statements);
        return Headless + types + "\n\n" + Block("public static class Probe", run);
    }

    public static string Block(string declaration, params string[] members) => $$"""
        {{declaration}}
        {
        {{Indent(string.Join("\n\n", members))}}
        }
        """;

    public static string Indent(string body) =>
        string.Join('\n', body.Replace("\r\n", "\n").Split('\n').Select(line => line.Length == 0 ? line : "    " + line));
}

/// <summary>Methods with a Spawn callback. The receiver and lambda names are part of the test source.</summary>
internal static class Spawn
{
    public static string App(string method, string body, string result = "void") =>
        Source.Block($"public static {result} {method} => app.Spawn(async a =>", body) + ");";

    public static string Root(string method, string body, string app = "app") =>
        Source.Block($"public static void {method} => root.Spawn(async {app} =>", body) + ");";

    public static string Context(string method, string body, string app = "app") =>
        Source.Block($"public static void {method} => cx.Spawn(async (weak, {app}) =>", body) + ");";
}
