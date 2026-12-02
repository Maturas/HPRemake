using System.Collections.Generic;

namespace Psx.Formats.Wad
{
    /// <summary>Object (actor) model: 0x68 header, verts 8 B, normals 8 B, faces 20 B, extra 32 B records.</summary>
    public struct ModelInfo { public int Header, NVerts, NFaces, Verts, Normals, Faces, Extra, NExtra; }

    /// <summary>World model: header in the 0x68 array; body = verts 8 B, faces 12 B, extra 32 B (collision planes).</summary>
    public struct WorldModelInfo { public int Header, NVerts, NFaces, Verts, Faces, Extra, NExtra; }

    public sealed class AnimInfo
    {
        public int Header, N0, NFrames, W3, W4, NSeg, NKeys;
        public int T3 = -1, T5 = -1, T7, T9 = -1, Keys = -1, End;
        /// <summary>Per frame: offset of the compressed rotation stream (or -1), offset of the matrix block (or -1).</summary>
        public List<(int q, int m)> Frames = new List<(int, int)>();
        public bool MatrixForm => NKeys == 0;
    }

    /// <summary>Map part of XSPD (absent in some menu stubs). Offsets are absolute WAD offsets.</summary>
    public sealed class MapInfo
    {
        public int BlockA, NBlockA, Hdr, NChunks, NActors, N3, GridW, GridH, N6, N6b, N8;
        public int T10, T11, T12, Blk1000 = -1, Grid = -1, ChunkRec, ChunkModel, T7, T9, Actors, Chunk40 = -1, T14 = -1;
        public List<(int start, int end)> Paths = new List<(int, int)>();
        /// <summary>(chunk index, offset, set count, vertex count) of per-vertex colour sets (baked lighting).</summary>
        public List<(int chunk, int offset, int sets, int nverts)> VertexColours = new List<(int, int, int, int)>();
    }

    /// <summary>
    /// 'XSPD' level data, walked exactly as the loader walks it (HP1 EURO1.GAM!0x17754 'XSPD' branch, HP2 !0x17644).
    /// Port of tools/ps1/xspd.py. All stored offsets are absolute WAD file offsets.
    /// The loader keeps the chunk data in RAM; strat data pointers (op 0xB1) and actor entry offsets (+0x18) are
    /// relative to <see cref="Offset"/> (the chunk's data start = the RAM base _DAT_0007b528 in HP1).
    /// </summary>
    public sealed class Xspd
    {
        public readonly byte[] D;
        public readonly int Offset, Size;
        public readonly uint Flags;
        public readonly int LevelId;
        public readonly List<ModelInfo> Models = new List<ModelInfo>();
        public readonly List<AnimInfo> Anims = new List<AnimInfo>();
        /// <summary>Strat blocks: (word offset, word count).</summary>
        public readonly List<(int offset, int words)> Strats = new List<(int, int)>();
        public readonly List<WorldModelInfo> WorldModels = new List<WorldModelInfo>();
        public readonly int WFlag4 = 8, WFlag10 = 200;
        public readonly MapInfo Map;
        /// <summary>32-byte light records: (offset, count).</summary>
        public readonly int LightsOffset, LightCount;
        public readonly int AmbienceOffset = -1;
        public readonly int End;

