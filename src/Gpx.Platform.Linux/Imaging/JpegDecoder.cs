// JPEG decoder for IPlatformBackend.DecodeImage on Linux. Written from ITU-T T.81 (JPEG) and JFIF / Adobe APP14 conventions:
// Huffman-coded baseline and extended sequential (SOF0/SOF1) and progressive (SOF2: DC first/refine, AC first/refine with EOB runs)
// frames, 8-bit precision, any sampling factors, restart intervals, 8/16-bit quantization tables, separable float IDCT, centered
// bilinear chroma upsampling, YCbCr / RGB / CMYK / YCCK colour. Not supported (returns null): arithmetic coding, lossless and
// hierarchical frames, 12-bit precision, DNL-defined heights. Original code.
namespace Gpx.Platform.Linux.Imaging;

/// <summary>Managed JPEG decoder (baseline + progressive Huffman). Thread-safe (no shared state).</summary>
internal static class JpegDecoder
{
    /// <summary>True when data starts with an SOI marker followed by another marker.</summary>
    public static bool IsJpeg(ReadOnlySpan<byte> data) => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    /// <summary>Decodes to straight-alpha RGBA (alpha 255); null when the data is not a JPEG this decoder supports or is damaged.</summary>
    public static RgbaImage? Decode(ReadOnlySpan<byte> data)
    {
        if (!IsJpeg(data)) return null;
        try { return new Reader(data.ToArray()).Run(); }
        catch (InvalidDataException) { return null; }
        catch (IndexOutOfRangeException) { return null; }
        catch (ArgumentException) { return null; }
        catch (OverflowException) { return null; }
    }

    /// <summary>Natural (row-major) coefficient index of the k-th zigzag position.</summary>
    internal static readonly int[] ZigZag = BuildZigZag();

    static int[] BuildZigZag()
    {
        var z = new int[80]; // 64 + padding so a corrupt run past 63 indexes harmlessly
        int i = 0;
        for (int s = 0; s < 15; s++)
        {
            if (s % 2 == 0) for (int r = Math.Min(s, 7); r >= Math.Max(0, s - 7); r--) z[i++] = r * 8 + (s - r);
            else for (int r = Math.Max(0, s - 7); r <= Math.Min(s, 7); r++) z[i++] = r * 8 + (s - r);
        }
        for (; i < z.Length; i++) z[i] = 63;
        return z;
    }

    static readonly float[] IdctTable = BuildIdct();

    static float[] BuildIdct()
    {
        var t = new float[64];
        for (int x = 0; x < 8; x++)
            for (int u = 0; u < 8; u++)
                t[x * 8 + u] = (u == 0 ? 1 / MathF.Sqrt(2) : 1) * MathF.Cos((2 * x + 1) * u * MathF.PI / 16) / 2;
        return t;
    }

    sealed class Huffman
    {
        public readonly int[] MaxCode = new int[18], ValPtr = new int[17], MinCode = new int[17];
        public readonly byte[] Values;
        public readonly byte[] LookLen = new byte[512], LookVal = new byte[512];
        public Huffman(ReadOnlySpan<byte> counts, byte[] values)
        {
            Values = values;
            int code = 0, k = 0;
            for (int l = 1; l <= 16; l++)
            {
                int n = counts[l - 1];
                ValPtr[l] = k; MinCode[l] = code;
                for (int i = 0; i < n; i++, k++, code++)
                {
                    if (l <= 9)
                    {
                        int shift = 9 - l, start = code << shift;
                        for (int j = 0; j < 1 << shift; j++) { LookLen[start + j] = (byte)l; LookVal[start + j] = values[k]; }
                    }
                }
                MaxCode[l] = n > 0 ? code - 1 : -1;
                code <<= 1;
            }
            MaxCode[17] = int.MaxValue;
        }
    }

    sealed class Component
    {
        public int Id, H, V, Tq, Td, Ta;
        public int BlocksW, BlocksH;       // storage (padded to whole MCUs)
        public int CompBlocksW, CompBlocksH; // blocks that cover the component's own extent (non-interleaved scans)
        public short[] Coef = [];
        public int Pred;
    }

