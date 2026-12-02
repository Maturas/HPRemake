using System;
using System.Collections.Generic;
using Psx.Formats;
using Psx.Formats.Wad;

namespace Psx.Vm
{
    /// <summary>
    /// P1.3: the world visibility of the PS1 engine (HP1 EURO1.GAM; HP2 runs the same code at other addresses, e.g. the
    /// portal walk HP2 !0x5AD24). A level with a 'TROP' chunk (portals) draws its world through zones and portals:
    /// <list type="bullet">
    /// <item>'TROP' (loader !0x17754, relocation !0x5501C): zone records (12 bytes: +0 frame stamp, +1 zone id = the
    /// sound bank, +2 cell count, +3 portal count, +4 u16 first cell in the cell list, +6.. portal indices), portals
    /// (32 bytes: zone A, zone B, end points (x1, z1), (x2, z2) in 128-unit steps) and the cell list (u16 grid cells);
    /// the per-cell zone-id byte grid (!0x17754: every listed cell gets its zone's id);</item>
    /// <item>the view wedge (!0x1A114): the camera frustum's far corners (±25600, ±12000, H·50) projected onto x/z; when
    /// the eye lies inside that projection (looking steeply up or down) the portal walk is off (!0x77AB4 = 1);</item>
    /// <item>the portal walk (!0x555C8 / !0x55100): from the zone under the camera strat (objB, !0x5508C), a breadth-first
    /// walk through portals whose end points fall inside the current wedge and lie in front, narrowing the wedge to each
    /// portal (at most 50 entries);</item>
    /// <item>the world draw (!0x1DF98 → !0x1A7A4): every chunk listed in a visited zone's cells whose bounding corners are
    /// not all outside both wedge lines; without the walk, the grid draw (!0x1AE60) keeps chunks whose cell has the
    /// eye's zone id; cells that drew a chunk are stamped (!0x7D360);</item>
    /// <item>the object draw (!0x1F6AC): an object is drawn only when its cell has the camera strat's zone id and was
    /// stamped by the world draw this frame.</item>
    /// </list>
    /// // Not the original: the per-chunk frustum test of the grid draw (9 projected bounding points) and the far-chunk
    /// LOD model swap (world model +0x62 beyond !0x7B60C) are not applied (the host's depth buffer and full-detail models
    /// are used).
    /// </summary>
    public sealed class PsxPortals
    {
        readonly StratVm _vm;
        Xspd _x;
        int _zones;
        int[] _portalA, _portalB, _px1, _pz1, _px2, _pz2;
        byte[] _zoneId; int[] _zoneCells, _zoneCellStart, _zonePortals; int[][] _zonePortalIdx;
        ushort[] _cellList;
        byte[] _cellZoneId;   // !0x7B5FC
        int _gridW, _gridH, _cells;

        /// <summary>True when the level has portals (TROP) and the visibility applies.</summary>
        public bool Active => _zones > 0;
        /// <summary>Chunks the world draw would draw this frame.</summary>
        public bool[] ChunkVisible = Array.Empty<bool>();
        /// <summary>Cells stamped by the world draw this frame (!0x7D360).</summary>
        public bool[] CellStamped = Array.Empty<bool>();
        /// <summary>Zones reached by the portal walk this frame (diagnostics), or -1 entries unused.</summary>
        public readonly List<int> VisitedZones = new List<int>();
        /// <summary>True when the last frame used the portal walk (false: the grid fallback).</summary>
        public bool UsedPortals { get; private set; }
        /// <summary>Zone id of the camera strat's cell (objects with another id are not drawn).</summary>
        public int CameraZoneId { get; private set; }

        public PsxPortals(StratVm vm) { _vm = vm; }

        /// <summary>Diagnostics: one line per portal test of the walk.</summary>
        public Action<string> Trace;

