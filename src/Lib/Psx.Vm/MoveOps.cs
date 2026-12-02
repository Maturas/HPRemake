using F = Psx.Vm.StratField;

namespace Psx.Vm
{
    /// <summary>
    /// P1.1: the native ground/ceiling probe behind op 0xC0 (EURO1.GAM!0x39934 -> !0x42CC8, world part !0x434D0, object
    /// part !0x43A78), ported literally. It does not move the strat: it finds the floor and ceiling planes around the
    /// strat's position in the map's chunk grid and in the collision models of other strats, and writes the result into
    /// the strat's collision sub-struct (+0xE4): +0 floor y, +4 floor surface, +6 contact bits (1 = on a floor within
    /// the step band, 2 = object floor, 4/8 used by the strats), +0xC/+0xE chunk/face, +0x14/+0x18 world/object floor,
    /// +0x1C/+0x1D their surfaces, +0x20 water level (flag 0x200000), +0x24 slide heading.
    /// Positions are world units; the chunk grid cell is 4096 units (pos &gt;&gt; 12).
    /// </summary>
    public static class MoveOps
    {
        const uint MapHdr = 0x80078AE0, WorldModels = 0x80078AE8, ProbeOffset = 0x8007A4B4, StructBase = 0x8007A4AC;

        public static void Register(StratVm vm)
        {
            vm.Ext[0xC0 - 0x45] = (v, s) =>                                                    // !0x39934 probe ground
            {
                uint f = v.Flags(s);
                v.SetFlags(s, f & 0xFFFBFFFF);
                Probe(v, s);
                v.SetFlags(s, v.Flags(s) | (f & 0x40000));
            };
        }

        /// <summary>
        /// !0x399C4 (op 0x1B6) -> !0x44068: wall collision. Collects every wall plane of the world chunks in the cells
        /// the strat's radius (+0xE4 +0x28) overlaps (!0x443A8 / !0x444E0) and of collision-model strats (!0x44AB8)
        /// that the strat penetrates while moving into them (from the previous position +0x54..), and pushes the strat
        /// out by the average push vector. Sets sub +6 bit 4 (world wall) / 8 (object wall), +0x1E surface, +0x24
        /// push heading; strat-mask hits set flag 0x4000000 and +0xE0 on both sides.
        /// </summary>
        public static void Walls(StratVm v, uint s)
        {
            var r = v.Ram;
            uint e4 = r.U32(s + F.Sub);
            if (e4 == 0) return;
            uint hdr = r.U32(MapHdr), wm = r.U32(WorldModels);
            var W = new int[12]; var O = new int[12];
            W[3] = -1; O[3] = -1;
            if (hdr != 0)
            {
                int rad = r.S32(e4 + 0x28);
                int x0 = r.S32(s + 0x34) - rad >> 12, x1 = r.S32(s + 0x34) + rad >> 12;
                int z0 = r.S32(s + 0x3C) - rad >> 12, z1 = r.S32(s + 0x3C) + rad >> 12;
                if (x0 < 0) x0 = 0;
                if ((uint)x1 > r.U32(hdr + 0x10) - 1) x1 = (int)(r.U32(hdr + 0x10) - 1);
                if (z0 < 0) z0 = 0;
                if ((uint)z1 > r.U32(hdr + 0x14) - 1) z1 = (int)(r.U32(hdr + 0x14) - 1);
                for (int cx = x0; cx <= x1; cx++)
                    for (int cz = z0; cz <= z1; cz++) WallCell(v, s, cx, cz, wm, hdr, W);
            }
            if ((v.Flags(s) & 0x200) == 0) ObjectWalls(v, s, O);
            int n = 0, ax = 0, ay = 0, az = 0;
            ushort fl6 = r.U16(e4 + 6);
            if (W[10] != 0 && W[11] != 0)
            {
                n = W[10]; ax += W[7]; ay += W[8]; az += W[9];
                if (O[10] == 0 || O[11] == 0)
                {
                    r.W8(e4 + 0x1E, r.U8(r.U32((uint)W[0] + 0x64) + (uint)(W[3] * 0x20) + 1));
                    fl6 |= 4;
                }
            }
            if (O[10] != 0 && O[11] != 0)
            {
                ax += O[7]; ay += O[8]; az += O[9];
                uint o = (uint)O[1];
                r.W8(e4 + 0x1E, r.U8(r.U32(r.U32(o + 0xC8) + 0x64) + (uint)(O[3] * 0x20) + 1));
                fl6 |= 8;
                n += O[10];
                if ((r.U32(s + 0x164) & r.U32(o + 0xA4)) != 0) { v.SetFlags(s, v.Flags(s) | 0x4000000); r.W32(s + 0xE0, o); }
                if ((r.U32(o + 0x164) & r.U32(s + 0xA4)) != 0) { v.SetFlags(o, v.Flags(o) | 0x4000000); r.W32(o + 0xE0, s); }
            }
            r.W16(e4 + 6, (short)fl6);
            if (n == 0) { r.W16(e4 + 0x24, unchecked((short)0xFFFF)); r.W8(e4 + 0x1E, 0xE); return; }
            if ((v.Flags(s) & 0x100000) != 0) return;
            r.W16(e4 + 0x24, (short)-ObjOps.Ratan2(v, ax, az));
            r.W32(s + 0x34, r.S32(s + 0x34) + ax / n);
            r.W32(s + 0x3C, r.S32(s + 0x3C) + az / n);
        }

