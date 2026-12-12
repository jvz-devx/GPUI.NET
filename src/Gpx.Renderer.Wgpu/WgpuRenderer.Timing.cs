using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Renderer.Wgpu;

/// <summary>Timing of one submitted frame. Frame is the GPX_FRAME <c>n</c>; CpuMs runs from the start of Draw to queue submit;
/// GpuMs comes from TIMESTAMP_QUERY pass timestamps (null, with a reason, without them). Uptime values are Stopwatch ns:
/// PresentCallUptimeNs is the hand-off to the compositor (wgpu-native has no presentation-time feedback), not the time the
/// frame appeared on screen; GpuDoneUptimeNs (the timing thread saw the frame finish) is an upper bound.</summary>
internal readonly record struct WgpuFrameTiming(long Frame, double CpuMs, double? GpuMs, string? GpuMsUnavailableReason,
    ulong SubmitUptimeNs, ulong? PresentCallUptimeNs, ulong? GpuDoneUptimeNs, bool Presented)
{
    /// <summary>Part of CpuMs spent in wgpuSurfaceGetCurrentTexture (the surface acquire); null for offscreen frames.</summary>
    public double? AcquireMs { get; init; }
    /// <summary>Time inside wgpuSurfacePresent (not part of CpuMs); null for offscreen frames.</summary>
    public double? PresentMs { get; init; }
    /// <summary>How the frame was drawn (docs/WGPU.md section 5, partial redraw): "partial" (only the damage, over the retained
    /// frame), "retained" (in full into the retained texture, then blitted) or "direct" (in full straight into the target).</summary>
    public string? Redraw { get; init; }

    /// <summary>The <c>GPX_FRAME</c> JSON payload; presented_ns is always null (wgpu-native has no presentation feedback).</summary>
    public string ToTraceJson(ulong intervalNs)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder(256);
        sb.Append("{\"n\":").Append(Frame).Append(",\"uptime_ns\":").Append(SubmitUptimeNs)
          .Append(",\"presented_ns\":null,\"cpu_ms\":").Append(CpuMs.ToString("F4", inv))
          .Append(",\"gpu_ms\":").Append(GpuMs is { } g ? g.ToString("F4", inv) : "null");
        if (GpuMsUnavailableReason is { } r) sb.Append(",\"gpu_ms_reason\":").Append(JsonText.Quote(r));
        if (intervalNs > 0) sb.Append(",\"interval_ns\":").Append(intervalNs);
        if (PresentCallUptimeNs is { } pc) sb.Append(",\"present_call_ns\":").Append(pc);
        if (GpuDoneUptimeNs is { } gd) sb.Append(",\"gpu_done_ns\":").Append(gd);
        if (AcquireMs is { } am) sb.Append(",\"acquire_ms\":").Append(am.ToString("F4", inv));
        if (PresentMs is { } pm) sb.Append(",\"present_ms\":").Append(pm.ToString("F4", inv));
        if (Redraw is { } rd) sb.Append(",\"redraw\":\"").Append(rd).Append('"');
        sb.Append(",\"renderer\":\"wgpu\"}");
        return sb.ToString();
    }
}

// GPU frame timing: each timed frame writes pass begin/end timestamps into a query set slot, which is resolved and copied into a
// small mappable buffer. A background thread blocks in wgpuDevicePoll(wait), maps finished slots in submission order and prints
// GPX_FRAME with gpu_ms. Frames never wait for the GPU unless all slots are in flight.
internal sealed unsafe partial class WgpuRenderer
{
    const int TimingSlots = 8;
    const ulong ResolveStride = 256;                      // QUERY_RESOLVE_BUFFER_ALIGNMENT

