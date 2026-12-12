namespace Gpx.Analyzers.Tests;

/// <summary>Wrap marked snippets in the same declarations as a standalone probe. Preserve blank lines and
/// indentation: some fixes use the source line number, and the harness compares the entire fixed file.</summary>
internal static class Source
{
    public const string Gpx = "using Gpx;\n\n";
    public const string Headless = "using Gpx;\nusing Gpx.Headless;\n\n";
    public const string Counter = "sealed class Counter { public int Count; }";
    public const string WithCounter = Gpx + Counter + "\n\n";

    public static string Probe(string members) => Probe(Gpx, members);

    public static string Probe(string prelude, string members) => prelude + Block("static class Probe", members);

    public static string View(string name, string members) => Gpx + Renderer(name, members);

    public static string Renderer(string name, string members) => Block($"sealed class {name} : IRender<{name}>", members);

    public static string Render(string statements, string view = "View") =>
        Block($"public IIntoElement Render(Window w, Context<{view}> cx)", statements);

    public static string App(string types, string statements)
    {
        string run = Block("public static void Run()", "using var app = TestAppContext.New();\n" + statements);
        return Headless + types + "\n\n" + Block("public static class Probe", run);
    }

    public static string Block(string declaration, string body) => $$"""
        {{declaration}}
        {
        {{Indent(body)}}
        }
        """;

    public static string Indent(string body) =>
        string.Join('\n', body.Replace("\r\n", "\n").Split('\n').Select(line => line.Length == 0 ? line : "    " + line));
}