        /// <summary>!0x444E0: wall planes of the chunks listed in grid cell (cx, cz).</summary>
        static void WallCell(StratVm v, uint s, int cx, int cz, uint wm, uint hdr, int[] W)
        {
            var r = v.Ram;
            uint gw = r.U32(hdr + 0x10);
            if (cx < 0 || (uint)cx >= gw || cz < 0 || (uint)cz >= r.U32(hdr + 0x14)) return;
            byte skip = (byte)((v.Flags(s) & 0x8000000) != 0 ? 0x10 : 0x20);
            uint e4 = r.U32(s + F.Sub);
            int rad = r.S32(e4 + 0x28), hoff = r.S16(e4 + 0x26);
            bool steep = (r.U32(s + 0xA0) & 0x100) != 0;
            for (uint node = r.U32(r.U32(hdr + 0x40) + (gw * (uint)cz + (uint)cx) * 4); node != 0; node = r.U32(node + 4))
            {
                int chunk = r.S32(node);
                uint model = wm + (uint)(r.S32(r.U32(hdr + 0x4C) + (uint)(chunk * 4)) * 0x68);
                int nf = r.U16(model + 0x5C) + r.U16(model + 0x5E) + r.U16(model + 0x60);
                if (nf == 0) continue;
                uint cr = r.U32(hdr + 0x3C) + (uint)(chunk * 0x18);
                int cy = r.S32(cr + 0xC);
                int x = r.S32(s + 0x34) - r.S32(cr + 8), y = r.S32(s + 0x38) + hoff - cy, z = r.S32(s + 0x3C) - r.S32(cr + 0x10);
                int py = r.S32(s + 0x58);
                int px = r.S32(s + 0x54) - r.S32(cr + 8), pz = r.S32(s + 0x5C) - r.S32(cr + 0x10);
                int rot = -r.S16(cr + 2);
                if (rot != 0)
                {
                    int sn = v.Sin(rot), cs = v.Sin(rot + 0x400);
                    int t1 = x * sn, t2 = px * sn;
                    x = z * sn + x * cs >> 12; z = z * cs - t1 >> 12;
                    px = pz * sn + px * cs >> 12; pz = pz * cs - t2 >> 12;
                }
                uint faces = r.U32(model + 0x64);
                for (int fi = 0; fi < nf; fi++)
                {
                    uint fp = faces + (uint)(fi * 0x20);
                    if ((r.U8(fp + 1) & skip) != 0) continue;
                    int nx = r.S8(fp + 2) * 0x20, ny = r.S8(fp + 3) * 0x20, nz = r.S8(fp + 4) * 0x20;
                    if (!(steep || ny < 0x801) || (nx == 0 && nz == 0)) continue;
                    if ((x - px) * nx + (y - (py + hoff - cy)) * ny + (z - pz) * nz >= 1) continue;
                    int d = (x * nx + y * ny + z * nz >> 12) - r.S16(fp + 6);
                    if (d < -rad || d >= rad) continue;
                    if (!InsideWall(v, fp, x, y, z, d, rad)) continue;
                    int rr = r.S16(cr + 2);
                    int sn2 = v.Sin(rr), cs2 = v.Sin(rr + 0x400);
                    int pen = rad - d;
                    W[10]++; W[11] += pen;
                    W[7] += (nz * sn2 + nx * cs2 >> 12) * pen >> 12;
                    W[9] += (nz * cs2 - nx * sn2 >> 12) * pen >> 12;
                    if (W[0] == 0 || (r.U8(r.U32((uint)W[0] + 0x64) + (uint)(W[3] * 0x20) + 1) & 0xF) < (r.U8(fp + 1) & 0xF))
                    { W[0] = (int)model; W[2] = (int)node; W[3] = fi; }
                }
            }
        }