        public void Load(WadFile w, Xspd x)
        {
            _x = x;
            _zones = 0;
            ChunkVisible = new bool[x.Map?.NChunks ?? 0];
            if (x.Map == null || !w.Has("TROP")) return;
            var c = w["TROP"];
            var d = w.Data;
            int nz = Bin.S32(d, c.Offset), np = Bin.S32(d, c.Offset + 4);
            if (nz <= 0 || nz > 4096 || np < 0 || np > 4096) return;
            int pp = c.Offset + 8, zp = pp + np * 32, cl = zp + nz * 12;
            _portalA = new int[np]; _portalB = new int[np]; _px1 = new int[np]; _pz1 = new int[np]; _px2 = new int[np]; _pz2 = new int[np];
            for (int i = 0; i < np; i++)
            {
                int p = pp + i * 32;
                _portalA[i] = Bin.S32(d, p); _portalB[i] = Bin.S32(d, p + 4);
                _px1[i] = Bin.S32(d, p + 8); _pz1[i] = Bin.S32(d, p + 12); _px2[i] = Bin.S32(d, p + 16); _pz2[i] = Bin.S32(d, p + 20);
            }
            _zoneId = new byte[nz]; _zoneCells = new int[nz]; _zoneCellStart = new int[nz]; _zonePortals = new int[nz]; _zonePortalIdx = new int[nz][];
            int maxCell = 0;
            for (int z = 0; z < nz; z++)
            {
                int p = zp + z * 12;
                _zoneId[z] = d[p + 1]; _zoneCells[z] = d[p + 2]; _zonePortals[z] = d[p + 3]; _zoneCellStart[z] = Bin.U16(d, p + 4);
                _zonePortalIdx[z] = new int[_zonePortals[z]];
                for (int k = 0; k < _zonePortals[z]; k++) _zonePortalIdx[z][k] = d[p + 6 + k];
                maxCell = Math.Max(maxCell, _zoneCellStart[z] + _zoneCells[z]);
            }
            _cellList = new ushort[maxCell];
            for (int i = 0; i < maxCell && cl + i * 2 + 1 < c.Offset + c.Size; i++) _cellList[i] = Bin.U16(d, cl + i * 2);
            var r = _vm.Ram;
            uint hdr = r.U32(0x80078AE0);
            _gridW = r.S32(hdr + 0x10); _gridH = r.S32(hdr + 0x14); _cells = (int)r.U32(hdr + 12);
            if (_gridW <= 0 || _gridH <= 0 || _cells <= 0) return;
            _cellZoneId = new byte[_cells];
            for (int z = 0; z < nz; z++)
                for (int k = 0; k < _zoneCells[z]; k++)
                {
                    int cell = _cellList[_zoneCellStart[z] + k];
                    if (cell < _cells) _cellZoneId[cell] = _zoneId[z];
                }
            CellStamped = new bool[_cells];
            _zones = nz;
        }

        int Cell(int x, int z)
        {
            int cx = x >> 12, cz = z >> 12;   // the native shifts (C division rounding for negatives in !0x1AE60 is ignored: maps are positive)
            return cz * _gridW + cx;
        }

        /// <summary>Zone id byte of the cell under (x, z) (!0x7B5FC), 0 outside the grid.</summary>
        public int ZoneIdAt(int x, int z)
        {
            if (!Active) return 0;
            int c = Cell(x, z);
            return c >= 0 && c < _cells && (x >> 12) < _gridW ? _cellZoneId[c] : 0;
        }

        /// <summary>!0x5508C: the zone record index of the cell under (x, z) (map header +0x48 table; out of range = 0).</summary>
        int ZoneAt(int x, int z)
        {
            var r = _vm.Ram;
            uint hdr = r.U32(0x80078AE0), tbl = r.U32(hdr + 0x48);
            int c = Cell(x, z);
            if (tbl == 0 || c < 0 || c >= _cells) return 0;
            uint z0 = r.U32(tbl + (uint)(c * 4));
            return z0 >= (uint)_zones ? 0 : (int)z0;
        }

        /// <summary>True when the last update found the camera strat outside every zone and showed everything.</summary>
        public bool Bypassed { get; private set; }

