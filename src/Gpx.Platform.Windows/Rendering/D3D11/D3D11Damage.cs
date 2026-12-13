using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>
/// Tracks per-kind primitive diffs and dirty rectangles between consecutive frames, mirroring WgpuRenderer.Damage.
/// Pure logic (portable tests run it on every OS); the renderer supplies GPU range uploads via callback.
/// </summary>
internal sealed class D3D11DamageTracker
{
    internal const float PartialAreaLimit = 0.6f;
    const int KindCount = (int)PrimitiveKind.InsetShadow + 1;

    readonly byte[][] _previous = NewPrevious();
    readonly int[] _previousBytes = NewPreviousBytes();
    IntSize _size;
    IntSize _diffSize;
    Rgba _clear;
    bool _diffSpecial;
    bool _damageFull = true;
    float _damageLeft, _damageTop, _damageRight, _damageBottom;

    long _moveDelta;
    bool _moveMixed, _anyKept;
    uint _maxKept, _minMoved;

    static byte[][] NewPrevious()
    {
        var a = new byte[KindCount][];
        for (int i = 0; i < a.Length; i++) a[i] = [];
        return a;
    }

    static int[] NewPreviousBytes()
    {
        var a = new int[KindCount];
        Array.Fill(a, -1);
        return a;
    }

    internal void Reset()
    {
        Array.Fill(_previousBytes, -1);
        _damageFull = true;
        _diffSize = default;
        _diffSpecial = false;
    }

    internal void Begin(IntSize size, Rgba clear, bool hasPreviousFrame, bool hasPathsOrSurfaces)
    {
        _size = size;
        _damageFull = !hasPreviousFrame || size != _diffSize || !_clear.Equals(clear) || hasPathsOrSurfaces || _diffSpecial;
        _diffSize = size;
        _clear = clear;
        _diffSpecial = hasPathsOrSurfaces;
        _damageLeft = _damageTop = float.MaxValue;
        _damageRight = _damageBottom = float.MinValue;
        _moveDelta = 0;
        _moveMixed = _anyKept = false;
        _maxKept = 0;
        _minMoved = uint.MaxValue;
    }

    internal interface IRangeWriter
    {
        void Write(ReadOnlySpan<byte> bytes, int offset, int count);
    }

    internal unsafe int DiffKind<T, TWriter>(PrimitiveKind kind, ReadOnlySpan<T> items, bool rewrite, ref TWriter writer)
        where T : unmanaged
        where TWriter : struct, IRangeWriter
    {
        int k = (int)kind;
        var bytes = MemoryMarshal.AsBytes(items);
        ref var previous = ref _previous[k];
        int previousBytes = _previousBytes[k];
        if (previousBytes < 0)
        {
            _damageFull = true;
            int uploaded = 0;
            if (items.Length > 0) { writer.Write(bytes, 0, bytes.Length); uploaded = bytes.Length; }
            Keep(ref previous, bytes);
            _previousBytes[k] = bytes.Length;
            return uploaded;
        }
        int size = sizeof(T);
        var prev = previous.AsSpan(0, previousBytes);
        if (bytes.Length == previousBytes && !rewrite && bytes.SequenceEqual(prev))
        {
            if (items.Length > 0) NoteKept(OrderAt(bytes, items.Length - 1, size));
            return 0;
        }
        int oldCount = previousBytes / size, count = items.Length, common = Math.Min(oldCount, count);
        int prefix = Math.Min(bytes.CommonPrefixLength(prev) / size, common);
        int suffix = 0;
        long delta = 0;
        if (prefix < common)
        {
            delta = (long)OrderAt(bytes, count - 1, size) - OrderAt(prev, oldCount - 1, size);
            while (suffix < common - prefix && EqualButOrder(bytes, count - 1 - suffix, prev, oldCount - 1 - suffix, size)
                   && (long)OrderAt(bytes, count - 1 - suffix, size) - OrderAt(prev, oldCount - 1 - suffix, size) == delta)
                suffix++;
        }
        if (suffix == 0) delta = 0;
        int oldEnd = oldCount - suffix, end = count - suffix;
        var old = MemoryMarshal.Cast<byte, T>(prev);
        int runStart = -1, runEnd = -1, uploadedBytes = 0;
        if (count == oldCount)
        {
            for (int i = prefix; i < end; i++)
            {
                if (bytes.Slice(i * size, size).SequenceEqual(prev.Slice(i * size, size))) { NoteKept(OrderAt(bytes, i, size)); continue; }
                if (!_damageFull)
                {
                    AddDamage(DamageRect(in old[i]));
                    AddDamage(DamageRect(in items[i]));
                }
                if (runStart >= 0 && i - runEnd <= 8) { runEnd = i + 1; continue; }
                if (runStart >= 0)
                {
                    int off = runStart * size, len = (runEnd - runStart) * size;
                    if (!rewrite) { writer.Write(bytes, off, len); uploadedBytes += len; }
                    bytes.Slice(off, len).CopyTo(previous.AsSpan(off, len));
                }
                runStart = i; runEnd = i + 1;
            }
        }
        else if (!_damageFull)
        {
            for (int i = prefix; i < oldEnd; i++) AddDamage(DamageRect(in old[i]));
            for (int i = prefix; i < end; i++) AddDamage(DamageRect(in items[i]));
        }
        if (prefix > 0) NoteKept(OrderAt(bytes, prefix - 1, size));
        if (suffix > 0)
        {
            if (delta == 0) NoteKept(OrderAt(bytes, count - 1, size));
            else NoteMoved(delta, Math.Min(OrderAt(bytes, end, size), OrderAt(prev, oldEnd, size)));
        }
        if (rewrite)
        {
            if (bytes.Length > 0) { writer.Write(bytes, 0, bytes.Length); uploadedBytes = bytes.Length; }
            Keep(ref previous, bytes);
        }
        else if (count != oldCount || delta != 0)
        {
            if (count > prefix)
            {
                int off = prefix * size, len = (count - prefix) * size;
                writer.Write(bytes, off, len);
                uploadedBytes += len;
            }
            KeepFrom(ref previous, bytes, prefix * size);
        }
        else if (runStart >= 0)
        {
            int off = runStart * size, len = (runEnd - runStart) * size;
            writer.Write(bytes, off, len);
            uploadedBytes += len;
            bytes.Slice(off, len).CopyTo(previous.AsSpan(off, len));
        }
        _previousBytes[k] = bytes.Length;
        return uploadedBytes;
    }