    sealed class Reader(byte[] d)
    {
        readonly int[][] _quant = new int[4][];
        readonly Huffman?[] _dc = new Huffman?[4], _ac = new Huffman?[4];
        Component[] _comps = [];
        int _width, _height, _hmax, _vmax, _mcusX, _mcusY, _restart;
        bool _progressive, _frame, _anyScan;
        int _orientation = 1;
        int _adobeTransform = -1;
        int _p = 2;
        // bit reader
        uint _acc; int _n, _realBits; bool _marker;
        int _eobrun;
        int _markerFrom = int.MaxValue, _markerAt; // Restart's last marker search: the first marker at or after _markerFrom

        static InvalidDataException Bad(string why) => new(why);

        public RgbaImage? Run()
        {
            while (true)
            {
                int m = NextMarker();
                if (m < 0) break;
                switch (m)
                {
                    case 0xD8: continue; // SOI
                    case 0xD9: goto done; // EOI
                    case >= 0xD0 and <= 0xD7: continue; // stray RST
                    case 0x01: continue; // TEM
                }
                int len = (d[_p] << 8) | d[_p + 1];
                if (len < 2 || _p + len > d.Length) throw Bad("segment length");
                var seg = d.AsSpan(_p + 2, len - 2);
                int segEnd = _p + len;
                switch (m)
                {
                    case 0xC0: case 0xC1: case 0xC2: ReadFrame(seg, m == 0xC2); _p = segEnd; break;
                    case 0xC3: case >= 0xC5 and <= 0xC7: case >= 0xC9 and <= 0xCB: case >= 0xCD and <= 0xCF:
                        return null; // lossless / hierarchical / arithmetic
                    case 0xC4: ReadHuffman(seg); _p = segEnd; break;
                    case 0xDB: ReadQuant(seg); _p = segEnd; break;
                    case 0xDD: _restart = (seg[0] << 8) | seg[1]; _p = segEnd; break;
                    case 0xE1:
                        if (seg.StartsWith("Exif\0\0"u8)) _orientation = ImageOrientation.Read(seg);
                        _p = segEnd; break;
                    case 0xEE:
                        if (seg.Length >= 12 && seg[..5].SequenceEqual("Adobe"u8)) _adobeTransform = seg[11];
                        _p = segEnd; break;
                    case 0xDA: _p = segEnd; ReadScan(seg); break;
                    default: _p = segEnd; break;
                }
            }
            done:
            if (!_frame || !_anyScan) return null;
            return ImageOrientation.Apply(Output(), _orientation);
        }

        int NextMarker()
        {
            while (_p < d.Length && d[_p] != 0xFF) _p++;
            while (_p < d.Length && d[_p] == 0xFF) _p++;
            if (_p >= d.Length) return -1;
            return d[_p++];
        }

        void ReadFrame(ReadOnlySpan<byte> s, bool progressive)
        {
            if (_frame) throw Bad("second frame");
            if (s[0] != 8) throw Bad("precision " + s[0]);
            _height = (s[1] << 8) | s[2]; _width = (s[3] << 8) | s[4];
            int nf = s[5];
            if (_width <= 0 || _height <= 0 || nf is not (1 or 3 or 4) || !ImageLimits.Fits(_width, _height)) throw Bad("frame");
            _comps = new Component[nf];
            for (int i = 0; i < nf; i++)
            {
                var c = new Component { Id = s[6 + i * 3], H = s[7 + i * 3] >> 4, V = s[7 + i * 3] & 15, Tq = s[8 + i * 3] & 3 };
                if (c.H is < 1 or > 4 || c.V is < 1 or > 4) throw Bad("sampling");
                _comps[i] = c;
            }
            _hmax = _comps.Max(c => c.H); _vmax = _comps.Max(c => c.V);
            _mcusX = (_width + 8 * _hmax - 1) / (8 * _hmax);
            _mcusY = (_height + 8 * _vmax - 1) / (8 * _vmax);
            long coefficientBytes = 0;
            foreach (var c in _comps)
            {
                c.BlocksW = _mcusX * c.H; c.BlocksH = _mcusY * c.V;
                c.CompBlocksW = ((_width * c.H + _hmax - 1) / _hmax + 7) / 8;
                c.CompBlocksH = ((_height * c.V + _vmax - 1) / _vmax + 7) / 8;
                coefficientBytes += (long)c.BlocksW * c.BlocksH * 64 * sizeof(short);
                if (coefficientBytes > ImageLimits.MaxFrameBytes) throw Bad("coefficient storage"); // 6 bytes a pixel at 4:4:4, 3 at 4:2:0
                c.Coef = new short[checked(c.BlocksW * c.BlocksH * 64)];
            }
            _progressive = progressive;
            _frame = true;
        }