        bool InZone(int x, int z)
        {
            var r = _vm.Ram;
            uint hdr = r.U32(0x80078AE0), tbl = r.U32(hdr + 0x48);
            int c = Cell(x, z);
            if (tbl == 0 || c < 0 || c >= _cells || x < 0 || z < 0 || (x >> 12) >= _gridW) return false;
            return r.U32(tbl + (uint)(c * 4)) < (uint)_zones;
        }

        struct Entry { public int Zone; public int A1, B1, C1, A2, B2, C2; }
        readonly List<Entry> _list = new List<Entry>();
        int[] _stamp = Array.Empty<int>();
        int _frame;

        /// <summary>
        /// One frame of the world visibility for the eye (ex, ey, ez) looking with (pitch, yaw) (4096 steps, the
        /// camera strat's rotation as <see cref="PsxPad.CameraView"/>), projection H. Fills <see cref="ChunkVisible"/>
        /// and <see cref="CellStamped"/>. <paramref name="widen"/> scales the frustum's horizontal extent (1 = the
        /// original 4:3 frustum; the modern mode's wider view passes its aspect ratio over 4:3).
        /// </summary>
        public void Update(int ex, int ey, int ez, int pitch, int yaw, int h, float widen = 1f)
        {
            if (!Active) return;
            var r = _vm.Ram;
            Array.Clear(ChunkVisible, 0, ChunkVisible.Length);
            Array.Clear(CellStamped, 0, CellStamped.Length);
            VisitedZones.Clear();
            if (_stamp.Length != _zones) _stamp = new int[_zones];
            _frame++;
            uint cam = _vm.ObjB;
            uint hdr = r.U32(0x80078AE0);
            if (hdr == 0) return;

            // camera axes in PS1 world space (forward as P12Ops.Project / PsxScene.PlaceCamera)
            double th = yaw * Math.PI * 2 / 4096, ph = (short)pitch * Math.PI * 2 / 4096;
            double fx = Math.Sin(th) * Math.Cos(ph), fy = -Math.Sin(ph), fz = Math.Cos(th) * Math.Cos(ph);
            double rx = Math.Cos(th), rz = -Math.Sin(th);                      // right (horizontal)
            // up = right x forward (its sign does not matter: the corners are symmetric)
            double ux = -rz * fy, uz = rx * fy;
            // !0x1A114: far corners at camera-space (±25600, ±12000, H*50), relative to the eye, x/z only
            double depth = h * 50.0, hw = 25600.0 * widen;
            var px = new double[5]; var pz = new double[5];
            int k = 1;
            foreach (var (sx, sy) in new[] { (-hw, 12000.0), (hw, 12000.0), (hw, -12000.0), (-hw, -12000.0) })
            {
                px[k] = rx * sx + ux * sy + fx * depth;
                pz[k] = rz * sx + uz * sy + fz * depth;
                k++;
            }
            // the eye inside the projected quad (all edge turns one way) -> no portal walk (!0x77AB4 = 1)
            int pos = 0, neg = 0;
            for (int i = 1; i <= 4; i++)
            {
                int j = i < 4 ? i + 1 : 1;
                double cr = (px[j] - px[i]) * pz[i] - px[i] * (pz[j] - pz[i]);
                if (cr < 0) neg++; else if (cr > 0) pos++;
            }
            bool walk = neg > 0 && pos > 0;
            UsedPortals = walk && cam != 0;
            int camX = cam != 0 ? r.S32(cam + 0x34) : ex, camZ = cam != 0 ? r.S32(cam + 0x3C) : ez;
            CameraZoneId = ZoneIdAt(camX, camZ);
            // Not the original: a camera strat standing in no zone (the native walk then starts in zone 0, !0x5508C)
            // shows everything. Our camera strat can start outside the rooms (P1.2 open item: the start framing), where the
            // native result would be an empty picture.
            Bypassed = !InZone(camX, camZ);
            if (Bypassed)
            {
                for (int i = 0; i < ChunkVisible.Length; i++) ChunkVisible[i] = true;
                for (int i = 0; i < CellStamped.Length; i++) CellStamped[i] = true;
                return;
            }
            uint t10 = r.U32(hdr + 0x40), mt = r.U32(hdr + 0x4C);
            if (!UsedPortals)
            {
                // !0x1AE60: the chunks listed in each cell whose own cell has the eye's zone id; the listing cell is stamped
                int eyeZone = ZoneIdAt(ex, ez);
                for (int cell = 0; cell < _cells && t10 != 0; cell++)
                    for (uint node = r.U32(t10 + (uint)(cell * 4)), guard = 0; node != 0 && guard < 4096; node = r.U32(node + 4), guard++)
                    {
                        int ci = r.S32(node);
                        if (ci < 0 || ci >= ChunkVisible.Length) continue;
                        int cr0 = _x.Map.ChunkRec + ci * 24;
                        if (ZoneIdAt(Bin.S32(_x.D, cr0 + 8), Bin.S32(_x.D, cr0 + 16)) != eyeZone) continue;
                        ChunkVisible[ci] = true;
                        CellStamped[cell] = true;
                    }
                return;
            }
            // left / right edge directions (!0x1A114): cr(L, p) >= 0 and cr(R, p) <= 0 for every corner
            double lx = px[1], lz = pz[1], qx = px[1], qz = pz[1];
            for (int i = 2; i <= 4; i++)
            {
                if (lx * pz[i] - px[i] * lz < 0) { lx = px[i]; lz = pz[i]; }
                if (qx * pz[i] - px[i] * qz > 0) { qx = px[i]; qz = pz[i]; }
            }
            int dLx = (int)lx, dLz = (int)lz, dRx = (int)qx, dRz = (int)qz;

            // !0x555C8: the start entry, lines through the camera strat (128-unit steps)
            int sx7 = camX >> 7, sz7 = camZ >> 7;
            var e0 = new Entry { Zone = ZoneAt(camX, camZ) };
            e0.A1 = dLz >> 7; e0.B1 = -(dLx >> 7); e0.C1 = -e0.A1 * sx7 - e0.B1 * sz7;
            e0.A2 = -(dRz >> 7); e0.B2 = dRx >> 7; e0.C2 = (dRz >> 7) * sx7 - e0.B2 * sz7;
            // the "in front" line: forward . (p - camera strat) (the native's camera-matrix row, sign as "in front")
            int fA = (int)Math.Round(fx * 512), fB = (int)Math.Round(fz * 512), fC = -fA * sx7 - fB * sz7;
            _list.Clear();
            _list.Add(e0);
            _stamp[e0.Zone] = _frame;
            for (int li = 0; li < _list.Count && li < 50; li++)
            {
                var e = _list[li];
                int z = e.Zone;
                Trace?.Invoke($"zone {z}: id {_zoneId[z]} cells {_zoneCells[z]} portals [{string.Join(",", _zonePortalIdx[z])}] of {_portalA.Length}, zones {_zones}");
                for (int pi = 0; pi < _zonePortals[z]; pi++)
                {
                    int p = _zonePortalIdx[z][pi];
                    if (p >= _portalA.Length) continue;
                    int next = _portalA[p] == z ? _portalB[p] : _portalA[p];
                    if (next < 0 || next >= _zones || _stamp[next] == _frame) continue;
                    int x1 = _px1[p], z1 = _pz1[p], x2 = _px2[p], z2 = _pz2[p];
                    long l11 = (long)e.A1 * x1 + (long)e.B1 * z1 + e.C1, l21 = (long)e.A2 * x1 + (long)e.B2 * z1 + e.C2;
                    long l12 = (long)e.A1 * x2 + (long)e.B1 * z2 + e.C1, l22 = (long)e.A2 * x2 + (long)e.B2 * z2 + e.C2;
                    bool inside = (l11 < 0 && l21 < 0) || (l12 < 0 && l22 < 0) || (l11 < 0 && l22 < 0) || (l12 < 0 && l21 < 0);
                    long f1 = (long)fA * x1 + (long)fB * z1 + fC, f2 = (long)fA * x2 + (long)fB * z2 + fC;
                    Trace?.Invoke($"zone {z} portal {p} -> {next}: ({x1 * 128},{z1 * 128})-({x2 * 128},{z2 * 128}) L1 {l11},{l12} L2 {l21},{l22} F {f1},{f2}");
                    if (!inside) continue;
                    if (!(f1 > 0 || f2 > 0 || (f1 == 0 && f2 == 0))) continue;
                    // narrow the wedge to the portal's end points (!0x55100)
                    int ax = x1 * 0x80 - camX, az = z1 * 0x80 - camZ, bx = x2 * 0x80 - camX, bz = z2 * 0x80 - camZ;
                    if ((long)ax * bz - (long)az * bx < 0) { (ax, bx) = (bx, ax); (az, bz) = (bz, az); }
                    var n = new Entry { Zone = next };
                    n.A1 = az >> 7; n.B1 = -(ax >> 7); n.C1 = -(az >> 7) * sx7 - -(ax >> 7) * sz7;
                    n.A2 = -(bz >> 7); n.B2 = bx >> 7; n.C2 = (bz >> 7) * sx7 - (bx >> 7) * sz7;
                    if ((long)n.A1 * e.B1 - (long)e.A1 * n.B1 > 0) { n.A1 = e.A1; n.B1 = e.B1; n.C1 = e.C1; }
                    if ((long)n.A2 * e.B2 - (long)e.A2 * n.B2 < 0) { n.A2 = e.A2; n.B2 = e.B2; n.C2 = e.C2; }
                    _stamp[next] = _frame;
                    if (_list.Count < 50) _list.Add(n);
                }
            }
            // !0x1A7A4: the chunks of each visited zone's cells, tested at four bounding corners (shifted by half the
            // view row R31/R33 as the native does) against both wedge lines
            int offX = (int)(fx * 4096) >> 1, offZ = (int)(fz * 4096) >> 1;
            foreach (var e in _list)
            {
                VisitedZones.Add(e.Zone);
                for (int k2 = 0; k2 < _zoneCells[e.Zone]; k2++)
                {
                    int cell = _cellList[_zoneCellStart[e.Zone] + k2];
                    if (cell >= _cells || t10 == 0) continue;
                    for (uint node = r.U32(t10 + (uint)(cell * 4)), guard = 0; node != 0 && guard < 4096; node = r.U32(node + 4), guard++)
                    {
                        int ci = r.S32(node);
                        if (ci < 0 || ci >= ChunkVisible.Length) continue;
                        int mi = r.S32(mt + (uint)(ci * 4));
                        if (mi < 0 || mi >= _x.WorldModels.Count) continue;
                        int hdrOff = _x.WorldModels[mi].Header;
                        int cr0 = _x.Map.ChunkRec + ci * 24;
                        int bx0 = Bin.S32(_x.D, cr0 + 8) + offX, bz0 = Bin.S32(_x.D, cr0 + 16) + offZ;
                        bool draw = false;
                        foreach (int co in new[] { 8, 0x10, 0x28, 0x30 })
                        {
                            int cx = bx0 + Bin.S16(_x.D, hdrOff + co) >> 7, cz = bz0 + Bin.S16(_x.D, hdrOff + co + 4) >> 7;
                            if ((long)e.A1 * cx + (long)e.B1 * cz + e.C1 < 1 || (long)e.A2 * cx + (long)e.B2 * cz + e.C2 < 1) { draw = true; break; }
                        }
                        if (!draw) continue;
                        CellStamped[cell] = true;
                        ChunkVisible[ci] = true;
                    }
                }
            }
        }

        /// <summary>!0x1F6AC: an object at (x, z) is drawn when its cell has the camera strat's zone id and was stamped.</summary>
        public bool ObjectVisible(int x, int z)
        {
            if (!Active || Bypassed) return true;
            int c = Cell(x, z);
            if (c < 0 || c >= _cells || (x >> 12) >= _gridW) return false;
            return _cellZoneId[c] == CameraZoneId && CellStamped[c];
        }
    }
}