    [StructLayout(LayoutKind.Sequential)]
    struct TimingSlot
    {
        public bool MapRequested;  // timing worker owns the slot until the mapped range is released
        public int MapDone;        // written by the map callback
        public uint MapStatus;
        public int Presented;
        public int WorkDone;       // written by the queue work-done callback
        public uint WorkStatus;
        public int PendingCallbacks;
        public int Redraw;         // RedrawName index of the frame
        public ulong WorkDoneNs;
        public double CpuMs, AcquireMs, PresentMs;
        public ulong SubmitNs, PresentNs;
    }

    TimingSlot* _slots;
    nint _querySet, _resolveBuffer;
    readonly nint[] _readBuffers = new nint[TimingSlots];
    long _timingHead, _timingTail;                          // slots [tail, head) are in flight
    readonly object _timingLock = new();
    Thread? _timingThread;
    SemaphoreSlim? _timingSignal;
    volatile bool _timingStop;
    readonly Queue<WgpuFrameTiming> _completedTimings = new();
    ulong _intervalNs;

    internal bool GpuTimingSupported => _querySet != 0;
    internal string? GpuTimingUnavailableReason => _querySet != 0 ? null : _ctx.TimestampsUnavailableReason ?? "timestamp query set could not be created";
    /// <summary>GPU time of the most recently completed frame (ms), null before the first one or without timestamps.</summary>
    internal double? LastGpuMs { get; private set; }
    /// <summary>Frames submitted with timestamp writes whose GPU time is not read back yet.</summary>
    internal int PendingFrameTimings { get { lock (_timingLock) return (int)(_timingHead - _timingTail); } }
    internal ulong DisplayIntervalNs => _intervalNs;

    /// <summary>Moves the frame timings completed since the last call into <paramref name="into"/> (oldest first, at most 256 are kept).</summary>
    internal int DrainFrameTimings(List<WgpuFrameTiming> into)
    {
        lock (_timingLock)
        {
            int n = _completedTimings.Count;
            while (_completedTimings.TryDequeue(out var t)) into.Add(t);
            return n;
        }
    }

    /// <summary>Waits until every submitted frame's GPU time has been read back (tests, benchmarks). False on timeout.</summary>
    internal bool WaitForFrameTimings(TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        lock (_timingLock)
        {
            while (_timingHead != _timingTail)
            {
                var left = timeout - sw.Elapsed;
                if (left <= TimeSpan.Zero) return false;
                Monitor.Wait(_timingLock, left);
            }
        }
        return true;
    }

    void InitTiming()
    {
        if (!OperatingSystem.IsWindows() && !_offscreen) _intervalNs = DisplayInterval.ForMetalLayer(_platformSurface);
        if (!_ctx.TimestampsSupported) return;
        var qd = new WGPUQuerySetDescriptor { Label = WGPUStringView.Null, Type = WGPUQueryType.Timestamp, Count = TimingSlots * 2 };
        _querySet = wgpuDeviceCreateQuerySet(_ctx.Device, &qd);
        if (_querySet == 0) return;
        var rd = new WGPUBufferDescriptor { Label = WGPUStringView.Null, Usage = Usage.BufferQueryResolve | Usage.BufferCopySrc, Size = ResolveStride * TimingSlots };
        _resolveBuffer = wgpuDeviceCreateBuffer(_ctx.Device, &rd);
        for (int i = 0; i < TimingSlots; i++)
        {
            var bd = new WGPUBufferDescriptor { Label = WGPUStringView.Null, Usage = Usage.BufferMapRead | Usage.BufferCopyDst, Size = 16 };
            _readBuffers[i] = wgpuDeviceCreateBuffer(_ctx.Device, &bd);
        }
        StartTimingWorker(TimingLoop);
    }

    internal void StartTimingWorker(ThreadStart run)
    {
        _slots = (TimingSlot*)NativeMemory.AllocZeroed((nuint)(sizeof(TimingSlot) * TimingSlots));
        _timingSignal = new SemaphoreSlim(0);
        var worker = new Thread(run) { IsBackground = true, Name = "gpx-wgpu-timing" };
        worker.Start();
        _timingThread = worker;
    }

