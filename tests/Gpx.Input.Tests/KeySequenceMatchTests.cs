using Gpx.Testing;

namespace Gpx.Input.Tests;

static class KeySequenceMatchTests
{
    public static void Register(TestRegistry tests) => tests.Test("keymap/binding/classify typed strokes", () =>
    {
        var binding = new KeyBinding("g g", new Alpha());
        var stroke = Keystroke.Parse("g");
        var other = Keystroke.Parse("x");
        Assert.Equal(KeySequenceMatch.None, binding.Classify([other]));
        Assert.Equal(KeySequenceMatch.Partial, binding.Classify([]));
        Assert.Equal(KeySequenceMatch.Partial, binding.Classify([stroke]));
        Assert.Equal(KeySequenceMatch.Complete, binding.Classify([stroke, stroke]));
        Assert.Equal(KeySequenceMatch.None, binding.Classify([stroke, other]));
        Assert.Equal(KeySequenceMatch.None, binding.Classify([stroke, stroke, stroke]));
    });
}