        public Xspd(byte[] d, int off, int size, uint sflags)
        {
            D = d; Offset = off; Size = size;
            uint W(int q) => Bin.U32(d, q);
            int Wi(int q) => Bin.S32(d, q);
            int H(int q) => Bin.U16(d, q);
            uint fl = Flags = W(off);
            LevelId = Wi(off + 4);
            int p = off + 8 + 0x800;
            int n = Wi(p); p += 4;
            for (int i = 0; i < n; i++)
            {
                int h = p, nv = Wi(h + 0x48), nf = Wi(h + 0x54);
                int v = h + 0x68, nrm = v + nv * 8, f = nrm + nv * 8, x = f + nf * 20;
                int nx = H(h + 0x5C) + H(h + 0x5E) + H(h + 0x60);
                Models.Add(new ModelInfo { Header = h, NVerts = nv, NFaces = nf, Verts = v, Normals = nrm, Faces = f, Extra = x, NExtra = nx });
                p = x + nx * 32;
            }
            n = Wi(p); p += 4;
            for (int i = 0; i < n; i++)
            {
                int h = p;
                var a = new AnimInfo { Header = h, N0 = Wi(h), NFrames = Wi(h + 8), W3 = Wi(h + 12), W4 = Wi(h + 16), NSeg = Wi(h + 24), NKeys = Wi(h + 32) };
                p = h + 0x30 + a.N0 * 4;
                if (a.W3 != 1) { a.T3 = p; p += a.NFrames * 8; }
                if (a.W4 != 0) { a.T5 = p; p += a.NFrames * 4; }
                a.T7 = p; p += a.NFrames * 4;
                if (a.NKeys != 0) { a.T9 = p; p += a.NKeys * 4; }
                for (int k = 0; k < a.NFrames; k++)
                {
                    int q = -1, m = -1;
                    if (a.W4 != 0)
                    {
                        q = p;
                        p += k == 0 ? a.W4 * 8 : (a.W4 + (a.W4 & 1)) * 2;
                    }
                    if (a.NKeys == 0) { m = p; p += a.NSeg * 24; }
                    a.Frames.Add((q, m));
                }
                if (a.NKeys != 0) { a.Keys = p; p += a.NKeys * a.NSeg * 16; }
                a.End = p;
                Anims.Add(a);
            }
            if ((fl & 0x40000) != 0) { int c = Wi(p) & 0xFFFF; p += 4 + c * 0xC00; }
            n = Wi(p); p += 4;
            for (int i = 0; i < n; i++)
            {
                int c = Wi(p);
                Strats.Add((p + 4, c));
                p += 4 + c * 4;
            }
            n = Wi(p); p += 4;
            int hdrs = p;
            p += n * 0x68;
            for (int i = 0; i < n; i++)
            {
                int h = hdrs + i * 0x68, nv = Wi(h + 0x48), nf = Wi(h + 0x54);
                int v = p, f = v + nv * 8, x = f + nf * 12;
                int nx = H(h + 0x5C) + H(h + 0x5E) + H(h + 0x60);
                WorldModels.Add(new WorldModelInfo { Header = h, NVerts = nv, NFaces = nf, Verts = v, Faces = f, Extra = x, NExtra = nx });
                p = x + nx * 32;
            }
            if ((fl & 4) != 0) { WFlag4 = Wi(p); p += 4; }
            if ((fl & 0x10) != 0) { WFlag10 = Wi(p); p += 4; }
            int has = Wi(p), qq = p + 4;
            if (has != 0)
            {
                int nA = Wi(p + 4);
                var m = new MapInfo { BlockA = p + 8, NBlockA = nA };
                int hdr = p + 8 + nA * 4;
                m.Hdr = hdr;
                int nc = m.NChunks = Wi(hdr);
                m.NActors = H(hdr + 4);
                int n3 = m.N3 = Wi(hdr + 12);
                m.GridW = Wi(hdr + 16); m.GridH = Wi(hdr + 20);
                m.N6 = H(hdr + 24); m.N6b = H(hdr + 26); m.N8 = Wi(hdr + 32);
                int t = hdr + 0x98;
                m.T10 = t; m.T11 = t + n3 * 4;
                p = t + n3 * 4 + nc * 8;
                if ((fl & 0x1000) == 0) { m.T12 = p; p += nc * 8; }
                else
                {
                    int nn = Wi(p + 0x100);
                    m.Blk1000 = p; m.T12 = p + 0x104;
                    p += 0x104 + nn * 4;
                }
                if (W(p) == 0x777666) { m.Grid = p + 4; p += 4 + (m.GridW * m.GridH >> 1) * 4; }
                m.ChunkRec = p; p += nc * 24;
                m.ChunkModel = p; p += nc * 4;
                m.T7 = p; p += m.N6 * 0x54;
                m.T9 = p; p += m.N8 * 0x24;
                m.Actors = p; p += m.NActors * 0x40;
                if ((fl & 0x800000) == 0) { m.Chunk40 = p; p += nc * 0x40; }
                if ((fl & 0x200000) != 0)
                {
                    int np = Wi(p); p += 4;
                    int arr = p, p2 = p + np * 8, total = 0;
                    var cnts = new int[np];
                    for (int i = 0; i < np; i++) { cnts[i] = Wi(arr + i * 8); total += cnts[i]; }
                    p2 += total * 8;
                    foreach (int c in cnts)
                        for (int k = 0; k < c; k++)
                        {
                            int start = p2;
                            if (W(p2 + 4) != 0)
                                while (true) { p2 += 28; if (W(p2 + 4) == 0) break; }
                            p2 += 28;
                            m.Paths.Add((start, p2));
                        }
                    p = p2;
                }
                if ((fl & 0x10000) != 0) { m.T14 = p; p += m.N6b * 24; }
                Map = m;
                qq = p;
            }
            LightCount = Wi(qq); LightsOffset = qq + 4;
            p = qq + 4 + LightCount * 32;
            var mp = Map;
            if ((fl & 0x8000) != 0 && mp != null)
            {
                int tbl = p;
                int cnt = mp.NChunks + ((fl & 0x10000000) != 0 ? mp.N6b : 0);
                p += cnt * 4;
                for (int i = 0; i < mp.NChunks; i++)
                {
                    int v = Wi(tbl + i * 4);
                    if (v == 0) continue;
                    int nv = WorldModels[Wi(mp.ChunkModel + i * 4)].NVerts;
                    mp.VertexColours.Add((i, p, v, nv));
                    p += nv * v * 4;
                }
                if ((fl & 0x10000000) != 0)
                    for (int j = 0; j < mp.N6b; j++)
                    {
                        int v = Wi(tbl + (mp.NChunks + j) * 4);
                        if (v != 0) p += WorldModels[Wi(mp.T14 + j * 24 + 16)].NVerts * v * 4;
                    }
            }
            if ((fl & 8) != 0 && mp != null)
                for (int k = 0; k < 2; k++)
                {
                    p += mp.NChunks * 4;
                    for (int i = 0; i < mp.NChunks; i++) p += WorldModels[Wi(mp.ChunkModel + i * 4)].NFaces * 0x34;
                }
            if ((sflags & 1) != 0)
            {
                int q = p + 4 + ((sflags & 0x12) != 0 ? 4 : 0);
                AmbienceOffset = p;
                q += Wi(p);
                if ((fl & 0x200) != 0) q += Wi(q) * 40 + 4;
                p = q;
            }
            if ((fl & 0x8000000) != 0) p += 8;
            if ((fl & 0x100000) != 0)
            {
                int nb = (fl & 0x1000000) != 0 ? 7 : (fl & 0x2000000) != 0 ? 10 : 6;
                p += nb * 0xC00;
            }
            if ((fl & 0x40000000) != 0) p += 4;
            End = p;
        }