        void ReadHuffman(ReadOnlySpan<byte> s)
        {
            int i = 0;
            while (i + 17 <= s.Length)
            {
                int tc = s[i] >> 4, th = s[i] & 15;
                if (th > 3 || tc > 1) throw Bad("huffman id");
                var counts = s.Slice(i + 1, 16);
                int total = 0;
                foreach (var c in counts) total += c;
                if (total > 256 || i + 17 + total > s.Length) throw Bad("huffman size");
                var table = new Huffman(counts, s.Slice(i + 17, total).ToArray());
                if (tc == 0) _dc[th] = table; else _ac[th] = table;
                i += 17 + total;
            }
        }

        void ReadQuant(ReadOnlySpan<byte> s)
        {
            int i = 0;
            while (i < s.Length)
            {
                int pq = s[i] >> 4, tq = s[i] & 3;
                i++;
                var q = new int[64];
                for (int k = 0; k < 64; k++)
                {
                    if (pq == 0) q[k] = s[i++];
                    else { q[k] = (s[i] << 8) | s[i + 1]; i += 2; }
                }
                _quant[tq] = q;
            }
        }

        void ReadScan(ReadOnlySpan<byte> s)
        {
            if (!_frame) throw Bad("scan before frame");
            int ns = s[0];
            if (ns == 0 || ns > _comps.Length) throw Bad("scan components");
            var sc = new Component[ns];
            for (int i = 0; i < ns; i++)
            {
                int id = s[1 + i * 2];
                var c = _comps.FirstOrDefault(c => c.Id == id) ?? throw Bad("scan component");
                c.Td = s[2 + i * 2] >> 4; c.Ta = s[2 + i * 2] & 15;
                if (c.Td > 3 || c.Ta > 3) throw Bad("table id");
                sc[i] = c;
            }
            int o = 1 + ns * 2;
            int ss = s[o], se = s[o + 1], ah = s[o + 2] >> 4, al = s[o + 2] & 15;
            if (!_progressive) { ss = 0; se = 63; ah = al = 0; }
            if (ss > 63 || se > 63 || ss > se) throw Bad("spectral range");
            foreach (var c in sc) c.Pred = 0;
            _eobrun = 0;
            ResetBits();
            _anyScan = true;

            void Block(Component c, int row, int col)
            {
                if (row >= c.BlocksH || col >= c.BlocksW) return;
                var blk = c.Coef.AsSpan((row * c.BlocksW + col) * 64, 64);
                if (!_progressive) DecodeBaseline(c, blk);
                else if (ss == 0) { if (ah == 0) DcFirst(c, blk, al); else DcRefine(blk, al); }
                else if (ah == 0) AcFirst(c, blk, ss, se, al);
                else AcRefine(c, blk, ss, se, al);
            }

            int units = 0;
            if (ns == 1)
            {
                var c = sc[0];
                int total = c.CompBlocksW * c.CompBlocksH;
                for (int i = 0; i < total; i++)
                {
                    Restart(ref units, sc);
                    Block(c, i / c.CompBlocksW, i % c.CompBlocksW);
                    units++;
                }
            }
            else
            {
                for (int my = 0; my < _mcusY; my++)
                    for (int mx = 0; mx < _mcusX; mx++)
                    {
                        Restart(ref units, sc);
                        foreach (var c in sc)
                            for (int v = 0; v < c.V; v++)
                                for (int h = 0; h < c.H; h++)
                                    Block(c, my * c.V + v, mx * c.H + h);
                        units++;
                    }
            }
            // Leave _p at the next marker: if the bit reader stopped on one, _p already points at it; else scan forward.
            if (!_marker)
                while (_p + 1 < d.Length && !(d[_p] == 0xFF && d[_p + 1] != 0 && d[_p + 1] is not (>= 0xD0 and <= 0xD7))) _p++;
        }

