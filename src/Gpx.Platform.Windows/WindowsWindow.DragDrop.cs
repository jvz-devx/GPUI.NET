// OS file drag & drop into a window → FileDropEvent (C's contract, CHANGELOG 00:58): Entered with the paths, Pending while
// moving, Submit on drop (the drop is accepted when a target took the files: result.Propagate == false), Exited when the drag
// leaves. OLE IDropTarget when the UI thread could initialize OLE (STA), else WM_DROPFILES (drop only: Entered + Pending + Submit
// at the drop point, no hover feedback while dragging). Upstream: gpui_windows window.rs / events.rs.
using Gpx.Platform.Windows.Input;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsWindow
{
    Unk* _dropTarget;
    ExternalPaths? _osDrag;

    /// <summary>The registered IDropTarget (null in WM_DROPFILES mode or after destroy); tests call it directly.</summary>
    internal Unk* DropTargetObject => _dropTarget;

    void RegisterDropTarget()
    {
        if (_platform.OleDragDrop)
        {
            var t = DropTarget.Create(this);
            if (Ole.RegisterDragDrop(_hwnd, t) >= 0) { _dropTarget = t; return; }
            Com.Release(t);
        }
        Ole.DragAcceptFiles(_hwnd, 1);
    }

    void RevokeDropTarget()
    {
        if (_dropTarget == null) return;
        Ole.RevokeDragDrop(_hwnd);
        Com.Clear(ref _dropTarget);
    }

    Point ScreenToLogical(int x, int y)
    {
        var p = new POINT { x = x, y = y };
        User32.ScreenToClient(_hwnd, &p);
        return new Point(p.x / ScaleFactor, p.y / ScaleFactor);
    }

    // Every OLE callback also forwards to the shell's IDropTargetHelper (when available) so Explorer's drag image keeps drawing
    // over the window, as upstream does.
    internal uint OsDragEnter(Unk* data, List<string>? paths, int screenX, int screenY)
    {
        uint effect = Ole.DROPEFFECT_NONE;
        if (paths is { Count: > 0 })
        {
            _osDrag = new ExternalPaths(paths);
            Dispatch(new FileDropEvent(FileDropPhase.Entered, ScreenToLogical(screenX, screenY), _osDrag));
            effect = Ole.DROPEFFECT_COPY;
        }
        else _osDrag = null;
        if (_platform.DropTargetHelper is var h && h != null) { var p = new POINT { x = screenX, y = screenY }; Ole.HelperDragEnter(h, _hwnd, data, &p, effect); }
        return effect;
    }

    internal uint OsDragOver(int screenX, int screenY)
    {
        uint effect = Ole.DROPEFFECT_NONE;
        if (_osDrag is not null)
        {
            Dispatch(new FileDropEvent(FileDropPhase.Pending, ScreenToLogical(screenX, screenY)));
            effect = Ole.DROPEFFECT_COPY;
        }
        if (_platform.DropTargetHelper is var h && h != null) { var p = new POINT { x = screenX, y = screenY }; Ole.HelperDragOver(h, &p, effect); }
        return effect;
    }

    internal void OsDragLeave()
    {
        if (_platform.DropTargetHelper is var h && h != null) Ole.HelperDragLeave(h);
        if (_osDrag is null) return;
        _osDrag = null;
        Dispatch(new FileDropEvent(FileDropPhase.Exited, default));
    }

    internal uint OsDrop(Unk* data, int screenX, int screenY)
    {
        uint effect = Ole.DROPEFFECT_NONE;
        if (_osDrag is not null)
        {
            _osDrag = null;
            var r = Dispatch(new FileDropEvent(FileDropPhase.Submit, ScreenToLogical(screenX, screenY)));
            effect = r.Propagate ? Ole.DROPEFFECT_NONE : Ole.DROPEFFECT_COPY;
        }
        if (_platform.DropTargetHelper is var h && h != null) { var p = new POINT { x = screenX, y = screenY }; Ole.HelperDrop(h, data, &p, effect); }
        return effect;
    }

    /// <summary>WM_DROPFILES (DragAcceptFiles mode): the whole drag arrives at once on drop.</summary>
    void HandleDropFiles(nint hdrop)
    {
        try
        {
            var paths = Ole.Paths(hdrop);
            POINT pt;
            Ole.DragQueryPoint(hdrop, &pt); // client coordinates, device px
            var pos = new Point(pt.x / ScaleFactor, pt.y / ScaleFactor);
            if (paths.Count == 0) return;
            Dispatch(new FileDropEvent(FileDropPhase.Entered, pos, new ExternalPaths(paths)));
            Dispatch(new FileDropEvent(FileDropPhase.Pending, pos));
            Dispatch(new FileDropEvent(FileDropPhase.Submit, pos));
        }
        finally { Ole.DragFinish(hdrop); }
    }
}
