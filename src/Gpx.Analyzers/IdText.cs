using System.Text;

namespace Gpx.Analyzers;

/// <summary>Element-id text that GPX6006 and GPX6009 suggest.</summary>
internal static class IdText
{
    /// <summary>"Save draft!" becomes "save-draft"; at most 32 characters.</summary>
    public static string Kebab(string text)
    {
        var builder = new StringBuilder();
        bool dash = false;
        for (int i = 0; i < text.Length && builder.Length < 32; i++)
        {
            char c = text[i];
            if (char.IsLetterOrDigit(c) && c < 128)
            {
                if (char.IsUpper(c) && i > 0 && char.IsLower(text[i - 1]) && builder.Length > 0) dash = true;
                if (dash && builder.Length > 0) builder.Append('-');
                builder.Append(char.ToLowerInvariant(c));
                dash = false;
            }
            else dash = true;
        }
        return builder.ToString();
    }
}
