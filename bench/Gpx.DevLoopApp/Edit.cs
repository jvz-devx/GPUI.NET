namespace DevLoopApp;

/// <summary>The only file the dev-loop benchmark edits (bench/Gpx.BenchRunner/DevLoop.cs rewrites the string after the marker and
/// restores the file afterwards). Changing the body of Label() is a method-body edit, which .NET hot reload can apply in place.</summary>
static class Edit
{
    public static string Label() => /*LABEL*/"devloop edit 0";
}
