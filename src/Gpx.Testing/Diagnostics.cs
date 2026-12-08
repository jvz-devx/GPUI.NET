// Failure messages: strict-mode candidates, near misses, tree excerpts, suggestions.
using System.Text;

namespace Gpx.Testing;

internal static class Diagnostics
{
    const int MaxCandidates = 12;

    /// <summary>Message for a locator that matched 0 or &gt;1 elements where one was needed.</summary>
    public static string Strict(Locator loc, UiFrame f, List<int> matches, string action)
    {
        var sb = new StringBuilder();
        if (matches.Count == 0)
        {
            sb.Append(action).Append(": no element matches ").Append(loc.Description).Append(" (strict mode: an action needs exactly one).\n");
            NearMisses(sb, loc, f);
            MissingTestIdHint(sb, loc, f);
            sb.Append("Suggestion: check the role and name against the candidates above; an element is in the tree only with both .Id(...) and .Role(...). ")
              .Append("Give it a stable test id with .AccessibilityId(\"...\") and use GetByTestId, or wait for it with Expect(...).ToBeVisible().");
        }
        else
        {
            sb.Append(action).Append(": ").Append(loc.Description).Append(" resolved to ").Append(matches.Count)
              .Append(" elements (strict mode: an action needs exactly one):\n");
            Candidates(sb, f, matches);
            sb.Append("Suggestion: narrow it with .First()/.Last()/.Nth(i) when the order is the point, scope it inside a container ")
              .Append("(container.GetByRole(...)), add .Filter(hasText: ...), or give the element a stable test id with .AccessibilityId(\"...\") and use GetByTestId.");
        }
        Warnings(sb, f);
        return sb.ToString();
    }

    public static void Candidates(StringBuilder sb, UiFrame f, IReadOnlyList<int> indices)
    {
        int n = 0;
        foreach (var i in indices)
        {
            if (n == MaxCandidates) { sb.Append("  … ").Append(indices.Count - n).Append(" more\n"); break; }
            sb.Append("  ").Append(++n).Append(") ").Append(f.Element(i).Describe()).Append('\n');
        }
    }

    static void NearMisses(StringBuilder sb, Locator loc, UiFrame f)
    {
        if (f.Nodes.Count == 0)
        {
            sb.Append("The accessibility tree is empty: nothing in the window has both .Id(...) and .Role(...), or no frame was drawn.\n");
            return;
        }
        // Near misses: same role as asked (parsed from the description), else the whole tree's first nodes.
        var role = RoleIn(loc.Description);
        var near = role is { } r ? f.Nodes.Where(x => x.Role == r).Select(x => x.Index).ToList() : [];
        if (near.Count > 0)
        {
            sb.Append("Elements with role ").Append(role).Append(" (").Append(near.Count).Append("):\n");
            Candidates(sb, f, near);
        }
        else
        {
            if (role is not null) sb.Append("No element has role ").Append(role).Append(". ");
            sb.Append("The tree has ").Append(f.Nodes.Count).Append(" nodes:\n");
            sb.Append(Excerpt(f, -1, 25));
        }
    }

    static AccessibilityRole? RoleIn(string description)
    {
        const string key = "GetByRole(";
        int ix = description.LastIndexOf(key, StringComparison.Ordinal);
        if (ix < 0) return null;
        int start = ix + key.Length, end = start;
        while (end < description.Length && char.IsLetter(description[end])) end++;
        return Enum.TryParse<AccessibilityRole>(description[start..end], out var r) ? r : null;
    }

    public static void ExpectAccessibility(StringBuilder sb, Locator loc, UiFrame f, bool noMatches)
    {
        if (noMatches && (f.Nodes.Count == 0 || RoleIn(loc.Description) is { } role && !f.Nodes.Any(node => node.Role == role)))
            sb.Append("An element is in the accessibility tree only with both .Id(...) and .Role(...).\n");
        if (noMatches) MissingTestIdHint(sb, loc, f);
        Warnings(sb, f);
    }

    public static void MissingTestIdHint(StringBuilder sb, Locator loc, UiFrame frame)
    {
        foreach (var testId in loc.RequestedTestIds())
        {
            var suffix = "/" + testId;
            foreach (var node in frame.Nodes)
                if (TestIdHint(sb, node, testId, suffix)) return;

            foreach (var id in frame.ElementIds)
            {
                if (!MatchesElementId(id, testId, suffix) || frame.Nodes.Any(node => node.Id == id)) continue;
                AppendTestIdHint(sb, testId);
                sb.Append("The element is not in the accessibility tree. Make sure it also has .Role(...).\n");
                return;
            }
        }
    }

    public static bool TestIdHint(StringBuilder sb, AccessibilityNode node, string testId, string suffix)
    {
        if (node.AuthorId == testId || !MatchesElementId(node.Id, testId, suffix)) return false;
        AppendTestIdHint(sb, testId);
        return true;
    }

    static bool MatchesElementId(string id, string testId, string suffix) => id == testId || id.EndsWith(suffix, StringComparison.Ordinal);

    static void AppendTestIdHint(StringBuilder sb, string testId)
    {
        var quoted = TextMatch.Quote(testId);
        sb.Append("Hint: an element currently has .Id(").Append(quoted).Append("). Add .AccessibilityId(")
          .Append(quoted).Append(") to that element; .Id(...) does not set the test id.\n");
    }

    static void Warnings(StringBuilder sb, UiFrame f)
    {
        if (f.Warnings.Count == 0) return;
        sb.Append("\nAccessibility warnings from the window:\n");
        foreach (var w in f.Warnings.Take(5)) sb.Append("  - ").Append(w).Append('\n');
    }

    /// <summary>Indented tree lines: around a node (its ancestors, itself, its first children) or, with index -1, the top of the tree.</summary>
    public static string Excerpt(UiFrame f, int index, int maxLines = 30)
    {
        var sb = new StringBuilder();
        var nodes = f.Nodes;
        if (nodes.Count == 0) return "  (empty tree)\n";
        IEnumerable<int> lines;
        if (index < 0) lines = Enumerable.Range(0, Math.Min(nodes.Count, maxLines));
        else
        {
            var chain = new List<int>();
            for (int p = index; p >= 0; p = nodes[p].Parent) chain.Add(p);
            chain.Reverse();
            var list = new List<int>(chain);
            foreach (var c in f.ChildrenOf(index).Take(Math.Max(0, maxLines - chain.Count))) list.Add(c);
            lines = list;
        }
        int written = 0;
        foreach (var i in lines)
        {
            var n = nodes[i];
            int depth = 0; for (int p = n.Parent; p >= 0; p = nodes[p].Parent) depth++;
            sb.Append("  ").Append(new string(' ', depth * 2)).Append(i == index ? "→ " : "").Append(f.Element(i).Describe(withPath: false)).Append('\n');
            written++;
        }
        if (index < 0 && nodes.Count > written) sb.Append("  … ").Append(nodes.Count - written).Append(" more nodes\n");
        return sb.ToString();
    }
}
