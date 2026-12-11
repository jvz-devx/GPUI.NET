using Gpx.Platform.Linux.Text;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

// R12-COVER: Linux paths no suite reached before (Linux headless coverage union).
static class CoverageGapLinuxTests
{
    // Characters whose Bidi_Class the subset table models exactly (the FriBidi oracle's alphabet).
    static readonly string[] Alphabet = ["a", "b", "Z", "ש", "ל", "ل", "م", "1", "9", "٣", "۵", " ", ",", ".", "/", "+", "-", "$", "%", "(", ")", "[", "]", "!", "\t", "€"];

    public static void Register(TestRegistry t) => t.Group("cover", t =>
    {
        // The FriBidi oracle leaves the explicit marks out on purpose, so no test reached their classes. LRM, RLM and ALM are
        // strong characters (UAX #9 Table 4): a line with one resolves exactly like the line with a strong letter of the same class
        // in its place. The embedding, override and isolate controls are outside the documented subset and resolve like BN, removed
        // by X9: the other characters keep the levels and paragraph level of the line without the control.
        t.Test("bidi: LRM, RLM and ALM resolve like a strong letter, and embedding and isolate controls leave the rest as if absent", () =>
            Prop.ForAll(g => g.List(0, 16, g => g.Pick(Alphabet)), chars =>
            {
                string line = string.Concat(chars);
                var without = UnicodeBidi.Resolve(line);
                foreach (int mark in (int[])[0x200E, 0x200F, 0x061C, 0x202A, 0x202B, 0x202C, 0x202D, 0x202E, 0x2066, 0x2067, 0x2068, 0x2069])
                    for (int at = 0; at <= line.Length; at++)
                    {
                        var got = UnicodeBidi.Resolve(line.Insert(at, char.ConvertFromUtf32(mark)));
                        string what = $"U+{mark:X4} at {at} in '{line}'";
                        string? letter = mark switch { 0x200E => "a", 0x200F => "ש", 0x061C => "ل", _ => null };
                        if (letter is not null)
                        {
                            var same = UnicodeBidi.Resolve(line.Insert(at, letter));
                            Assert.Equal(same.ParagraphLevel, got.ParagraphLevel, what + ": paragraph level");
                            Assert.SequenceEqual(same.Levels, got.Levels, what + ": levels");
                        }
                        else
                        {
                            Assert.Equal(without.ParagraphLevel, got.ParagraphLevel, what + ": paragraph level");
                            Assert.SequenceEqual(without.Levels, got.Levels.Where((_, i) => i != at).ToArray(), what + ": levels of the other characters");
                        }
                    }
            }, cases: 400));
    });
}