        static bool InsideWall(StratVm v, uint fp, int x, int y, int z, int d, int rad)
        {
            var r = v.Ram;
            int n = (r.U8(fp) & 1) != 0 ? 4 : 3;
            for (int i = 0; i < n; i++)
            {
                uint e = fp + 8 + (uint)(i * 6);
                int k = (r.S8(e) * 0x20 * x + r.S8(e + 1) * 0x20 * y + r.S8(e + 2) * 0x20 * z >> 12) - r.S16(e + 4);
                if (k < 0 && (k < -(d * 5 >> 2) || rad * rad - d * d < k * k)) return false;
            }
            return true;
        }

        /// <summary>!0x44AB8: wall planes of collision-model strats near s (in their scaled, rotated space).</summary>
        static void ObjectWalls(StratVm v, uint s, int[] O)
        {
            var r = v.Ram;
            byte skip = (byte)((v.Flags(s) & 0x8000000) != 0 ? 0x10 : 0x20);
            uint e4 = r.U32(s + F.Sub);
            bool steep = (r.U32(s + 0xA0) & 0x100) != 0;
            for (uint o = r.U32(v.ListHead); o != 0; o = r.U32(o + 0xC))
            {
                if (o == s || (r.U32(o + 0xA0) & 0x20) == 0) continue;
                int sc = r.S16(o + 0xD0);
                if (sc == 0 && r.S16(o + 0xD4) == 0) continue;
                int dx = r.S32(s + 0x34) - r.S32(o + 0x34), dz = r.S32(s + 0x3C) - r.S32(o + 0x3C);
                if (!((uint)(dx + 0x1000) < 0x2001 && dz < 0x1001 && -0x1001 < dz)) continue;
                uint model = r.U32(o + 0xC8);
                int nf = r.U16(model + 0x5C) + r.U16(model + 0x5E) + r.U16(model + 0x60);
                if (nf == 0) continue;
                if (sc < r.S16(o + 0xD2)) sc = r.S16(o + 0xD2);
                if (sc < r.S16(o + 0xD4)) sc = r.S16(o + 0xD4);
                if (sc == 0) continue;
                if (sc < 0) sc = -sc;
                int rad = (r.S32(e4 + 0x28) << 12) / sc;
                int hoff = r.S16(e4 + 0x26);
                int pdx = r.S32(s + 0x54) - r.S32(o + 0x34), pdz = r.S32(s + 0x5C) - r.S32(o + 0x3C);
                int rot = (short)-(r.S32(o + 0x28) >> 12);
                int cxl, pxl, czl, pzl;
                if (rot == 0) { pxl = dx * 0x1000; czl = dz * 0x1000; pzl = czl; cxl = pxl; }   // as the native: prev = current when unrotated
                else
                {
                    int sn = v.Sin(rot), cs = v.Sin(rot + 0x400);
                    pxl = pdz * sn + pdx * cs; pzl = pdz * cs - pdx * sn;
                    czl = dz * cs - dx * sn; cxl = dz * sn + dx * cs;
                }
                int sx = r.S16(o + 0xD0), sy = r.S16(o + 0xD2), sz = r.S16(o + 0xD4);
                int x = sx == 0x1000 ? cxl >> 12 : cxl / sx, px = sx == 0x1000 ? pxl >> 12 : pxl / sx;
                int y = 0, py = 0;
                if (sy != 0)
                {
                    y = (r.S32(s + 0x38) + hoff - r.S32(o + 0x38)) * 0x1000 / sy;
                    py = (r.S32(s + 0x58) + hoff - r.S32(o + 0x38)) * 0x1000 / sy;
                }
                int z = sz == 0x1000 ? czl >> 12 : czl / sz, pz = sz == 0x1000 ? pzl >> 12 : pzl / sz;
                uint faces = r.U32(model + 0x64);
                for (int fi = 0; fi < nf; fi++)
                {
                    uint fp = faces + (uint)(fi * 0x20);
                    if ((r.U8(fp + 1) & skip) != 0) continue;
                    int nx = r.S8(fp + 2) * 0x20, ny = r.S8(fp + 3) * 0x20, nz = r.S8(fp + 4) * 0x20;
                    if (!(steep || ny < 0x801) || (nx == 0 && nz == 0)) continue;
                    if ((x - px) * nx + (y - py) * ny + (z - pz) * nz >= 1) continue;
                    int d = (x * nx + y * ny + z * nz >> 12) - r.S16(fp + 6);
                    if (d < -rad || d >= rad) continue;
                    if (!InsideWall(v, fp, x, y, z, d, rad)) continue;
                    int oy = r.S32(o + 0x28) >> 12;
                    int sn2 = v.Sin(oy), cs2 = v.Sin(oy + 0x400);
                    int pen = (rad - d) * sc >> 12;
                    O[1] = (int)o; O[3] = fi; O[11] += pen; O[10]++;
                    O[7] += (nz * sn2 + nx * cs2 >> 12) * pen >> 12;
                    O[9] += (nz * cs2 - nx * sn2 >> 12) * pen >> 12;
                    if ((v.Flags(s) & 0x100000) != 0) return;
                }
            }
        }

