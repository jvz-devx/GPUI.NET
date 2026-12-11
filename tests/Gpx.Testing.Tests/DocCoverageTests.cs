// Keeps the fluent style setters' XML docs complete. Most of them share their typeparam, e and returns tags through
// src/Gpx/Style/StyledExtensions.docs.xml (tools/stylegen/generate.py writes the include for the generated ones), so a new
// setter that skips the include, or adds a parameter without a <param>, fails here instead of shipping half-documented.
using System.Xml.Linq;

namespace Gpx.Testing.Tests;

static class DocCoverageTests
{
    public static void Register(TestRegistry t) => t.Group("doc coverage", t =>
    {
        t.Test("every fluent style setter documents its type parameters, parameters and return value", () =>
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Gpx.xml");
            Assert.True(File.Exists(path), $"{path} is missing: the build copies Gpx's XML docs next to the test binary");
            int setters = 0;
            var gaps = new List<string>();
            foreach (var member in XDocument.Load(path).Descendants("member"))
            {
                var id = member.Attribute("name")?.Value ?? "";
                if (!id.StartsWith("M:Gpx.StyledExtensions.", StringComparison.Ordinal) &&
                    !id.StartsWith("M:Gpx.GridStyledExtensions.", StringComparison.Ordinal)) continue;
                setters++;
                var (typeParameters, parameters) = Shape(id);
                var problems = new List<string>();
                if (member.Elements("typeparam").Count() != typeParameters) problems.Add($"{member.Elements("typeparam").Count()}/{typeParameters} <typeparam>");
                if (member.Elements("param").Count() != parameters) problems.Add($"{member.Elements("param").Count()}/{parameters} <param>");
                if (member.Element("returns") is null) problems.Add("no <returns>");
                if (problems.Count > 0) gaps.Add($"{id}: {string.Join(", ", problems)}");
            }
            Assert.True(setters > 1000, $"only {setters} StyledExtensions/GridStyledExtensions members in {path}");
            Assert.True(gaps.Count == 0, "Style setters with incomplete docs (add <include file='StyledExtensions.docs.xml' " +
                "path='docs/setter/*'/> and a <param> per value parameter):\n  " + string.Join("\n  ", gaps));
        });
    });

    /// <summary>Generic arity and parameter count of a method doc id such as M:Gpx.StyledExtensions.P``1(``0,Gpx.Length).</summary>
    static (int TypeParameters, int Parameters) Shape(string id)
    {
        int open = id.IndexOf('(');
        string head = open < 0 ? id : id[..open];
        int tick = head.IndexOf("``", StringComparison.Ordinal);
        int arity = tick < 0 ? 0 : int.Parse(head[(tick + 2)..]);
        if (open < 0) return (arity, 0);
        int count = 1, depth = 0;
        foreach (char c in id[(open + 1)..id.LastIndexOf(')')])
        {
            if (c is '{' or '[' or '(') depth++;
            else if (c is '}' or ']' or ')') depth--;
            else if (c == ',' && depth == 0) count++;
        }
        return (arity, count);
    }
}
