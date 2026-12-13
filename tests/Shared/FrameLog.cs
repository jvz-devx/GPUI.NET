// Collects the FrameProfile of every frame a window draws, for the stutter guards (docs/PERFORMANCE.md). It turns on
// WindowDiagnostics.ProfileFrames with a zero LongFrameBudget, so every profiled frame counts as long and stays in LongFrames;
// Take() returns the frames drawn since the previous call and fails if one was missed (LongFrames keeps the last 32).
// Drive measured steps through TestAppContext input and draws, not through UiSession: its locators draw their frames with
// WindowDiagnostics.Enabled on, which turns view reuse off and records nodes, so those frames cost more than an app's.
using Gpx.Testing;

namespace Gpx.TestShared;

sealed class FrameLog
{
    readonly Window _window;
    long _last;

    public FrameLog(Window window)
    {
        _window = window;
        window.Diagnostics.LongFrameBudget = TimeSpan.Zero;
        window.Diagnostics.ProfileFrames = true;
        _last = window.FrameCount;
    }

    /// <summary>The profiles of the frames drawn since the last call, oldest first.</summary>
    public List<FrameProfile> Take(string step)
    {
        long drawn = _window.FrameCount;
        var frames = _window.Diagnostics.LongFrames.Where(p => p.Frame > _last).ToList();
        if (frames.Count != drawn - _last || frames.Count > 0 && frames[0].Frame != _last + 1)
            throw new AssertionException($"{step}: drew frames {_last + 1}..{drawn} but {frames.Count} profiles were kept " +
                "(more than 32 frames in one step, or a frame with no measured time)");
        _last = drawn;
        return frames;
    }

    /// <summary>Runs a step and returns the profiles of the frames it drew.</summary>
    public List<FrameProfile> Step(string step, Action body)
    {
        Take(step + " (before)");
        body();
        return Take(step);
    }
}
