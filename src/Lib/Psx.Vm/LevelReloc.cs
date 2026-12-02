using Psx.Formats.Wad;

namespace Psx.Vm
{
    /// <summary>
    /// The pointer fix-ups the WAD loader applies to the XSPD chunk after reading it into RAM (EURO1.GAM!0x17754,
    /// 'XSPD' branch, HP1). Strats receive model / anim / map-record addresses through push_dataptr and read these
    /// relocated fields, so the VM's RAM copy is fixed up the same way. Offsets follow <see cref="Xspd"/>'s walk.
    /// Not ported: the waypoint-path linking (flag 0x200000 block) beyond the actor path pointers, the per-chunk
    /// vertex-colour pointer table (flag 0x8000) and the T14 records (flag 0x10000).
    /// </summary>
    public static class LevelReloc
    {
        public const uint EnvironmentRecord = 0x80078AD4;
        public const uint BackdropRed = 0x8007D340, BackdropGreen = 0x8007D348, BackdropBlue = 0x8007C7A8;
        public const uint BackdropYaw = 0x8007D404;
        /// <summary>!0x7B60C: squared distance beyond which world chunks and objects draw their low-detail model.</summary>
        public const uint LodDistSq = 0x8007B60C;

        /// <summary>
        /// P1.3 (p1next): the far-distance model choice of the world draw (!0x1CEA4) and the object draw (!0x1F6AC): beyond
        /// <see cref="LodDistSq"/> (32-bit unsigned squared distance from the eye !0x78994, x/z only for chunks, x/y/z
        /// for objects) a chunk whose world model has a low-detail index (+0x62) draws that model with the colour set of
        /// chunk record +0x14, an object with a low-detail model (+0xCC) draws that one.
        /// </summary>
        public static bool Far(StratVm vm, int dx, int dy, int dz, bool withY)
        {
            uint d = unchecked((uint)(dx * dx) + (uint)(dz * dz) + (withY ? (uint)(dy * dy) : 0u));
            return vm.Ram.U32(LodDistSq) < d;
        }