    internal bool OwnsTimingSlots => _slots != null;

    /// <summary>Reserves a timing slot for the next frame; -1 without timestamps, or if all slots stay busy for 100 ms.</summary>
    int BeginTiming()
    {
        if (_querySet == 0) return -1;
        lock (_timingLock)
        {
            var sw = Stopwatch.StartNew();
            while (_timingHead - _timingTail >= TimingSlots)
            {
                var left = 100 - sw.ElapsedMilliseconds;
                if (left <= 0) return -1;
                Monitor.Wait(_timingLock, (int)left);
            }
            return (int)(_timingHead % TimingSlots);
        }
    }

    WGPUPassTimestampWrites TimestampWritesFor(int slot) => new()
    {
        QuerySet = _querySet, BeginningOfPassWriteIndex = (uint)(slot * 2), EndOfPassWriteIndex = (uint)(slot * 2 + 1),
    };

    static readonly bool s_lateResolve = Environment.GetEnvironmentVariable("GPX_WGPU_TS_RESOLVE") != "inline";

    internal void MapSlot(int slot, bool lateResolve = false)
    {
        var state = &_slots[slot];
        // A slow poll can exhaust the deadline just as mapping begins. On the next
        // wake, wait for that same callback: a mapped buffer is not a copy target.
        if (state->MapRequested) return;
        state->MapRequested = true;
        if (lateResolve)
        {
            state->WorkDoneNs = ToNs(Stopwatch.GetTimestamp());
            SubmitLateResolve(slot);
        }
        var cb = new WGPUCallbackInfo
        {
            Mode = WGPUCallbackMode.AllowSpontaneous,
            Callback = (delegate* unmanaged[Cdecl]<WGPUMapAsyncStatus, WGPUStringView, void*, void*, void>)&OnTimingMapped,
            Userdata1 = state,
        };
        Interlocked.Increment(ref state->PendingCallbacks);
        _ctx.MapRead(_readBuffers[slot], 16, cb);
    }

    /// <summary>Timing thread, after the frame's GPU work completed: resolve the slot's two timestamps in their own submission.
    /// Resolving in the frame's own command buffer read back 0 for the end-of-pass value on Apple GPUs (M5 Pro, wgpu-native 29);
    /// Dawn documents a write/resolve race on M1-and-later GPUs and also resolves late.</summary>
    void SubmitLateResolve(int slot)
    {
        var enc = wgpuDeviceCreateCommandEncoder(_ctx.Device, null);
        wgpuCommandEncoderResolveQuerySet(enc, _querySet, (uint)(slot * 2), 2, _resolveBuffer, ResolveStride * (ulong)slot);
        wgpuCommandEncoderCopyBufferToBuffer(enc, _resolveBuffer, ResolveStride * (ulong)slot, _readBuffers[slot], 0, 16);
        var cmd = wgpuCommandEncoderFinish(enc, null);
        wgpuQueueSubmit(_ctx.Queue, 1, &cmd);
        wgpuCommandBufferRelease(cmd);
        wgpuCommandEncoderRelease(enc);
    }