        static int Surface(StratVm v, uint model, int face) => v.Ram.U8(v.Ram.U32(model + 0x64) + (uint)(face * 0x20) + 1);

        /// <summary>!0x42CC8.</summary>
        public static void Probe(StratVm v, uint s)
        {
            var r = v.Ram;
            uint e4 = r.U32(s + F.Sub);
            if (e4 == 0) return;
            bool water = (v.Flags(s) & 0x200000) != 0;
            r.W32(ProbeOffset, water ? r.S32(e4 + 0x10) >> 1 : 0x400);
            var a = new int[17]; var b = new int[17];
            a[2] = -0x10000; a[3] = 1000000; a[4] = -1; a[5] = -1; a[8] = 10000000; a[9] = unchecked((int)0xFFF0BDC0); a[10] = -1; a[11] = -1;
            if (water) { a[12] = 0; a[14] = -1; a[15] = 10000000; a[16] = unchecked((int)0xFF676980); }
            b[2] = -0x10000; b[3] = 1000000; b[1] = 0; b[5] = -1; b[8] = 10000000; b[9] = unchecked((int)0xFFF0BDC0); b[7] = 0; b[11] = -1;
            if (water) { b[13] = 0; b[14] = -1; b[15] = 10000000; b[16] = unchecked((int)0xFF676980); }
            uint hdr = r.U32(MapHdr), wm = r.U32(WorldModels);
            if (hdr != 0) World(v, s, wm, hdr, a);
            if ((v.Flags(s) & 0x400) == 0) Objects(v, s, b);
            ushort fl6 = r.U16(e4 + 6);
            uint sbase = r.U32(StructBase);
            if (water)
            {
                fl6 &= 0xFFEF;
                r.W32(e4 + 0x20, 0x3E8000); r.W8(e4 + 5, 0xE);
                if (a[14] != -1 || b[14] != -1)
                {
                    int lvl;
                    if (a[15] < b[15]) { r.W32(e4 + 0x20, a[15]); r.W8(e4 + 5, (byte)Surface(v, (uint)a[12], a[14])); lvl = a[15]; }
                    else { r.W32(e4 + 0x20, b[15]); r.W8(e4 + 5, (byte)Surface(v, r.U32((uint)b[13] + 0xC8), b[14])); lvl = b[15]; }
                    if (lvl <= r.S32(s + 0x38) + r.S32(e4 + 0x10)) fl6 |= 0x10;
                }
            }
            bool objFloor = false, done = false;
            if (a[5] == -1 && b[5] == -1)
            {
                if ((a[11] == -1 && b[11] == -1) || (v.Flags(s) & 0x40000) != 0)
                {
                    if ((r.U32(s + 0xA0) & 0x100) == 0)
                    {
                        if ((v.Flags(s) & 0x40000) == 0) r.W8(e4 + 4, 0xE);
                        else
                        {
                            int h = ObjOps.Ratan2(v, r.S32(s + 0x54) - r.S32(s + 0x34), r.S32(s + 0x5C) - r.S32(s + 0x3C));
                            r.W16(e4 + 0x24, (short)-h);
                            r.W32(s + 0x34, r.U32(s + 0x54));
                            r.W32(s + 0x3C, r.U32(s + 0x5C));
                            fl6 = (ushort)((fl6 & 0xFFFD) | 5);
                        }
                    }
                    done = true;
                }
                else if (a[8] < b[8])
                {
                    r.W32(e4, a[8]); r.W8(e4 + 4, (byte)Surface(v, (uint)a[6], a[11]));
                    fl6 = (ushort)((fl6 | 1) & 0xFFFD);
                    r.W16(e4 + 0xC, (short)a[10]); r.W16(e4 + 0xE, (short)a[11]);
                    done = true;
                }
                else
                {
                    r.W32(e4, b[8]); r.W8(e4 + 4, (byte)Surface(v, r.U32((uint)b[7] + 0xC8), b[11]));
                    r.W16(e4 + 8, (short)((uint)(b[7] - (int)sbase) / StratVm.StructStride)); r.W16(e4 + 10, (short)b[11]);
                    objFloor = true;
                }
            }
            else if (b[2] < a[2] || b[1] == 0)
            {
                r.W32(e4, a[2]); r.W8(e4 + 4, (byte)Surface(v, (uint)a[0], a[5]));
                fl6 = (ushort)((fl6 & 0xFFFD) | 1);
                r.W16(e4 + 0xC, (short)a[4]); r.W16(e4 + 0xE, (short)a[5]);
                done = true;
            }
            else
            {
                r.W32(e4, b[2]); r.W8(e4 + 4, (byte)Surface(v, r.U32((uint)b[1] + 0xC8), b[5]));
                r.W16(e4 + 8, (short)((uint)(b[1] - (int)sbase) / StratVm.StructStride)); r.W16(e4 + 10, (short)b[5]);
                objFloor = true;
            }
            if (objFloor && !done) fl6 = (ushort)((fl6 & 0xFFFE) | 2);
            r.W16(e4 + 6, (short)fl6);
            if (r.U8(e4 + 4) == 0xE) { r.W32(e4, unchecked((int)0xFFFF0000)); r.W16(e4 + 6, (short)(r.U16(e4 + 6) & 0xFFFC)); }
            if (a[5] == -1)
            {
                if (a[11] == -1 || (v.Flags(s) & 0x40000) != 0) { r.W32(e4 + 0x14, unchecked((int)0xFFFF0000)); r.W8(e4 + 0x1C, 0xE); }
                else { r.W32(e4 + 0x14, a[8]); r.W8(e4 + 0x1C, (byte)Surface(v, (uint)a[6], a[11])); }
            }
            else { r.W32(e4 + 0x14, a[2]); r.W8(e4 + 0x1C, (byte)Surface(v, (uint)a[0], a[5])); }
            if (r.U8(e4 + 0x1C) == 0xE) r.W32(e4 + 0x14, unchecked((int)0xFFFF0000));
            if (b[5] == -1)
            {
                if (b[11] == -1 || (v.Flags(s) & 0x40000) != 0) { r.W32(e4 + 0x18, unchecked((int)0xFFFF0000)); r.W8(e4 + 0x1D, 0xE); }
                else { r.W32(e4 + 0x18, b[8]); r.W8(e4 + 0x1D, (byte)Surface(v, r.U32((uint)b[7] + 0xC8), b[11])); }
            }
            else { r.W32(e4 + 0x18, b[2]); r.W8(e4 + 0x1D, (byte)Surface(v, r.U32((uint)b[1] + 0xC8), b[5])); }
            if (r.U8(e4 + 0x1D) == 0xE) r.W32(e4 + 0x18, unchecked((int)0xFFFF0000));
        }

