// Package version rules, the same as packaging/version.sh. verify-consumer.cs includes this file; Gpx.Core.Tests links it.
using System.Text.RegularExpressions;

namespace GpxPackaging;

static class VersionRules
{
    const string SemVerId = "(0|[1-9][0-9]*|[0-9]*[a-z-][0-9a-z-]*)";
    public static readonly Regex PackageVersion = new($"^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)(-{SemVerId}(\\.{SemVerId})*)?$", RegexOptions.CultureInvariant);
    // Gpx.<version>.nupkg (the core package only: other ids continue with a letter) and the <.version>.nupkg tail of any package file.
    public static readonly Regex GpxCoreFile = new(@"^Gpx\.([0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?)\.nupkg$", RegexOptions.CultureInvariant);
    public static readonly Regex PackageFileVersion = new(@"\.[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?\.nupkg$", RegexOptions.CultureInvariant);
    public static bool IsLocalVersion(string v) => v.EndsWith("-local", StringComparison.Ordinal) || v.Contains("-local.", StringComparison.Ordinal);
}
