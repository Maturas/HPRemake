using System;
using System.Collections.Generic;

namespace Psx.Vm
{
    public sealed partial class StratVm
    {
        readonly List<(uint a, uint b)> _pairs = new List<(uint, uint)>();

        /// <summary>
        /// P1.3 (p1next): the strat-to-strat sphere contacts of the collision pass (!0x35FA8): the candidate pairs
        /// (!0x34EB0) and the per-pair sphere test (!0x45B64 -> !0x457FC). A strat takes part when +0xA0 bit 4 is set and
        /// it has not ended; a pair is kept when one side's hit masks (+0x164 "I report hits by", +0x168 "I push") meet
        /// the other's type mask +0xA4. Each strat has sphere 0 (offset +0x11C/+0x11E/+0x120 through the rotation, radius
        /// +0x122) and +0x116 more on animation segments (records at +0x118: segment byte, radius). The first overlapping
        /// pair of spheres pushes (depth up to 300 into +0x130, direction into +0x132) and reports the hit: +0xE0 = the
        /// other strat, +0x154 = its sphere, +0x9C bit 0x4000000 (which fires the type-4 trigger: pickups, damage).
        /// // Not the original: the pair list is rebuilt every tick (the native rebuilds it only when !0x7BA68 is set by a
        /// // spawn/free/mask change) and the same-zone test of the pair builder (per-cell byte map !0x7B5FC) is taken as
        /// // true; the sphere test itself rejects distant pairs, so the result only differs for strats in different
        /// // rooms closer than 4096 units.
        /// </summary>
        void Contacts()
        {
            var r = Ram;
            uint m = r.U32(0x800789B8);
            _pairs.Clear();
            for (uint s = r.U32(ListHead); s != 0; s = r.U32(s + 0xC))
            {
                SetFlags(s, Flags(s) & 0xBFFFFFFF);
                if (!Candidate(s, m)) continue;
                for (uint o = r.U32(ListHead); o != s; o = r.U32(o + 0xC))
                {
                    if (!Candidate(o, m)) continue;
                    uint sa = r.U32(s + 0xA4), oa = r.U32(o + 0xA4);
                    if ((r.U32(s + 0x164) & oa) == 0 && (r.U32(s + 0x168) & oa) == 0 && (r.U32(o + 0x164) & sa) == 0 && (r.U32(o + 0x168) & sa) == 0) continue;
                    SetFlags(s, Flags(s) | 0x40000000);
                    SetFlags(o, Flags(o) | 0x40000000);
                    _pairs.Add((s, o));
                }
            }
            foreach (var (a, b) in _pairs) PairContact(a, b);
        }

        bool Candidate(uint s, uint m)
        {
            uint a4 = Ram.U32(s + 0xA4), h = Ram.U32(s + 0x164), p = Ram.U32(s + 0x168);
            return ((a4 & m) != a4 || (h & m) != h || (p & m) != p) && (Ram.U32(s + 0xA0) & 4) != 0 && (Flags(s) & 4) == 0;
        }

        static bool Running(StratVm v, uint s) { uint a0 = v.Ram.U32(s + 0xA0); return (a0 & 0x18000) != 0x18000 && (a0 & 0x880) != 0x880 && (v.Flags(s) & 4) == 0; }

        /// <summary>!0x4534C on two points: GTE square of (d &gt;&gt; 6) summed.</summary>
        static int Dist64(int[] a, int[] b)
        {
            int dx = a[0] - b[0] >> 6, dy = a[1] - b[1] >> 6, dz = a[2] - b[2] >> 6;
            return dx * dx + dy * dy + dz * dz;
        }