        void Restart(ref int units, Component[] sc)
        {
            if (_restart == 0 || units == 0 || units % _restart != 0) return;
            // Expect RSTn: skip to the marker, consume it, reset predictors and the bit buffer. The first marker after _p is also the
            // first after any later position up to it, so a scan missing its RST markers is searched once, not once per interval.
            int save = _p;
            if (_p < _markerFrom || _p > _markerAt)
                for (_markerFrom = _markerAt = _p; _markerAt + 1 < d.Length && !(d[_markerAt] == 0xFF && d[_markerAt + 1] != 0 && d[_markerAt + 1] != 0xFF);)
                    _markerAt++;
            _p = _markerAt;
            if (_p + 1 < d.Length && d[_p + 1] is >= 0xD0 and <= 0xD7) _p += 2;
            else _p = save;
            foreach (var c in sc) c.Pred = 0;
            _eobrun = 0;
            ResetBits();
        }

        // ---- bits
        void ResetBits() { _acc = 0; _n = 0; _realBits = 0; _marker = false; }

        void Fill()
        {
            while (_n <= 24)
            {
                int b = 0;
                if (!_marker && _p < d.Length)
                {
                    b = d[_p];
                    if (b == 0xFF)
                    {
                        int b2 = _p + 1 < d.Length ? d[_p + 1] : 0xD9;
                        if (b2 == 0) _p += 2;
                        else { _marker = true; b = 0; }
                    }
                    else _p++;
                    if (!_marker) _realBits += 8;
                }
                _acc |= (uint)b << (24 - _n);
                _n += 8;
            }
        }

        int Bit()
        {
            if (_n < 1) Fill();
            int r = (int)(_acc >> 31);
            Consume(1);
            return r;
        }

        int Receive(int s)
        {
            if ((uint)s > 16) throw Bad("magnitude");
            if (s == 0) return 0;
            if (_n < s) Fill();
            int r = (int)(_acc >> (32 - s));
            Consume(s);
            return r;
        }

        void Consume(int count)
        {
            if (count > _realBits) throw Bad("truncated scan");
            _acc <<= count; _n -= count; _realBits -= count;
        }

        static int Extend(int v, int s) => s == 0 ? 0 : v < (1 << (s - 1)) ? v - (1 << s) + 1 : v;

        int Decode(Huffman? h)
        {
            if (h is null) throw Bad("missing huffman table");
            if (_n < 16) Fill();
            int look = (int)(_acc >> 23);
            int len = h.LookLen[look];
            if (len != 0) { Consume(len); return h.LookVal[look]; }
            int code = (int)(_acc >> 23); // 9 bits
            Consume(9);
            int l = 9;
            while (code > h.MaxCode[l])
            {
                code = (code << 1) | Bit();
                if (++l > 16) throw Bad("bad huffman code");
            }
            return h.Values[h.ValPtr[l] + code - h.MinCode[l]];
        }

        // ---- block decoders
        void DecodeBaseline(Component c, Span<short> blk)
        {
            int t = Decode(_dc[c.Td]);
            c.Pred += t == 0 ? 0 : Extend(Receive(t), t);
            blk[0] = (short)c.Pred;
            var ac = _ac[c.Ta];
            for (int k = 1; k < 64;)
            {
                int rs = Decode(ac), r = rs >> 4, s = rs & 15;
                if (s == 0) { if (r == 15) { k += 16; continue; } break; }
                k += r;
                if (k > 63) break;
                blk[ZigZag[k]] = (short)Extend(Receive(s), s);
                k++;
            }
        }

