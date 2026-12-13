using System.Diagnostics;
using System.Runtime.CompilerServices;
using Gpx.Styling;

namespace Gpx;

/// <summary>Marks a static method returning an <see cref="IIntoElement"/> for <c>gx preview</c>.
/// Take no arguments or a <see cref="Window"/> and an <see cref="App"/>. The host calls the method
/// on each render. Use <c>window.UseState</c> for sample state that survives edits.</summary>
/// <param name="name">Label in the preview list. Defaults to the method name.</param>
/// <param name="file">Source file supplied by the compiler.</param>
/// <param name="line">Attribute line supplied by the compiler.</param>
[Conditional("DEBUG")]
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class PreviewAttribute(string? name = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) : Attribute
{
    /// <summary>Label in the preview list, or null for the method name.</summary>
    public string? Name { get; } = name;
    /// <summary>Source file for editor navigation.</summary>
    public string File { get; } = file;
    /// <summary>One-based attribute line.</summary>
    public int Line { get; } = line;
    /// <summary>Width in logical pixels.</summary>
    public int Width { get; set; } = 480;
    /// <summary>Height in logical pixels.</summary>
    public int Height { get; set; } = 320;
    /// <summary>Initial appearance of the preview.</summary>
    public ThemeAppearance Theme { get; set; }
}
