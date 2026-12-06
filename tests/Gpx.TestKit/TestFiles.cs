namespace Gpx.Testing;

/// <summary>
/// Committed files a test reads (replay fixtures, the Kit registry). A test project copies them next to its binary under
/// <c>testdata/</c> with their repository-relative path (build and publish output), so a published test binary on another host
/// runs without the source checkout. Lane TX1.
/// </summary>
public static class TestFiles
{
    /// <summary>The folder next to the test binary that holds the copies.</summary>
    public const string OutputFolder = "testdata";

    /// <summary>The source checkout (the directory holding Gpx.slnx above the test binary), or null for a binary outside the tree.</summary>
    public static string? SourceRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Gpx.slnx"))) return d.FullName;
        return null;
    }

    /// <summary>The copy next to the binary (<c>testdata/&lt;path&gt;</c>) when it exists, else the file in the source checkout.
    /// Throws <see cref="FileNotFoundException"/> naming both places when neither has it.</summary>
    public static string Find(string repoRelativePath)
    {
        var copy = Path.Combine(AppContext.BaseDirectory, OutputFolder, Native(repoRelativePath));
        if (File.Exists(copy)) return copy;
        var root = SourceRoot();
        var inTree = root is null ? null : Path.Combine(root, Native(repoRelativePath));
        if (inTree is not null && File.Exists(inTree)) return inTree;
        throw new FileNotFoundException($"{repoRelativePath}: no copy at {copy} (the test project copies it at build/publish) and " +
            (root is null ? "no source checkout (Gpx.slnx) above " + AppContext.BaseDirectory : "not in the source checkout " + root), repoRelativePath);
    }

    /// <summary>The path inside the source checkout, for a test that regenerates a committed file (GPX_UPDATE_FIXTURES=1).
    /// Throws when the binary runs outside the tree.</summary>
    public static string InSourceTree(string repoRelativePath) =>
        Path.Combine(SourceRoot() ?? throw new InvalidOperationException(
            $"regenerating {repoRelativePath} needs the source checkout, but no Gpx.slnx is above {AppContext.BaseDirectory}"), Native(repoRelativePath));

    static string Native(string repoRelativePath) => Path.Combine(repoRelativePath.Split('/', StringSplitOptions.RemoveEmptyEntries));
}