        /// <summary>Edge test shared by both probes: all 3/4 edge planes of the face contain the point.</summary>
        static bool Inside(StratVm v, uint face, int x, int y, int z, int ny)
        {
            var r = v.Ram;
            int n = (r.U8(face) & 1) != 0 ? 4 : 3;
            int lim = -0x40 - (ny * -0x20 + 0x1000 >> 6);
            for (int i = 0; i < n; i++)
            {
                uint e = face + 8 + (uint)(i * 6);
                int d = (r.S8(e) * 0x20 * x + r.S8(e + 1) * 0x20 * y + r.S8(e + 2) * 0x20 * z >> 12) - r.S16(e + 4);
                if (d < lim) return false;
            }
            return true;
        }

        /// <summary>!0x434D0: floor/ceiling planes of the world chunks listed in the strat's grid cell.</summary>
        static void World(StratVm v, uint s, uint wm, uint hdr, int[] R)
        {
            var r = v.Ram;
            int px = r.S32(s + 0x34), pz = r.S32(s + 0x3C);
            uint cx = (uint)(px >> 12), cz = (uint)(pz >> 12);
            uint gw = r.U32(hdr + 0x10), gh = r.U32(hdr + 0x14);
            if (px < 0 || pz < 0 || cx >= gw || cz >= gh) return;
            byte skip = (byte)((v.Flags(s) & 0x8000000) != 0 ? 0x10 : 0x20);
            bool water = (v.Flags(s) & 0x200000) != 0;
            int probe = r.S32(ProbeOffset);
            uint chunkRec = r.U32(hdr + 0x3C), chunkModel = r.U32(hdr + 0x4C);
            for (uint node = r.U32(r.U32(hdr + 0x40) + (gw * cz + cx) * 4); node != 0; node = r.U32(node + 4))
            {
                int chunk = r.S32(node);
                uint model = wm + (uint)(r.S32(chunkModel + (uint)(chunk * 4)) * 0x68);
                int nf = r.U16(model + 0x5C) + r.U16(model + 0x5E) + r.U16(model + 0x60);
                if (nf == 0) continue;
                uint cr = chunkRec + (uint)(chunk * 0x18);
                int y = r.S32(s + 0x38) - r.S32(cr + 0xC) + probe;
                int x = px - r.S32(cr + 8);
                int rot = -r.S16(cr + 2);
                int z = pz - r.S32(cr + 0x10);
                if (rot != 0)
                {
                    int sn = v.Sin(rot), cs = v.Sin(rot + 0x400);
                    int t = x * sn;
                    x = z * sn + x * cs >> 12;
                    z = z * cs - t >> 12;
                }
                uint faces = r.U32(model + 0x64);
                for (int fi = 0; fi < nf; fi++)
                {
                    uint fp = faces + (uint)(fi * 0x20);
                    if ((r.U8(fp + 1) & skip) != 0) continue;
                    int ny = r.S8(fp + 3), nyy = ny * 0x20;
                    if (nyy == 0 || (!water && nyy < 0)) continue;
                    int den = ny * -0x20;
                    int num = r.S16(fp + 6) * 0x1000 - (r.S8(fp + 2) * 0x20 * x + nyy * y + r.S8(fp + 4) * 0x20 * z);
                    int h = num / den;
                    if (h < -0x80)
                    {
                        if ((nyy > 0 && R[9] < h) || R[16] < h)
                        {
                            int yy = y - h;
                            if (!Inside(v, fp, x, yy, z, ny)) continue;
                            int cy = r.S32(cr + 0xC);
                            if (nyy < 1 || h <= R[9]) { R[12] = (int)model; R[14] = fi; R[16] = h; R[15] = yy + cy; }
                            else { R[9] = h; R[6] = (int)model; R[8] = yy + cy; R[11] = fi; R[10] = chunk; }
                        }
                    }
                    else if (h < R[3] && nyy > 0)
                    {
                        if (!Inside(v, fp, x, y - h, z, ny)) continue;
                        R[3] = h; R[0] = (int)model; R[2] = y - h + r.S32(cr + 0xC); R[5] = fi; R[4] = chunk;
                        if ((v.Flags(s) & 0x100000) != 0) return;
                    }
                }
            }
        }

