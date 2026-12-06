namespace Gpx.Platform.Linux.Text;

// Selection follows gpui_wgpu's run spans: ASCII starts a primary span. The primary
// has first refusal on other graphemes, then the active app fallback, then the list.
// A -1 leaves selection to the normal fontconfig/emoji path.
internal static class AppFontCascade
{
    internal static int Select(int primary, int current, int codePoint, ReadOnlySpan<int> ordered, Func<int, int, bool> covers)
    {
        if (ordered.IsEmpty || codePoint <= 127 || covers(primary, codePoint)) return -1;
        if (current >= 0 && covers(current, codePoint)) return current;
        foreach (int candidate in ordered)
            if (covers(candidate, codePoint)) return candidate;
        return -1;
    }
}