        void DcFirst(Component c, Span<short> blk, int al)
        {
            int t = Decode(_dc[c.Td]);
            c.Pred += t == 0 ? 0 : Extend(Receive(t), t);
            blk[0] = (short)(c.Pred * (1 << al));
        }

        void DcRefine(Span<short> blk, int al)
        {
            if (Bit() != 0) blk[0] |= (short)(1 << al);
        }

        void AcFirst(Component c, Span<short> blk, int ss, int se, int al)
        {
            if (_eobrun > 0) { _eobrun--; return; }
            var ac = _ac[c.Ta];
            for (int k = ss; k <= se; k++)
            {
                int rs = Decode(ac), r = rs >> 4, s = rs & 15;
                if (s != 0)
                {
                    k += r;
                    if (k > 63) break;
                    blk[ZigZag[k]] = (short)(Extend(Receive(s), s) * (1 << al));
                }
                else if (r == 15) k += 15;
                else
                {
                    _eobrun = (1 << r) - 1;
                    if (r > 0) _eobrun += Receive(r);
                    break;
                }
            }
        }

        void AcRefine(Component c, Span<short> blk, int ss, int se, int al)
        {
            int p1 = 1 << al, m1 = -1 << al;
            int k = ss;
            var ac = _ac[c.Ta];
            if (_eobrun == 0)
            {
                for (; k <= se; k++)
                {
                    int rs = Decode(ac), r = rs >> 4, s = rs & 15;
                    if (s != 0) s = Bit() != 0 ? p1 : m1;
                    else if (r != 15)
                    {
                        _eobrun = 1 << r;
                        if (r > 0) _eobrun += Receive(r);
                        break;
                    }
                    while (k <= se)
                    {
                        int z = ZigZag[k];
                        if (blk[z] != 0) Refine(ref blk[z]);
                        else if (--r < 0) break;
                        k++;
                    }
                    if (s != 0 && k <= se) blk[ZigZag[k]] = (short)s;
                }
            }
            if (_eobrun > 0)
            {
                for (; k <= se; k++)
                {
                    int z = ZigZag[k];
                    if (blk[z] != 0) Refine(ref blk[z]);
                }
                _eobrun--;
            }

            void Refine(ref short coef)
            {
                if (Bit() != 0 && (coef & p1) == 0) coef = (short)(coef >= 0 ? coef + p1 : coef + m1);
            }
        }

        // ---- output
        RgbaImage Output()
        {
            var planes = new byte[_comps.Length][];
            for (int ci = 0; ci < _comps.Length; ci++) planes[ci] = Idct(_comps[ci]);
            var px = new byte[checked(_width * _height * 4)];
            int n = _comps.Length;
            var row = new float[n];
            bool rgb = n == 3 && (_adobeTransform == 0 || (_adobeTransform < 0 && _comps[0].Id == 'R' && _comps[1].Id == 'G' && _comps[2].Id == 'B'));
            for (int y = 0; y < _height; y++)
                for (int x = 0; x < _width; x++)
                {
                    for (int ci = 0; ci < n; ci++) row[ci] = SampleAt(_comps[ci], planes[ci], x, y);
                    int o = (y * _width + x) * 4;
                    float r, g, b;
                    if (n == 1) r = g = b = row[0];
                    else if (n == 3 && rgb) { r = row[0]; g = row[1]; b = row[2]; }
                    else if (n == 3) Ycc(row[0], row[1], row[2], out r, out g, out b);
                    else
                    {
                        float cc = row[0], mm = row[1], yy = row[2], k = row[3];
                        if (_adobeTransform == 2) { Ycc(row[0], row[1], row[2], out var rr, out var gg, out var bb); cc = 255 - Clamp(rr); mm = 255 - Clamp(gg); yy = 255 - Clamp(bb); }
                        r = cc * k / 255; g = mm * k / 255; b = yy * k / 255;
                    }
                    px[o] = (byte)Clamp(r); px[o + 1] = (byte)Clamp(g); px[o + 2] = (byte)Clamp(b); px[o + 3] = 255;
                }
            return new RgbaImage(_width, _height, px);
        }