    void EncodeTimingResolve(nint encoder, int slot)
    {
        if (slot < 0 || s_lateResolve) return;
        wgpuCommandEncoderResolveQuerySet(encoder, _querySet, (uint)(slot * 2), 2, _resolveBuffer, ResolveStride * (ulong)slot);
        wgpuCommandEncoderCopyBufferToBuffer(encoder, _resolveBuffer, ResolveStride * (ulong)slot, _readBuffers[slot], 0, 16);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnTimingWorkDone(WGPUQueueWorkDoneStatus status, WGPUStringView message, void* ud1, void* ud2)
    {
        var s = (TimingSlot*)ud1;
        s->WorkStatus = (uint)status;
        Volatile.Write(ref s->WorkDone, 1);
        Interlocked.Decrement(ref s->PendingCallbacks);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnTimingMapped(WGPUMapAsyncStatus status, WGPUStringView message, void* ud1, void* ud2)
    {
        var s = (TimingSlot*)ud1;
        s->MapStatus = (uint)status;
        Volatile.Write(ref s->MapDone, 1);
        Interlocked.Decrement(ref s->PendingCallbacks);
    }

    /// <summary>After submit (and present): records the frame. Timed frames map their slot and wake the timing thread;
    /// untimed frames are complete right away (gpu_ms null with the reason).</summary>
    void EndTiming(int slot, double cpuMs, long submitTs, long presentTs, bool presented, double acquireMs = -1, double presentMs = -1)
    {
        ulong submitNs = ToNs(submitTs), presentNs = presentTs == 0 ? 0 : ToNs(presentTs);
        if (slot < 0)
        {
            string reason = _querySet == 0 ? GpuTimingUnavailableReason! : "all timing slots busy (GPU more than 8 frames behind)";
            long n = Interlocked.Increment(ref s_frameCounter);
            var t = new WgpuFrameTiming(n, cpuMs, null, reason, submitNs, presented ? presentNs : null, null, presented)
                { AcquireMs = acquireMs < 0 ? null : acquireMs, PresentMs = presentMs < 0 ? null : presentMs, Redraw = RedrawName(_lastRedraw) };
            Complete(t);
            return;
        }
        var s = &_slots[slot];
        s->MapRequested = false; s->MapDone = 0; s->MapStatus = 0; s->WorkDone = 0; s->WorkStatus = 0; s->WorkDoneNs = 0;
        s->CpuMs = cpuMs; s->AcquireMs = acquireMs; s->PresentMs = presentMs; s->SubmitNs = submitNs; s->PresentNs = presentNs; s->Presented = presented ? 1 : 0;
        s->Redraw = _lastRedraw;
        if (s_lateResolve)
        {
            var wcb = new WGPUCallbackInfo
            {
                Mode = WGPUCallbackMode.AllowSpontaneous,
                Callback = (delegate* unmanaged[Cdecl]<WGPUQueueWorkDoneStatus, WGPUStringView, void*, void*, void>)&OnTimingWorkDone,
                Userdata1 = s,
            };
            Interlocked.Increment(ref s->PendingCallbacks);
            wgpuQueueOnSubmittedWorkDone(_ctx.Queue, wcb);
        }
        else MapSlot(slot);
        lock (_timingLock) _timingHead++;
        _timingSignal!.Release();
    }

    void TimingLoop()
    {
        try
        {
            while (true)
            {
                _timingSignal!.Wait();
                bool stop = _timingStop;
                // Resolve everything in flight (a stop drains too, so no map callback outlives the slot memory).
                while (true)
                {
                    long tail;
                    lock (_timingLock) { if (_timingTail == _timingHead) break; tail = _timingTail; }
                    int slot = (int)(tail % TimingSlots);
                    var s = &_slots[slot];
                    var sw = Stopwatch.StartNew();
                    if (s_lateResolve)
                    {
                        while (Volatile.Read(ref s->WorkDone) == 0 && sw.ElapsedMilliseconds < 5000)
                        {
                            _ctx.PollWait();
                            wgpuInstanceProcessEvents(_ctx.Instance);
                            if (Volatile.Read(ref s->WorkDone) == 0) Thread.Sleep(0);
                        }
                        if (Volatile.Read(ref s->WorkDone) == 0) break;
                        MapSlot(slot, lateResolve: true);
                    }
                    while (Volatile.Read(ref s->MapDone) == 0 && sw.ElapsedMilliseconds < 5000)
                    {
                        _ctx.PollWait();
                        wgpuInstanceProcessEvents(_ctx.Instance);
                        if (Volatile.Read(ref s->MapDone) == 0) Thread.Sleep(0);
                    }
                    // Decide once. A callback arriving after the timeout must not advance
                    // the tail until we have consumed and unmapped its result.
                    if (Volatile.Read(ref s->MapDone) == 0) break;
                    ulong doneNs = s_lateResolve ? s->WorkDoneNs : ToNs(Stopwatch.GetTimestamp());
                    double? gpu = null; string? reason = null;
                    if (s->MapStatus != (uint)WGPUMapAsyncStatus.Success) reason = "timestamp readback " + ((WGPUMapAsyncStatus)s->MapStatus);
                    else
                    {
                        var p = (ulong*)wgpuBufferGetConstMappedRange(_readBuffers[slot], 0, 16);
                        if (p == null) reason = "timestamp readback returned no data";
                        else if (p[1] < p[0] || p[0] == 0) reason = $"invalid timestamps ({p[0]}, {p[1]})";
                        else gpu = (p[1] - p[0]) * _ctx.TimestampPeriodNs / 1e6;
                        wgpuBufferUnmap(_readBuffers[slot]);
                    }
                    long n = Interlocked.Increment(ref s_frameCounter);
                    var t = new WgpuFrameTiming(n, s->CpuMs, gpu, reason, s->SubmitNs, s->Presented != 0 ? s->PresentNs : null, doneNs, s->Presented != 0)
                        { AcquireMs = s->AcquireMs < 0 ? null : s->AcquireMs, PresentMs = s->PresentMs < 0 ? null : s->PresentMs,
                          Redraw = RedrawName(s->Redraw) };
                    Complete(t);
                    lock (_timingLock) { _timingTail++; Monitor.PulseAll(_timingLock); }
                }
                if (stop) return;
            }
        }
        catch (Exception e) { try { Console.Error.WriteLine("[gpx] wgpu timing thread failed: " + e.Message); } catch { } }
    }

    void Complete(in WgpuFrameTiming t)
    {
        lock (_timingLock)
        {
            if (t.GpuMs is { } g) LastGpuMs = g;
            _completedTimings.Enqueue(t);
            while (_completedTimings.Count > 256) _completedTimings.Dequeue();
            Monitor.PulseAll(_timingLock);
        }
        if (s_traceFrames && t.Presented) TraceFrame(t);
    }

    void TraceFrame(in WgpuFrameTiming t)
    {
        Console.Error.WriteLine("GPX_FRAME " + t.ToTraceJson(_intervalNs));
        Console.Error.Flush();
    }

    static ulong ToNs(long timestamp) => Stopwatch.Frequency == 1_000_000_000 ? (ulong)timestamp : (ulong)(timestamp * (1e9 / Stopwatch.Frequency));

    void StopTimingWorker()
    {
        if (_timingThread is { } th)
        {
            _timingStop = true;
            _timingSignal!.Release();
            th.Join();
            _timingThread = null;
        }
    }

    bool TimingCallbacksDrained()
    {
        if (_slots != null)
            for (int i = 0; i < TimingSlots; i++)
                if (Volatile.Read(ref _slots[i].PendingCallbacks) != 0) return false;
        return true;
    }

    void ReleaseTimingResources()
    {
        for (int i = 0; i < TimingSlots; i++)
            if (_readBuffers[i] != 0) { wgpuBufferDestroy(_readBuffers[i]); wgpuBufferRelease(_readBuffers[i]); _readBuffers[i] = 0; }
        if (_resolveBuffer != 0) { wgpuBufferDestroy(_resolveBuffer); wgpuBufferRelease(_resolveBuffer); _resolveBuffer = 0; }
        // Release only: wgpu-native 29's wgpuQuerySetDestroy already removes the query set from wgpu-core's registry, so
        // destroying and then releasing it frees it twice, which aborts when wgpu shuts down.
        if (_querySet != 0) { wgpuQuerySetRelease(_querySet); _querySet = 0; }
        if (_slots != null)
        {
            NativeMemory.Free(_slots);
            _slots = null;
        }
        _timingSignal?.Dispose();
        _timingSignal = null;
    }
}