    internal int DiffKind<T>(PrimitiveKind kind, ReadOnlySpan<T> items, bool rewrite, Action<ReadOnlySpan<byte>, int, int> writeRange)
        where T : unmanaged
    {
        var w = new ActionWriter(writeRange);
        return DiffKind(kind, items, rewrite, ref w);
    }

    readonly struct ActionWriter(Action<ReadOnlySpan<byte>, int, int> fn) : IRangeWriter
    {
        public void Write(ReadOnlySpan<byte> bytes, int offset, int count) => fn(bytes, offset, count);
    }

    internal void Finish()
    {
        if (_moveDelta == 0) return;
        if (_moveMixed || (Math.Abs(_moveDelta) > 1 && _anyKept && _maxKept >= _minMoved)) _damageFull = true;
    }

    internal IntBounds? Scissor()
    {
        if (_damageFull) return null;
        if (_damageRight < _damageLeft) return new IntBounds(0, 0, 0, 0);
        int left = (int)Math.Max(0, MathF.Floor(_damageLeft) - 1), top = (int)Math.Max(0, MathF.Floor(_damageTop) - 1);
        int right = (int)Math.Min(_size.Width, MathF.Ceiling(_damageRight) + 1), bottom = (int)Math.Min(_size.Height, MathF.Ceiling(_damageBottom) + 1);
        if (right <= left || bottom <= top) return new IntBounds(0, 0, 0, 0);
        long area = (long)(right - left) * (bottom - top);
        if (area > PartialAreaLimit * _size.Width * _size.Height) return null;
        return new IntBounds(left, top, right - left, bottom - top);
    }

    internal static bool BatchOverlaps<T>(ReadOnlySpan<T> items, int start, int count, IntBounds scissor) where T : unmanaged
    {
        float sl = scissor.X, st = scissor.Y, sr = scissor.X + scissor.Width, sb = scissor.Y + scissor.Height;
        int end = start + count;
        for (int i = start; i < end; i++)
        {
            var r = DamageRect(in items[i]);
            if (!(float.IsFinite(r.Left) && float.IsFinite(r.Top) && float.IsFinite(r.Right) && float.IsFinite(r.Bottom)))
                return true;
            if (r.Size.Width <= 0 || r.Size.Height <= 0) continue;
            if (r.Left < sr && r.Right > sl && r.Top < sb && r.Bottom > st) return true;
        }
        return false;
    }

    static uint OrderAt(ReadOnlySpan<byte> bytes, int index, int size) => MemoryMarshal.Read<uint>(bytes.Slice(index * size, 4));