        /// <summary>!0x45600: sphere k of strat s (world centre, radius).</summary>
        public int[] Sphere(uint s, int k)
        {
            var r = Ram;
            int x, y, z, rad;
            uint anim = r.U32(s + 0x138);
            if (k == 0 || anim == 0)
            {
                x = r.S16(s + 0x11C); y = r.S16(s + 0x11E); z = r.S16(s + 0x120); rad = r.S16(s + 0x122);
            }
            else
            {
                uint rec = r.U32(s + 0x118) + (uint)(k * 4);
                uint table = r.U32(anim + 0x1C);
                uint entry = table == 0 ? 0 : r.U32(table + (uint)(r.S32(s + 0x13C) * 4));
                if (entry == 0)
                    AnimSampler.SegmentOffset(this, s, r.U8(rec - 4), out x, out y, out z);   // !0x5396C
                else
                {
                    uint e = entry + (uint)(k * 0x18);
                    x = r.S16(e + 0x12); y = r.S16(e + 0x14); z = r.S16(e + 0x16);
                }
                rad = r.U16(rec - 2);
            }
            uint mt = s + 0x64;
            int M(int i) => r.S16(mt + (uint)(i * 2));
            return new[]
            {
                (M(0) * x + M(1) * y + M(2) * z >> 12) + r.S32(s + 0x34),
                (M(3) * x + M(4) * y + M(5) * z >> 12) + r.S32(s + 0x38),
                (M(6) * x + M(7) * y + M(8) * z >> 12) + r.S32(s + 0x3C),
                rad,
            };
        }

        /// <summary>!0x4547C: heading from b to a.</summary>
        int Heading(int[] a, int[] b) => ObjOps.Ratan2(this, a[0] - b[0], a[2] - b[2]) & 0xFFF;

        static void Push(StratVm v, uint s, int depth, int heading)
        {
            if (depth > 300) depth = 300;
            if (v.Ram.S16(s + 0x130) < depth) { v.Ram.W16(s + 0x130, (short)depth); v.Ram.W16(s + 0x132, (short)heading); }
        }

        /// <summary>!0x457FC.</summary>
        void PairContact(uint p1, uint p2)
        {
            var r = Ram;
            if (!Running(this, p1) || !Running(this, p2)) return;
            int[] c1 = { r.S32(p1 + 0x34), r.S32(p1 + 0x38), r.S32(p1 + 0x3C) }, c2 = { r.S32(p2 + 0x34), r.S32(p2 + 0x38), r.S32(p2 + 0x3C) };
            if ((uint)Dist64(c1, c2) >= 0x1001) return;
            int n1 = r.U16(p1 + 0x116), n2 = r.U16(p2 + 0x116);
            var a = new int[n1 + 1][];
            for (int k = 0; k <= n1; k++) a[k] = Sphere(p1, k);
            uint a1 = r.U32(p1 + 0xA4), a2 = r.U32(p2 + 0xA4);
            for (int k2 = 0; k2 <= n2; k2++)
            {
                var b = Sphere(p2, k2);
                for (int k1 = n1; k1 >= 0; k1--)
                {
                    int d = Dist64(a[k1], b), rr = a[k1][3] + b[3];
                    if (d >= rr * rr >> 12) continue;
                    bool push1 = (r.U32(p1 + 0x168) & a2) != 0, push2 = (r.U32(p2 + 0x168) & a1) != 0;
                    if (push1 && push2)
                    {
                        int h = Heading(a[k1], b), depth = rr - ObjOps.Sqrt12(d) >> 1;
                        Push(this, p1, depth, h);
                        Push(this, p2, depth, h + 0x800 & 0xFFF);
                    }
                    else if (push2) Push(this, p2, rr - ObjOps.Sqrt12(d), Heading(b, a[k1]));
                    else if (push1) Push(this, p1, rr - ObjOps.Sqrt12(d), Heading(a[k1], b));
                    if ((r.U32(p1 + 0x164) & a2) != 0) { r.W32(p1 + 0xE0, p2); r.W8(p1 + 0x154, (byte)k2); SetFlags(p1, Flags(p1) | 0x4000000); }
                    if ((r.U32(p2 + 0x164) & a1) == 0) return;
                    r.W32(p2 + 0xE0, p1); r.W8(p2 + 0x154, (byte)k1); SetFlags(p2, Flags(p2) | 0x4000000);
                    return;
                }
            }
        }
    }
}
