namespace Upgrade;

#nullable enable
public sealed class Probe
{
#if NULLABLE
    public string? Label => null;
#else
    public string Label => "ready";
#endif
#if !REMOVE
#if DEPRECATE
    [System.Obsolete("Use Label")]
#endif
    public int Read(int index) => index;
#endif
#if ADD
    public int Count => 1;
#endif
}