        /// <summary>!0x43A78: the same against strats with a collision model (a0 bit 0x20) within 4096 units (x/z).</summary>
        static void Objects(StratVm v, uint s, int[] R)
        {
            var r = v.Ram;
            byte skip = (byte)((v.Flags(s) & 0x8000000) != 0 ? 0x10 : 0x20);
            bool water = (v.Flags(s) & 0x200000) != 0;
            int probe = r.S32(ProbeOffset);
            for (uint o = r.U32(v.ListHead); o != 0; o = r.U32(o + 0xC))
            {
                if (o == s || (r.U32(o + 0xA0) & 0x20) == 0 || (r.S16(o + 0xD0) == 0 && r.S16(o + 0xD4) == 0)) continue;
                int dx = r.S32(s + 0x34) - r.S32(o + 0x34), dz = r.S32(s + 0x3C) - r.S32(o + 0x3C);
                if (!((uint)(dx + 0x1000) < 0x2001 && dz < 0x1001 && -0x1001 < dz)) continue;
                uint model = r.U32(o + 0xC8);
                int nf = r.U16(model + 0x5C) + r.U16(model + 0x5E) + r.U16(model + 0x60);
                if (nf == 0) continue;
                int rot = -(r.S32(o + 0x28) >> 12);
                int sn = v.Sin(rot), cs = v.Sin((short)rot + 0x400);
                int lx = dz * sn + dx * cs, lz = dz * cs - dx * sn;
                int sy = r.S16(o + 0xD2);
                int y = sy == 0 ? 0 : (r.S32(s + 0x38) - r.S32(o + 0x38)) * 0x1000 / sy;
                y += probe;
                int sx = r.S16(o + 0xD0), sz = r.S16(o + 0xD4);
                int x = sx == 0x1000 ? lx >> 12 : lx / sx;
                int z = sz == 0x1000 ? lz >> 12 : lz / sz;
                uint faces = r.U32(model + 0x64);
                for (int fi = 0; fi < nf; fi++)
                {
                    uint fp = faces + (uint)(fi * 0x20);
                    if ((r.U8(fp + 1) & skip) != 0) continue;
                    int ny = r.S8(fp + 3), nyy = ny * 0x20;
                    if (nyy == 0 || (!water && nyy < 0)) continue;
                    int num = r.S16(fp + 6) * 0x1000 - (r.S8(fp + 2) * 0x20 * x + nyy * y + r.S8(fp + 4) * 0x20 * z);
                    int h = num / (ny * -0x20);
                    int yy = y - h;
                    if (h < -0x80)
                    {
                        int wy = (yy * r.S16(o + 0xD2) >> 12) + r.S32(o + 0x38);
                        if ((nyy > 0 && wy < R[8]) || wy < R[15])
                        {
                            if (!Inside(v, fp, x, yy, z, ny)) continue;
                            if (nyy < 1 || R[8] <= wy) { R[13] = (int)o; R[14] = fi; R[15] = wy; R[16] = h; }
                            else { R[8] = wy; R[9] = h; R[7] = (int)o; R[11] = fi; }
                        }
                    }
                    else if (h < R[3] && nyy > 0)
                    {
                        int wy = (yy * r.S16(o + 0xD2) >> 12) + r.S32(o + 0x38);
                        if (R[2] < wy)
                        {
                            if (!Inside(v, fp, x, yy, z, ny)) continue;
                            R[2] = wy; R[3] = h; R[1] = (int)o; R[5] = fi;
                            if ((v.Flags(s) & 0x100000) != 0) return;
                        }
                    }
                }
            }
        }
    }
}