        static void Ycc(float y, float cb, float cr, out float r, out float g, out float b)
        {
            r = y + 1.402f * (cr - 128);
            g = y - 0.344136f * (cb - 128) - 0.714136f * (cr - 128);
            b = y + 1.772f * (cb - 128);
        }

        static float Clamp(float v) => MathF.Round(Math.Clamp(v, 0, 255));

        float SampleAt(Component c, byte[] plane, int x, int y)
        {
            int pw = c.BlocksW * 8, ph = c.BlocksH * 8;
            if (c.H == _hmax && c.V == _vmax) return plane[y * pw + x];
            // Centered bilinear upsampling (component sample i sits at (i + 0.5) * hmax / H image pixels).
            int cw = Math.Max(1, (_width * c.H + _hmax - 1) / _hmax), ch = Math.Max(1, (_height * c.V + _vmax - 1) / _vmax);
            float fx = (x + 0.5f) * c.H / _hmax - 0.5f, fy = (y + 0.5f) * c.V / _vmax - 0.5f;
            int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
            float tx = fx - x0, ty = fy - y0;
            int xa = Math.Clamp(x0, 0, cw - 1), xb = Math.Clamp(x0 + 1, 0, cw - 1);
            int ya = Math.Clamp(y0, 0, ch - 1), yb = Math.Clamp(y0 + 1, 0, ch - 1);
            xa = Math.Min(xa, pw - 1); xb = Math.Min(xb, pw - 1); ya = Math.Min(ya, ph - 1); yb = Math.Min(yb, ph - 1);
            float top = plane[ya * pw + xa] * (1 - tx) + plane[ya * pw + xb] * tx;
            float bot = plane[yb * pw + xa] * (1 - tx) + plane[yb * pw + xb] * tx;
            return top * (1 - ty) + bot * ty;
        }

        byte[] Idct(Component c)
        {
            var q = _quant[c.Tq] ?? throw Bad("missing quantization table");
            var qn = new int[64];
            for (int k = 0; k < 64; k++) qn[ZigZag[k]] = q[k];
            int pw = c.BlocksW * 8;
            var plane = new byte[checked(pw * c.BlocksH * 8)];
            Span<float> f = stackalloc float[64];
            Span<float> tmp = stackalloc float[64];
            var t = IdctTable;
            for (int by = 0; by < c.BlocksH; by++)
                for (int bx = 0; bx < c.BlocksW; bx++)
                {
                    var blk = c.Coef.AsSpan((by * c.BlocksW + bx) * 64, 64);
                    bool acZero = true;
                    for (int i = 1; i < 64; i++) if (blk[i] != 0) { acZero = false; break; }
                    int baseO = by * 8 * pw + bx * 8;
                    if (acZero)
                    {
                        byte v = (byte)Clamp(blk[0] * qn[0] / 8f + 128);
                        for (int yy = 0; yy < 8; yy++) plane.AsSpan(baseO + yy * pw, 8).Fill(v);
                        continue;
                    }
                    for (int i = 0; i < 64; i++) f[i] = blk[i] * qn[i];
                    // rows: tmp[v][x] = sum_u T[x,u] F[v][u]
                    for (int v = 0; v < 8; v++)
                        for (int x = 0; x < 8; x++)
                        {
                            float s = 0;
                            for (int u = 0; u < 8; u++) s += t[x * 8 + u] * f[v * 8 + u];
                            tmp[v * 8 + x] = s;
                        }
                    // columns: out[y][x] = sum_v T[y,v] tmp[v][x]
                    for (int y = 0; y < 8; y++)
                        for (int x = 0; x < 8; x++)
                        {
                            float s = 0;
                            for (int v = 0; v < 8; v++) s += t[y * 8 + v] * tmp[v * 8 + x];
                            plane[baseO + y * pw + x] = (byte)Clamp(s + 128);
                        }
                }
            return plane;
        }
    }
}
