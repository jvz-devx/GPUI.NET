using System.Security.Cryptography;
using Gpx.Testing;

namespace Gpx.TestShared;

/// <summary>Committed input-recording fixtures (tests/fixtures/input/), shared by Gpx.Input.Tests and Gpx.Kit.Tests. Each owning
/// suite keeps its fixture's file name as a literal in its own source: scripts/gx/replay.sh finds suites by grepping for it.</summary>
static class ReplayFixture
{
    /// <summary>The committed fixture: the copy next to the test binary (the csproj copies tests/fixtures/input/ to testdata/), else
    /// the source checkout.</summary>
    public static string Find(string name) => TestFiles.Find("tests/fixtures/input/" + name);

    /// <summary>The checkout's copy, which regenerating (--record-fixture) writes.</summary>
    public static string SourcePath(string name) => TestFiles.InSourceTree("tests/fixtures/input/" + name);

    /// <summary>Runs validate on text first (it throws for a bad recording), then replaces path atomically, so a rejected
    /// candidate never touches the existing file.</summary>
    public static void Write(string path, string text, Action<string> validate)
    {
        validate(text);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, text);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    /// <summary>Copies the committed fixture name into a scratch directory, gives candidate a wrong final focus and records it over
    /// the copy with record. The write must fail with a message containing expected and leave the copy byte-identical, with no
    /// temporary file left behind.</summary>
    public static void InvalidCandidateLeavesFixture(string name, InputRecording candidate, Action<string, string> record, string expected)
    {
        var scratch = Directory.CreateTempSubdirectory("gpx-replay-");
        try
        {
            var path = Path.Combine(scratch.FullName, name);
            File.Copy(Find(name), path);
            var hash = SHA256.HashData(File.ReadAllBytes(path));
            candidate.FinalFocus = "wrong-focus";
            var failure = Assert.Throws<AssertionException>(() => record(path, candidate.ToJson() + "\n"));
            Assert.True(failure.Message.Contains(expected, StringComparison.Ordinal), failure.Message);
            Assert.SequenceEqual(hash, SHA256.HashData(File.ReadAllBytes(path)));
            Assert.Equal(1, scratch.GetFiles().Length);
        }
        finally { scratch.Delete(recursive: true); }
    }
}
