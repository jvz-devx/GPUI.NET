// The main-thread work queue of the Linux and Windows dispatchers. Work waits in submission order; a drain moves it into the turn
// under the gate once, then the UI thread runs the turn without locking. The platform keeps its wake-up (eventfd, posted message)
// and its drain and shutdown protocol around this queue.
using System.Runtime.CompilerServices;

namespace Gpx;

/// <summary>Waiting work and the running turn of one dispatcher. <paramref name="gate"/> is the dispatcher's lock (its timers' gate);
/// <paramref name="report"/> receives an exception thrown by an item, and the turn goes on with the next one.</summary>
internal sealed class DispatchTurns(Lock gate, Action<Exception> report)
{
    // Work waiting for a turn, in submission order. Guarded by the gate.
    Action?[] _pending = new Action?[16];
    int _pendingCount;
    // The turn being run: Take swaps the waiting work in under the gate once, then the UI thread runs it without locking.
    // The array and _turnEnd change only on the UI thread under the gate; _turnNext only advances, on the UI thread.
    Action?[] _turn = new Action?[16];
    int _turnNext, _turnEnd;
    // Set under the gate by Close; the UI thread reads it between two items of a turn.
    volatile bool _closed;

    /// <summary>Whether work waits for the next turn. Gate held.</summary>
    internal bool HasWaiting => _pendingCount != 0;

    /// <summary>Submitted work that has not started yet: the rest of the turn plus the waiting work. Gate held.</summary>
    internal int Count => _pendingCount + (_turnEnd - _turnNext);

    /// <summary>Queues <paramref name="action"/> behind the waiting work. Gate held, any thread. Inlined into each submission, so the
    /// dispatchers pay no call per item; growing the array is the out-of-line case.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Add(Action action)
    {
        var pending = _pending;
        int count = _pendingCount;
        if ((uint)count < (uint)pending.Length)
        {
            pending[count] = action;
            _pendingCount = count + 1;
        }
        else Grow(action);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void Grow(Action action)
    {
        Array.Resize(ref _pending, _pendingCount * 2);
        _pending[_pendingCount++] = action;
    }

    /// <summary>Moves the waiting work into the turn and returns whether the turn has work to run. Gate held, UI thread. Inlined, so an
    /// idle drain costs two field reads.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Take()
    {
        if (_pendingCount != 0) MoveWaiting();
        return _turnNext != _turnEnd;
    }

    void MoveWaiting()
    {
        if (_turnNext == _turnEnd)
        {
            // Every slot of a finished turn is null again, so the two arrays just trade places.
            (_turn, _pending) = (_pending, _turn);
            _turnNext = 0;
            _turnEnd = _pendingCount;
        }
        else
        {
            // A drain inside a running item (a nested event or message loop): the rest of the outer turn runs first.
            if (_turnEnd + _pendingCount > _turn.Length) Array.Resize(ref _turn, Math.Max(_turn.Length * 2, _turnEnd + _pendingCount));
            Array.Copy(_pending, 0, _turn, _turnEnd, _pendingCount);
            Array.Clear(_pending, 0, _pendingCount);
            _turnEnd += _pendingCount;
        }
        _pendingCount = 0;
    }

    /// <summary>Runs the turn item by item, without the gate, until it ends or <see cref="Close"/> stops it. UI thread.</summary>
    internal void Run()
    {
        while (true)
        {
            if (_closed) { lock (gate) Drop(); return; }
            int next = _turnNext;
            if (next >= _turnEnd) return;
            var turn = _turn;
            var action = turn[next]!;
            turn[next] = null;
            _turnNext = next + 1;
            try { action(); }
            catch (Exception e) { report(e); }
        }
    }

    /// <summary>Forgets the part of the turn that has not run. Gate held, UI thread.</summary>
    internal void Drop()
    {
        Array.Clear(_turn, _turnNext, _turnEnd - _turnNext);
        _turnNext = _turnEnd;
    }

    /// <summary>Drops the waiting work and stops the turn before its next item. On the UI thread (<paramref name="onUiThread"/>) the rest
    /// of a running turn is dropped here; from another thread the UI thread drops it before its next item. Gate held.</summary>
    internal void Close(bool onUiThread)
    {
        Array.Clear(_pending, 0, _pendingCount);
        _pendingCount = 0;
        _closed = true;
        if (onUiThread) Drop();
    }
}