        public static void Apply(StratVm vm, Xspd x)
        {
            var r = vm.Ram;
            uint A(int wadOff) => vm.AddrOfWadOffset(wadOff);
            // object models: +0x4C verts, +0x50 normals, +0x58 faces, +0x64 extra
            foreach (var m in x.Models)
            {
                uint h = A(m.Header);
                r.W32(h + 0x4C, A(m.Verts)); r.W32(h + 0x50, A(m.Normals)); r.W32(h + 0x58, A(m.Faces)); r.W32(h + 0x64, A(m.Extra));
            }
            // animations: +4 event table, +0xC root-motion table (or 0 when w3 == 1), +0x14 per-frame rotation-stream
            // pointers, +0x1C per-frame matrix pointers, +0x24 key pointers
            foreach (var a in x.Anims)
            {
                uint h = A(a.Header);
                r.W32(h + 4, h + 0x30);
                r.W32(h + 0xC, a.T3 < 0 ? 0 : A(a.T3));
                if (a.W4 != 0) r.W32(h + 0x14, A(a.T5));
                r.W32(h + 0x1C, A(a.T7));
                if (a.NKeys != 0) { r.W32(h + 0x24, A(a.T9)); r.W32(h + 0x2C, 0); r.W32(h + 0x28, 0); }
                for (int k = 0; k < a.NFrames; k++)
                {
                    if (a.W4 != 0) r.W32(A(a.T5) + (uint)(k * 4), A(a.Frames[k].q));
                    r.W32(A(a.T7) + (uint)(k * 4), a.NKeys == 0 ? A(a.Frames[k].m) : 0);
                }
                if (a.NKeys != 0)
                    for (int k = 0; k < a.NKeys; k++) r.W32(A(a.T9) + (uint)(k * 4), A(a.Keys) + (uint)(k * a.NSeg * 16));
            }
            // world models: +0x4C verts, +0x58 faces, +0x64 extra
            foreach (var w in x.WorldModels)
            {
                uint h = A(w.Header);
                r.W32(h + 0x4C, A(w.Verts)); r.W32(h + 0x58, A(w.Faces)); r.W32(h + 0x64, A(w.Extra));
            }
            vm.Ram.W32(0x80078AE8, x.WorldModels.Count > 0 ? A(x.WorldModels[0].Header) : 0);
            r.W32(EnvironmentRecord, 0);
            var mp = x.Map;
            if (mp == null) return;
            uint hdr = A(mp.Hdr);
            uint n3 = r.U32(hdr + 12);
            r.W32(hdr + 10 * 4, A(mp.BlockA));
            uint t10 = hdr + 0x98, t11 = t10 + n3 * 4;
            r.W32(hdr + 0x10 * 4, t10);
            r.W32(hdr + 0x11 * 4, t11);
            for (uint i = 0; i < n3; i++)
            {
                uint p = t10 + i * 4;
                r.W32(p, r.S32(p) == -1 ? 0 : r.U32(p) + t11);
            }
            uint nc = r.U32(hdr);
            for (uint i = 0; i < nc; i++)
            {
                uint p = t11 + i * 8 + 4;
                r.W32(p, r.S32(p) == -1 ? 0 : r.U32(p) + t11);
            }
            r.W32(hdr + 0x12 * 4, A(mp.T12));
            r.W32(hdr + 0xF * 4, A(mp.ChunkRec));
            r.W32(hdr + 0x13 * 4, A(mp.ChunkModel));
            r.W32(hdr + 7 * 4, A(mp.T7));
            for (int i = 0; i < mp.N6; i++)
            {
                uint e = A(mp.T7) + (uint)(i * 0x54);
                if ((r.U16(e + 0x1E) & 8) != 0) r.W32(EnvironmentRecord, e);
                uint en = r.U32(e + 0x24);
                if (en != 0) r.W32(e + 0x24, en + vm.XspdBase);
            }
            uint environment = r.U32(EnvironmentRecord);
            // P1.3 (p1next): !0x42B78 (run by the loader with the record): the low-detail distance !0x7B60C = d * d for
            // d = record +0x50 in 0x1000..0x14000 (32-bit square, as the native multiplies), else 0x9000000 (0x3000²)
            if (environment != 0)
            {
                uint dd = r.U32(environment + 0x50);
                r.W32(LodDistSq, dd - 0x1000u < 0x13001u ? unchecked(dd * dd) : 0x9000000u);
            }
            if (environment != 0 && r.U32(environment + 0x24) != 0)
            {
                // The backdrop draw modulates its texture by three script-writable channels (!0x46810).
                r.W32(BackdropRed, 125 << 12);
                r.W32(BackdropGreen, 125 << 12);
                r.W32(BackdropBlue, 125 << 12);
                r.W32(BackdropYaw, 0);
            }
            uint t9 = A(mp.T9);
            r.W32(hdr + 9 * 4, t9);
            r.W32(hdr + 0xC * 4, A(mp.Actors));
            for (int i = 0; i < mp.NActors; i++)
            {
                uint a = A(mp.Actors) + (uint)(i * 0x40);
                r.W32(a + 0x18, r.U32(a + 0x18) + vm.XspdBase);
                r.W32(a + 0x34, r.S32(a + 0x34) == -1 ? 0 : r.U32(a + 0x34) + t9);
                r.W32(a + 0x20, r.S32(a + 0x20) == -1 ? 0 : r.U32(a + 0x20) + A(mp.BlockA));
            }
            // T9 nodes (9 words): [0] != 0 -> pointer to the next node, [1] = previous node
            uint prev = 0;
            for (int i = 0; i < mp.N8; i++)
            {
                uint e = t9 + (uint)(i * 0x24);
                if (prev != 0) r.W32(e + 4, prev);
                if (r.U32(e) == 0) prev = 0;
                else { r.W32(e, e + 0x24); prev = e; }
            }
            for (int i = 0; i < mp.NActors; i++)
            {
                uint a = A(mp.Actors) + (uint)(i * 0x40);
                uint p = r.U32(a + 0x34);
                if (p == 0) continue;
                int guard = 0;
                while (r.U32(p) != 0 && guard++ < 10000) p = r.U32(p);
                r.W32(a + 0x38, p);
            }
            vm.Ram.W32(0x80078AE0, hdr);     // !0x78AE0 the map header (grid, chunk tables; +8 / +0x34 strat pool sizes)
        }
    }
}