    static bool EqualButOrder(ReadOnlySpan<byte> a, int i, ReadOnlySpan<byte> b, int j, int size) =>
        a.Slice(i * size + 4, size - 4).SequenceEqual(b.Slice(j * size + 4, size - 4));

    void NoteKept(uint order)
    {
        _anyKept = true;
        if (order > _maxKept) _maxKept = order;
    }

    void NoteMoved(long delta, uint minOrder)
    {
        if (_moveDelta != 0 && _moveDelta != delta) _moveMixed = true;
        _moveDelta = delta;
        if (minOrder < _minMoved) _minMoved = minOrder;
    }

    static void Keep(ref byte[] previous, ReadOnlySpan<byte> bytes)
    {
        if (previous.Length < bytes.Length) previous = new byte[Math.Max(bytes.Length, previous.Length * 2)];
        bytes.CopyTo(previous);
    }

    static void KeepFrom(ref byte[] previous, ReadOnlySpan<byte> bytes, int offset)
    {
        if (previous.Length < bytes.Length)
        {
            var next = new byte[Math.Max(bytes.Length, previous.Length * 2)];
            bytes.CopyTo(next);
            previous = next;
            return;
        }
        if (offset < bytes.Length) bytes[offset..].CopyTo(previous.AsSpan(offset));
    }

    void AddDamage(Bounds r)
    {
        if (!(float.IsFinite(r.Left) && float.IsFinite(r.Top) && float.IsFinite(r.Right) && float.IsFinite(r.Bottom)))
        {
            _damageFull = true;
            return;
        }
        if (r.Size.Width <= 0 || r.Size.Height <= 0) return;
        _damageLeft = Math.Min(_damageLeft, r.Left);
        _damageTop = Math.Min(_damageTop, r.Top);
        _damageRight = Math.Max(_damageRight, r.Right);
        _damageBottom = Math.Max(_damageBottom, r.Bottom);
    }

    internal static Bounds DamageRect<T>(in T item) where T : unmanaged
    {
        if (typeof(T) == typeof(Quad)) { ref readonly var q = ref Unsafe.As<T, Quad>(ref Unsafe.AsRef(in item)); return Clip(q.Bounds, q.ContentMask); }
        if (typeof(T) == typeof(Shadow))
        {
            ref readonly var s = ref Unsafe.As<T, Shadow>(ref Unsafe.AsRef(in item));
            float margin = 3f * MathF.Max(s.BlurRadius * 0.5f, 0f) + 1f;
            var b = s.Bounds;
            return Clip(new Bounds(b.Left - margin, b.Top - margin, b.Size.Width + 2 * margin, b.Size.Height + 2 * margin), s.ContentMask);
        }
        if (typeof(T) == typeof(InsetShadow)) { ref readonly var s = ref Unsafe.As<T, InsetShadow>(ref Unsafe.AsRef(in item)); return Clip(s.Bounds, s.ContentMask); }
        if (typeof(T) == typeof(Underline)) { ref readonly var u = ref Unsafe.As<T, Underline>(ref Unsafe.AsRef(in item)); return Clip(u.Bounds, u.ContentMask); }
        if (typeof(T) == typeof(MonochromeSpriteData)) { ref readonly var m = ref Unsafe.As<T, MonochromeSpriteData>(ref Unsafe.AsRef(in item)); return Clip(m.Bounds, m.ContentMask); }
        if (typeof(T) == typeof(PolychromeSpriteData)) { ref readonly var p = ref Unsafe.As<T, PolychromeSpriteData>(ref Unsafe.AsRef(in item)); return Clip(p.Bounds, p.ContentMask); }
        if (typeof(T) == typeof(SurfaceSprite)) { ref readonly var f = ref Unsafe.As<T, SurfaceSprite>(ref Unsafe.AsRef(in item)); return Clip(f.Bounds, f.ContentMask); }
        return new Bounds(float.NegativeInfinity, float.NegativeInfinity, float.PositiveInfinity, float.PositiveInfinity);
    }

    static Bounds Clip(Bounds b, Bounds mask)
    {
        float left = MathF.Max(b.Left, mask.Left), top = MathF.Max(b.Top, mask.Top);
        float right = MathF.Min(b.Right, mask.Right), bottom = MathF.Min(b.Bottom, mask.Bottom);
        if (float.IsNaN(left) || float.IsNaN(top) || float.IsNaN(right) || float.IsNaN(bottom))
            return new Bounds(float.NaN, float.NaN, float.NaN, float.NaN);
        return right > left && bottom > top ? new Bounds(left, top, right - left, bottom - top) : default;
    }
}
