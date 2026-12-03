using System;

namespace HPRemake.Simulation
{
    /// <summary>
    /// Generic delta coding of opaque snapshot bytes (works for any <see cref="ISimulation"/>): the current snapshot
    /// is XORed with a baseline both sides hold, and the XOR stream is run-length coded as
    /// (zero run, literal run, literal bytes)*. Unchanged state costs ~2 bytes per run. Without a baseline the
    /// baseline is all zeros, so the same decoder handles full snapshots.
    /// Layout: VarU(length of current) then pairs VarU(zeros) VarU(literals) bytes… until length is covered.
    /// </summary>
    public static class SnapshotDelta
    {
        public static byte[] Encode(byte[] baseline, byte[] current)
        {
            var w = new ByteWriter(Math.Max(32, current.Length / 4));
            Encode(baseline, current, w);
            return w.ToArray();
        }

        public static void Encode(byte[] baseline, byte[] current, ByteWriter w)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));
            Encode(baseline, 0, baseline?.Length ?? 0, current, 0, current.Length, w);
        }

        /// <summary>
        /// Encodes the section <paramref name="current"/>[<paramref name="co"/>, +<paramref name="n"/>) against the section
        /// <paramref name="baseline"/>[<paramref name="bo"/>, +<paramref name="bl"/>) (missing baseline bytes are zeros).
        /// PERF (backlog1): the same bytes as before, without the per-byte XOR closure and without copying the sections out
        /// of their snapshots first (a host built ~4 copies of a 250 KB Grandstaircase_hub snapshot per client per frame).
        /// </summary>
        public static void Encode(byte[] baseline, int bo, int bl, byte[] current, int co, int n, ByteWriter w)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));
            if (baseline == null) bl = 0;
            w.VarU((uint)n);
            int i = 0;
            // PERF round 2: unchanged stretches (most of a snapshot) are skipped 8 bytes at a time where both sections
            // have them; the runs found are the same as the byte loop's.
            int words = Math.Min(n, bl) & ~7;
            var cw = words > 0 ? System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(new ReadOnlySpan<byte>(current, co, words)) : default;
            var bw = words > 0 ? System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(new ReadOnlySpan<byte>(baseline, bo, words)) : default;
            while (i < n)
            {
                int z = i;
                while (z < n && Xor(baseline, bo, bl, current, co, z) == 0)
                {
                    z++;
                    if ((z & 7) == 0 && z < words)
                    {
                        int j = z >> 3, jn = words >> 3;
                        while (j < jn && cw[j] == bw[j]) j++;
                        z = j << 3;
                    }
                }
                int zeros = z - i;
                // Literal run: until 3+ zero bytes in a row (shorter zero gaps are cheaper inline).
                int l = z;
                while (l < n)
                {
                    if (Xor(baseline, bo, bl, current, co, l) == 0)
                    {
                        int k = l;
                        while (k < n && k < l + 3 && Xor(baseline, bo, bl, current, co, k) == 0) k++;
                        if (k - l >= 3 || k == n) break;
                        l = k;
                    }
                    else l++;
                }
                int lits = l - z;
                w.VarU((uint)zeros);
                w.VarU((uint)lits);
                for (int k = z; k < l; k++) w.U8(Xor(baseline, bo, bl, current, co, k));
                i = l;
                if (lits == 0) break; // trailing zeros
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        static byte Xor(byte[] b, int bo, int bl, byte[] c, int co, int k) => (byte)(c[co + k] ^ (k < bl ? b[bo + k] : 0));

        public static byte[] Decode(byte[] baseline, byte[] delta) => Decode(baseline, new ByteReader(delta));

        public static byte[] Decode(byte[] baseline, ByteReader r) => Decode(baseline, 0, baseline?.Length ?? 0, r);

        /// <summary>Decodes against the baseline section <paramref name="baseline"/>[<paramref name="bo"/>, +<paramref name="bl"/>).</summary>
        public static byte[] Decode(byte[] baseline, int bo, int bl, ByteReader r)
        {
            int n = (int)r.VarU();
            if (n < 0 || n > 64 << 20) throw new FormatException("snapshot length out of range");
            var cur = new byte[n];
            if (baseline == null) bl = 0;
            if (bl > 0) Buffer.BlockCopy(baseline, bo, cur, 0, Math.Min(bl, n));
            int i = 0;
            while (i < n)
            {
                int zeros = (int)r.VarU();
                int lits = (int)r.VarU();
                i += zeros;
                if (i + lits > n) throw new FormatException("delta overruns the snapshot");
                for (int k = 0; k < lits; k++, i++) cur[i] ^= r.U8();
                if (lits == 0) break;
            }
            return cur;
        }

        /// <summary>PERF round 3: reads past one encoded delta and returns the length of the snapshot it decodes to.</summary>
        public static int Skip(ByteReader r)
        {
            int n = (int)r.VarU();
            if (n < 0 || n > 64 << 20) throw new FormatException("snapshot length out of range");
            int i = 0;
            while (i < n)
            {
                int zeros = (int)r.VarU();
                int lits = (int)r.VarU();
                i += zeros;
                if (i + lits > n) throw new FormatException("delta overruns the snapshot");
                r.Skip(lits);
                i += lits;
                if (lits == 0) break;
            }
            return n;
        }

        /// <summary>
        /// PERF round 3: <see cref="Decode(byte[], int, int, ByteReader)"/> into <paramref name="dst"/>[<paramref name="offset"/>, +n)
        /// instead of a new array (the same bytes); returns n. <paramref name="dst"/> must not be <paramref name="baseline"/>.
        /// </summary>
        public static int DecodeInto(byte[] baseline, int bo, int bl, ByteReader r, byte[] dst, int offset)
        {
            int n = (int)r.VarU();
            if (n < 0 || n > 64 << 20) throw new FormatException("snapshot length out of range");
            if (offset < 0 || offset + n > dst.Length) throw new FormatException("snapshot does not fit its buffer");
            if (baseline == null) bl = 0;
            int copied = Math.Min(Math.Max(bl, 0), n);
            if (copied > 0) Buffer.BlockCopy(baseline, bo, dst, offset, copied);
            if (n > copied) Array.Clear(dst, offset + copied, n - copied);
            int i = 0;
            while (i < n)
            {
                int zeros = (int)r.VarU();
                int lits = (int)r.VarU();
                i += zeros;
                if (i + lits > n) throw new FormatException("delta overruns the snapshot");
                for (int k = 0; k < lits; k++, i++) dst[offset + i] ^= r.U8();
                if (lits == 0) break;
            }
            return n;
        }
    }
}
