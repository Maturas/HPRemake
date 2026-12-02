namespace Psx.Vm
{
    /// <summary>
    /// Animation key lookup of EURO1.GAM (HP1). Key-form anims keep an array of key pointers (anim +0x24, count
    /// +0x20); each key is nseg x 16 bytes (quaternion s16 x4, translation s16 x3, and a u16 at +0xE of the first
    /// segment that holds the key's <b>frame number</b>). Frames between keys interpolate linearly:
    /// !0x538D8 finds the last key at or before the frame and the next one, !0x53750 gives t = (f - f0) / (f1 - f0)
    /// in 20.12, !0x537A0 lerps the translation. Matrix-form anims store a 24-byte record per segment per frame
    /// (anim +0x1C frame pointers).
    /// </summary>
    public static class AnimSampler
    {
        /// <summary>!0x538D8: keys around <paramref name="frame"/>: k0 (at or before), k1 (next, or 0), t (0 when on a key).</summary>
        public static void Keys(StratVm v, uint anim, uint frame, out uint k0, out uint k1, out int t)
        {
            var r = v.Ram;
            int i = r.S32(anim + 0x20);
            k0 = 0; k1 = 0;
            do
            {
                i--;
                k1 = k0;
                k0 = r.U32(r.U32(anim + 0x24) + (uint)(i * 4));
            } while (i > 0 && frame < r.U16(k0 + 0xE));
            if (r.U16(k0 + 0xE) == frame || k1 == 0) t = 0;
            else t = (short)((int)(frame - r.U16(k0 + 0xE)) * 0x1000 / (r.U16(k1 + 0xE) - r.U16(k0 + 0xE)));
        }

        /// <summary>
        /// Translation of segment <paramref name="seg"/> at the strat's current frame (!0x5396C without the blend
        /// states, or the matrix record for matrix-form anims).
        /// </summary>
        public static void SegmentOffset(StratVm v, uint s, int seg, out int x, out int y, out int z)
        {
            var r = v.Ram;
            uint anim = r.U32(s + StratField.Anim);
            uint frame = r.U32(s + StratField.AnimFrame);
            x = y = z = 0;
            if (anim == 0) return;
            if (r.U32(anim + 0x20) == 0 || r.U32(r.U32(anim + 0x1C) + frame * 4) != 0)
            {
                uint m = r.U32(r.U32(anim + 0x1C) + frame * 4) + (uint)(seg * 0x18);
                x = r.S16(m + 0x12); y = r.S16(m + 0x14); z = r.S16(m + 0x16);
                return;
            }
            Keys(v, anim, frame, out uint k0, out uint k1, out int t);
            uint a = k0 + (uint)(seg * 16), b = k1 + (uint)(seg * 16);
            x = r.S16(a + 8); y = r.S16(a + 10); z = r.S16(a + 12);
            if (t == 0) return;
            x += (short)((r.S16(b + 8) - x) * t >> 12);
            y += (short)((r.S16(b + 10) - y) * t >> 12);
            z += (short)((r.S16(b + 12) - z) * t >> 12);
        }

        /// <summary>
        /// Rotation and translation of a segment at the requested frame. The stored keys are (w, x, y, z).
        /// The native conversion (!0x560E8) builds the matrix of the conjugated quaternion, returned here in
        /// (x, y, z, w) order. In-between frames interpolate the keys along the shorter arc (!0x56268).
        /// </summary>
        public static bool SegmentPose(StratVm v, uint anim, uint frame, int seg, out float qx, out float qy, out float qz, out float qw,
            out float tx, out float ty, out float tz)
        {
            var r = v.Ram;
            qx = qy = qz = 0; qw = 1; tx = ty = tz = 0;
            if (anim == 0) return false;
            if (r.U32(anim + 0x20) == 0) return false;
            Keys(v, anim, frame, out uint k0, out uint k1, out int t);
            uint a = k0 + (uint)(seg * 16);
            float aw = r.S16(a), ax = -r.S16(a + 2), ay = -r.S16(a + 4), az = -r.S16(a + 6);
            tx = r.S16(a + 8); ty = r.S16(a + 10); tz = r.S16(a + 12);
            if (t != 0 && k1 != 0)
            {
                uint b = k1 + (uint)(seg * 16);
                float f = t / 4096f;
                float bw = r.S16(b), bx = -r.S16(b + 2), by = -r.S16(b + 4), bz = -r.S16(b + 6);
                if (ax * bx + ay * by + az * bz + aw * bw < 0) { bx = -bx; by = -by; bz = -bz; bw = -bw; }
                ax += (bx - ax) * f; ay += (by - ay) * f; az += (bz - az) * f; aw += (bw - aw) * f;
                tx += (r.S16(b + 8) - tx) * f; ty += (r.S16(b + 10) - ty) * f; tz += (r.S16(b + 12) - tz) * f;
            }
            float n = (float)System.Math.Sqrt(ax * ax + ay * ay + az * az + aw * aw);
            if (n < 1e-6f) return true;
            qx = ax / n; qy = ay / n; qz = az / n; qw = aw / n;
            return true;
        }
    }
}