        /// <summary>True when the walk ended exactly at the chunk end (the tools' xspd_ok).</summary>
        public bool WalkedToEnd => End == Offset + Size;

        public int ActorCount => Map?.NActors ?? 0;

        /// <summary>Actor placement record i (0x40 bytes).</summary>
        public ActorRecord Actor(int i)
        {
            int a = Map.Actors + i * 0x40;
            return new ActorRecord
            {
                Offset = a, TypeFlags = Bin.U32(D, a), RotX = Bin.S16(D, a), RotY = Bin.S16(D, a + 2), RotZ = Bin.S16(D, a + 4),
                X = Bin.S32(D, a + 8), Y = Bin.S32(D, a + 12), Z = Bin.S32(D, a + 16),
                EntryOffset = Bin.S32(D, a + 0x18),
            };
        }

        /// <summary>Strat entry points (absolute WAD offsets) from the actor records (+0x18).</summary>
        public List<int> ActorEntries()
        {
            var o = new List<int>();
            for (int i = 0; i < ActorCount; i++) o.Add(Actor(i).EntryOffset + Offset);
            return o;
        }
    }

    /// <summary>
    /// Actor placement (0x40-byte record), as the spawner !0x36B5C reads it (P1.1): s16 rotation x/y/z at +0/+2/+4
    /// (4096-step angles), s32 position x/y/z at +8/+0xC/+0x10 (world units), +0x18 strat entry, +0x1C argument count,
    /// +0x20 argument offset, +0x24 locals, +0x28 triggers, +0x30 extra words, +0x34 path, +0x3C flags (0x400 = not spawned).
    /// </summary>
    public struct ActorRecord
    {
        public int Offset; public uint TypeFlags; public int X, Y, Z; public short RotX, RotY, RotZ;
        /// <summary>Strat entry, relative to the XSPD data start.</summary>
        public int EntryOffset;
    }
}
