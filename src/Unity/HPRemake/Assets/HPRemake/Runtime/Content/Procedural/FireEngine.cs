using Unreal.Formats.Textures;

namespace HPRemake.Content.Procedural
{
    /// <summary>
    /// UFireTexture (Fire.dll). One step = Fire.dll!0x82c0 ConstantTimeTick: RedrawSparks (draw/move/spawn
    /// sparks into the heat buffer), then one diffusion pass through RenderTable, then PostDrawSparks.
    /// The heat buffer IS the P8 output (the original draws into mip 0).
    /// Field offsets (sizeof UFireTexture = 0x50c, asserted in Fire.dll!0x7dd0): SparkType 0xd8, RenderHeat 0xd9,
    /// bRising 0xdc bit0, FX_* 0xe0-0xe7, DrawMode 0xe8, SparksLimit 0xec, NumSparks 0xf0, Sparks 0xf4,
    /// OldRenderHeat 0x100, RenderTable 0x104 (1028), StarStatus 0x508.
    /// FX_* / SparkType / DrawMode only feed the editor painter (AddSpark Fire.dll!0x1130) and are not used here.
    /// </summary>
    public sealed class FireEngine : ProceduralEngine
    {
        struct Spark { public byte Type, Heat, X, Y, A, B, C, D; }

        readonly Spark[] _sparks;
        int _numSparks;
        readonly int _sparksLimit;
        readonly bool _rising;
        readonly byte[] _renderTable = new byte[1028];
        readonly byte[] _old;
        byte _auxPhase, _starStatus;
        readonly byte _fxFrequency;
        int _globalPhase;
        readonly byte[] _flashBuf = new byte[256];

        public int NumSparks => _numSparks;

        public FireEngine(ProceduralTexture p, int width, int height) : base(p, width, height)
        {
            _rising = p.GetInt("bRising") != 0;
            _fxFrequency = (byte)p.GetInt("FX_Frequency");
            int renderHeat = p.GetInt("RenderHeat") & 0xff;
            BuildRenderTable(renderHeat);

            // Fire.dll!0x85f0 Serialize loads NumSparks sparks, then grows the array to SparksLimit;
            // Fire.dll!0x7dd0 PostLoad clamps SparksLimit to [4, 0x2000] when it differs from the array size.
            var loaded = p.Sparks ?? new FireSpark[0];
            int num = p.Find("NumSparks") != null ? p.GetInt("NumSparks") : loaded.Length;
            if (num > loaded.Length) num = loaded.Length;
            if (num < 0) num = 0;
            int limit = p.GetInt("SparksLimit");
            int arrayNum = loaded.Length < limit ? limit : loaded.Length;
            var sparks = new Spark[arrayNum < 4 ? 4 : arrayNum];
            for (int i = 0; i < loaded.Length; i++) sparks[i] = From(loaded[i]);
            if (arrayNum != limit)
            {
                if (limit > 0x2000) limit = 0x2000; else if (limit < 4) limit = 4;
                // Drop runtime child sparks (type >= 0x1f) from the end until the count fits, then truncate.
                for (int i = num - 1; i >= 0 && limit < num; i--)
                    if (sparks[i].Type >= 0x1f) sparks[i] = sparks[--num];
                if (num > limit) num = limit;
                if (sparks.Length < limit) System.Array.Resize(ref sparks, limit);
            }
            _sparksLimit = limit;
            _sparks = sparks;
            _numSparks = num;
            _old = new byte[width * height];
        }

        static Spark From(FireSpark s) =>
            new Spark { Type = s.Type, Heat = s.Heat, X = s.X, Y = s.Y, A = s.ByteA, B = s.ByteB, C = s.ByteC, D = s.ByteD };

        /// <summary>Fire.dll!0x7dd0 (PostLoad): RenderTable[i] = clamp((int)(i*0.25 + 1 - (255-RenderHeat)/16), 0, 255).</summary>
        void BuildRenderTable(int renderHeat)
        {
            for (int i = 0; i < 0x400; i++)
            {
                double v = (i * 0.25 + 1.0) - (0xff - renderHeat) * 0.0625;
                if (v < 0.0) v = 0.0; else if (v > 255.0) v = 255.0;
                _renderTable[i] = (byte)(int)v; // ftol truncates
            }
        }

        /// <summary>Fire.dll!0x82c0 UFireTexture::ConstantTimeTick.</summary>
        protected override void ConstantTimeTick()
        {
            if (Width < 8 || Height < 8) return;
            RedrawSparks();
            if (_rising) DiffuseRising(); else DiffuseFlat();
            PostDrawSparks();
        }

        // ---------------------------------------------------------------- heat diffusion
        /// <summary>
        /// bRising pass, Fire.dll!0x15dd0 (PentiumPro path via Fire.dll!0xedf0; the Pentium twin Fire.dll!0x15780
        /// computes the same): new[y][x] = T[old[y+1][x-1] + old[y+1][x] + old[y+1][x+1] + old[y+2][x]],
        /// wrapping in both directions (rows 0-1 are saved before the in-place top-down pass).
        /// </summary>
        void DiffuseRising()
        {
            var pix = Indices; var t = _renderTable;
            System.Buffer.BlockCopy(pix, 0, _old, 0, pix.Length);
            int w = Width, h = Height;
            for (int y = 0; y < h; y++)
            {
                int r1 = ((y + 1) & VMask) * w, r2 = ((y + 2) & VMask) * w, o = y * w;
                for (int x = 0; x < w; x++)
                    pix[o + x] = t[_old[r1 + ((x - 1) & UMask)] + _old[r1 + x] + _old[r1 + ((x + 1) & UMask)] + _old[r2 + x]];
            }
        }

        /// <summary>
        /// Non-rising pass, Fire.dll!0x16010 (via Fire.dll!0xee24; Pentium twin Fire.dll!0x159a4):
        /// new[y][x] = T[old[y][x-1] + old[y][x] + old[y][x+1] + old[y+1][x]], wrapping (row 0 saved first).
        /// </summary>
        void DiffuseFlat()
        {
            var pix = Indices; var t = _renderTable;
            System.Buffer.BlockCopy(pix, 0, _old, 0, pix.Length);
            int w = Width, h = Height;
            for (int y = 0; y < h; y++)
            {
                int o = y * w, r1 = ((y + 1) & VMask) * w;
                for (int x = 0; x < w; x++)
                    pix[o + x] = t[_old[o + ((x - 1) & UMask)] + _old[o + x] + _old[o + ((x + 1) & UMask)] + _old[r1 + x]];
            }
        }

        // ---------------------------------------------------------------- sparks
        void Put(int x, int y, byte v) => Indices[((y << UBits) + x) & (Indices.Length - 1)] = v;

        static uint Rand() => FireRandom.Next();

        void Delete(int i) => _sparks[i] = _sparks[--_numSparks];

        /// <summary>Probabilistic one-pixel move by a signed speed (the shared tail of the child-spark cases).</summary>
        void StepX(ref Spark s, int speed)
        {
            if (speed < 0) { if ((int)(Rand() & 0x7f) < -speed) s.X = (byte)((s.X - 1) & UMask); }
            else if ((sbyte)(Rand() & 0x7f) < speed) s.X = (byte)((s.X + 1) & UMask);
        }

        void StepY(ref Spark s, int speed)
        {
            if (speed < 0) { if ((int)(Rand() & 0x7f) < -speed) s.Y = (byte)(VMask & (s.Y - 1)); }
            else if ((sbyte)(Rand() & 0x7f) < speed) s.Y = (byte)(VMask & (s.Y + 1));
        }

        /// <summary>Random walk used by Flocks/Eels/Organic/Clouds/Gametes parents: +-[(r&amp;15)-7] with 50% per axis.</summary>
        void Wander(ref Spark s)
        {
            if ((Rand() & 1) != 0) s.X = (byte)((((byte)Rand() & 0xf) + s.X - 7) & UMask);
            if ((Rand() & 1) != 0) s.Y = (byte)((((byte)Rand() & 0xf) + s.Y - 7) & VMask);
        }

        void Jitter(ref Spark s)
        {
            uint a = Rand(), b = Rand();
            s.X = (byte)(((a & 7) - (b & 7) + s.X) & UMask);
            a = Rand(); b = Rand();
            s.Y = (byte)(((a & 7) - (b & 7) + s.Y) & VMask);
        }

        int NewSpark() => _numSparks++;

        /// <summary>Fire.dll!0x25e0 UFireTexture::RedrawSparks (switch on Spark.Type, jump table Fire.dll!0x58a4).</summary>
        void RedrawSparks()
        {
            var sin = FireTables.Sin;
            _auxPhase = (byte)(_auxPhase + _fxFrequency);
            _globalPhase++;
            for (int i = 0; i < _numSparks; i++)
            {
                ref Spark s = ref _sparks[i];
                switch (s.Type)
                {
                    case 0: // SPARK_Burn: random heat at the spot.
                        Put(s.X, s.Y, (byte)Rand());
                        break;
                    case 1: // SPARK_Sparkle: heat at a random point of the A x B box.
                    {
                        uint r1 = Rand(), r2 = Rand();
                        int x = (int)((s.A * (r1 & 0xff)) >> 8) + s.X & UMask;
                        int y = (int)((s.B * (r2 & 0xff)) >> 8) + s.Y & VMask;
                        Put(x, y, s.Heat);
                        break;
                    }
                    case 2: // SPARK_Pulse
                        Put(s.X, s.Y, s.Heat);
                        s.Heat += s.D;
                        break;
                    case 3: // SPARK_Signal
                        if (s.C < s.Heat) Put(s.X, s.Y, s.Heat);
                        s.Heat += s.D;
                        if (s.Heat < s.D) s.Heat = (byte)Rand();
                        break;
                    case 4: // SPARK_Blaze -> 0x20
                        if (_numSparks < _sparksLimit && (byte)Rand() < 0x80)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x20; n.Heat = s.Heat; n.X = s.X; n.Y = s.Y;
                            n.A = (byte)Rand(); n.B = (byte)Rand(); n.C = s.C; n.D = s.D;
                        }
                        break;
                    case 5: // SPARK_OzHasSpoken -> 0x21
                        if (_numSparks < _sparksLimit && (byte)Rand() < 0x80)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x21; n.Heat = s.Heat; n.X = s.X; n.Y = s.Y;
                            n.A = (byte)((Rand() & 0x7f) - 0x3f); n.B = 0x81; n.D = 2;
                        }
                        break;
                    case 6: // SPARK_Cone -> 0x22
                        if (_numSparks < _sparksLimit && (byte)Rand() < 0x40)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x22; n.Heat = s.Heat; n.X = s.X; n.Y = s.Y;
                            n.A = (byte)((Rand() & 0x7f) - 0x3f); n.B = 0; n.C = 0x32;
                        }
                        break;
                    case 7: // SPARK_BlazeRight -> 0x22
                    case 8: // SPARK_BlazeLeft -> 0x22
                        if (_numSparks < _sparksLimit && (byte)Rand() < 0x40)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x22; n.Heat = s.Heat; n.X = s.X; n.Y = s.Y;
                            n.A = (byte)((Rand() & 0x3f) + (s.Type == 7 ? 0x3f : 0x80));
                            n.B = 0xe3; n.C = s.C;
                        }
                        break;
                    case 9: // SPARK_Cylinder
                    {
                        int v = sin[(s.A + 0x40) & 0xff] + s.Heat;
                        Put((sin[s.A] * s.B >> 8) + s.X & UMask, s.Y, (byte)(v > 0xff ? 0xff : v));
                        s.A += s.D;
                        break;
                    }
                    case 10: // SPARK_Cylinder3D: front half only
                    {
                        int ph = (s.A + 0x40) & 0xff;
                        if (ph < 0x80)
                        {
                            int v = sin[ph] + s.Heat;
                            Put((sin[s.A] * s.B >> 8) + s.X & UMask, s.Y, (byte)(v > 0xff ? 0xff : v));
                        }
                        s.A += s.D;
                        break;
                    }
                    case 11: // SPARK_Lissajous
                        Put((sin[s.A] * s.Heat >> 8) + s.X & UMask, (sin[s.B] * s.Heat >> 8) + s.Y & VMask,
                            FireTables.SinBright[(s.A + 0x40) & 0xff]);
                        s.A += s.C; s.B += s.D;
                        break;
                    case 12: // SPARK_Jugglers
                    {
                        int v = sin[(s.A + 0x40) & 0xff] + s.Heat;
                        Put(s.X, (sin[s.A] * s.B >> 8) + s.Y & VMask, (byte)(v > 0xff ? 0xff : v));
                        s.A += s.D;
                        break;
                    }
                    case 13: // SPARK_Emit -> 0x21
                    case 14: // SPARK_Fountain -> 0x2a
                        if (_numSparks < _sparksLimit && (byte)Rand() < 0x40)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = (byte)(s.Type == 13 ? 0x21 : 0x2a); n.Heat = s.Heat; n.X = s.X; n.Y = s.Y;
                            n.A = s.A; n.B = s.B; n.D = s.D;
                        }
                        break;
                    case 15: // SPARK_Flocks -> 0x27, parent jitters
                        if (_numSparks < _sparksLimit)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x27;
                            n.X = (byte)(((byte)Rand() & 0x1f) + s.X & UMask);
                            n.Y = (byte)(((byte)Rand() & 0x1f) + s.Y & VMask);
                            n.B = s.A; n.A = 0; n.C = s.B; n.D = s.D; n.Heat = s.Heat;
                            s.A += s.C;
                        }
                        Jitter(ref s);
                        break;
                    case 16: // SPARK_Eels -> 0x26, parent wanders
                        if ((byte)Rand() < 0x14 && _numSparks < _sparksLimit)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Heat = s.Heat; n.Type = 0x26;
                            n.X = (byte)(((byte)Rand() & 0x1f) + s.X & UMask);
                            n.Y = (byte)(((byte)Rand() & 0x1f) + s.Y & VMask);
                            n.A = (byte)Rand(); n.B = (byte)Rand(); n.C = s.C;
                        }
                        Wander(ref s);
                        break;
                    case 17: // SPARK_Organic -> 0x23 inside radius C
                        if (_numSparks < _sparksLimit && (byte)Rand() < 0x80)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x23;
                            n.X = (byte)((int)((Rand() & 0xff) * s.C >> 8) + s.X & UMask);
                            n.Y = (byte)((int)((Rand() & 0xff) * s.C >> 8) + s.Y & VMask);
                            n.A = (byte)(Rand() - 0x7f); n.B = 0x81; n.C = 0xff;
                        }
                        break;
                    case 18: // SPARK_WanderOrganic -> 0x23, parent wanders
                    case 19: // SPARK_RandomCloud -> 0x24, parent wanders
                        if (_numSparks < _sparksLimit)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = (byte)(s.Type == 18 ? 0x23 : 0x24);
                            n.X = (byte)(((byte)Rand() & 0x1f) + s.X & UMask);
                            n.Y = (byte)(((byte)Rand() & 0x1f) + s.Y & VMask);
                            if (s.Type == 18) { n.A = (byte)(Rand() - 0x7f); n.B = 0x81; n.C = 0xff; }
                            else { n.A = (byte)(((byte)Rand() & 0x1f) - 0xf); n.B = 0x81; n.C = 0; }
                        }
                        Wander(ref s);
                        break;
                    case 20: // SPARK_CustomCloud -> 0x25, parent jitters
                        if (_numSparks < _sparksLimit)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x25;
                            n.X = (byte)(((byte)Rand() & 0x1f) + s.X & UMask);
                            n.Y = (byte)(((byte)Rand() & 0x1f) + s.Y & VMask);
                            n.A = s.A; n.B = s.B; n.C = s.D;
                        }
                        Jitter(ref s);
                        break;
                    case 21: // SPARK_LocalCloud -> 0x25 inside radius C
                        if (_numSparks < _sparksLimit)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x25;
                            n.X = (byte)((int)((Rand() & 0xff) * s.C >> 8) + s.X & UMask);
                            n.Y = (byte)((int)((Rand() & 0xff) * s.C >> 8) + s.Y & VMask);
                            n.A = s.A; n.B = s.B; n.C = s.D;
                        }
                        break;
                    case 22: // SPARK_Stars (this build: plain dot of value B)
                        Put(s.X, s.Y, s.B);
                        break;
                    case 23: // SPARK_LineLightning
                    case 24: // SPARK_RampLightning
                        if (s.Heat != 0)
                        {
                            if (s.C == 0)
                            {
                                if (s.D <= (byte)Rand()) s.C = (byte)((Rand() + 1) & 5);
                            }
                            else
                            {
                                s.C--;
                                DrawFlashRamp(s.X, s.Y, s.A, s.B, s.Heat, s.Type == 23 ? s.Heat : (byte)(s.Heat >> 3));
                            }
                        }
                        break;
                    case 25: // SPARK_SphereLightning: random spoke of length C
                        if (s.D <= (byte)Rand())
                        {
                            uint r = Rand() & 0xff;
                            int c = s.C;
                            int dx = (sin[r] * c >> 8) - (c >> 1);
                            int dy = (sin[(r + 0x40) & 0xff] * c >> 8) - (c >> 1);
                            byte bdx = dx < 1 ? (byte)(-(byte)dx | 1) : (byte)(dx & 0xfe);
                            byte bdy = dy < 1 ? (byte)(-(byte)dy | 1) : (byte)(dy & 0xfe);
                            DrawFlashRamp(s.X, s.Y, bdx, bdy, s.Heat, (byte)(s.Heat >> 2));
                        }
                        break;
                    case 26: // SPARK_Wheel -> 0x27 at the hub, spoke angle A advances by C
                        if (_numSparks < _sparksLimit)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x27; n.X = s.X; n.Y = s.Y; n.B = s.A; n.A = 0;
                            n.C = s.B; n.D = s.D; n.Heat = s.Heat;
                        }
                        s.A += s.C;
                        break;
                    case 27: // SPARK_Gametes -> 0x2b, parent wanders
                        if ((byte)Rand() < 0x14 && _numSparks < _sparksLimit)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x2b; n.Heat = s.Heat;
                            n.X = (byte)(((byte)Rand() & 0x1f) + s.X & UMask);
                            n.Y = (byte)(((byte)Rand() & 0x1f) + s.Y & VMask);
                            n.A = (byte)Rand(); n.C = s.C; n.D = (byte)Rand();
                        }
                        Wander(ref s);
                        break;
                    case 28: // SPARK_Sprinkler -> 0x28
                        if (_numSparks < _sparksLimit)
                        {
                            ref Spark n = ref _sparks[NewSpark()];
                            n.Type = 0x28; n.X = s.X; n.Y = s.Y; n.Heat = s.Heat;
                            n.A = s.A; n.B = s.B; n.C = s.C; n.D = 2;
                        }
                        s.A += s.D;
                        break;
                    case 29: // internal: horizontal swing
                        Put((sin[s.A] * s.Heat >> 8) + s.X & UMask, s.Y, FireTables.SinBright[(s.A + 0x40) & 0xff]);
                        s.A += s.C;
                        break;
                    case 30: // internal: vertical swing
                        Put(s.X, (sin[s.B] * s.Heat >> 8) + s.Y & VMask, FireTables.SinBright[(s.B + 0x40) & 0xff]);
                        s.B += s.D;
                        break;

                    // ---------------- runtime child sparks
                    case 0x20: // Blaze child: cools by 5
                        s.Heat -= 5;
                        if (s.Heat >= 0xfb) { Delete(i); break; }
                        Put(s.X, s.Y, s.Heat);
                        StepX(ref s, (sbyte)s.A); StepY(ref s, (sbyte)s.B);
                        break;
                    case 0x21: // Oz/Emit child: cools by D
                        s.Heat -= s.D;
                        if (s.Heat <= s.D) { Delete(i); break; }
                        Put(s.X, s.Y, s.Heat);
                        StepX(ref s, (sbyte)s.A); StepY(ref s, (sbyte)s.B);
                        break;
                    case 0x22: // Cone/Blaze L/R child: lifetime C, falls (B += 3 up to 122)
                    {
                        s.C--;
                        if (s.C == 0) { Delete(i); break; }
                        Put(s.X, s.Y, s.Heat);
                        StepX(ref s, (sbyte)s.A);
                        sbyte b = (sbyte)s.B;
                        StepY(ref s, b);
                        if (b < 'z') s.B = (byte)(b + 3);
                        break;
                    }
                    case 0x23: // Organic child: value C fades by 3, rises 2/step
                        s.C -= 3;
                        if (s.C < 0xbf) { Delete(i); break; }
                        Put(s.X, s.Y, s.C);
                        StepX(ref s, (sbyte)s.A);
                        s.Y = (byte)(VMask & (s.Y - 2));
                        break;
                    case 0x24: // RandomCloud child: value C grows by 4, rises 2/step
                        s.C += 4;
                        if (s.C > 0xf9) { Delete(i); break; }
                        Put(s.X, s.Y, s.C);
                        StepX(ref s, (sbyte)s.A);
                        s.Y = (byte)(VMask & (s.Y - 2));
                        break;
                    case 0x25: // Custom/LocalCloud child: value C grows by 4
                        s.C += 4;
                        if (s.C > 0xf9) { Delete(i); break; }
                        Put(s.X, s.Y, s.C);
                        StepX(ref s, (sbyte)s.A); StepY(ref s, (sbyte)s.B);
                        break;
                    case 0x26: // Eels child: lifetime C
                        s.C--;
                        if (s.C == 0xff) { Delete(i); break; }
                        Put(s.X, s.Y, s.Heat);
                        StepX(ref s, (sbyte)s.A); StepY(ref s, (sbyte)s.B);
                        break;
                    case 0x27: // Wheel/Flocks child: heading B (8.8 fixed with A) turns by D*16, lifetime C
                    {
                        s.C--;
                        if (s.C == 0xff) { Delete(i); break; }
                        Put(s.X, s.Y, s.Heat);
                        sbyte dy = (sbyte)FireTables.SinCentered[s.B];
                        sbyte dx = (sbyte)FireTables.SinCentered[(s.B + 0x40) & 0xff];
                        ushort ang = (ushort)(s.A | (s.B << 8));
                        ang = (ushort)(ang + s.D * 0x10);
                        s.A = (byte)ang; s.B = (byte)(ang >> 8);
                        StepX(ref s, dx); StepY(ref s, dy);
                        break;
                    }
                    case 0x28: // Sprinkler child
                    {
                        s.C--;
                        if (s.C == 0xff) { Delete(i); break; }
                        Put(s.X, s.Y, s.Heat);
                        byte a = s.A;
                        sbyte dx = (sbyte)(sin[(a + 0x40) & 0xff] - 0x80);
                        sbyte dy = (sbyte)s.B;
                        s.A = (byte)(s.D + a);
                        StepX(ref s, dx); StepY(ref s, dy);
                        break;
                    }
                    case 0x29: // (no spawner in this build) cools by C
                        s.Heat -= s.C;
                        if (s.Heat > 0xf9) { Delete(i); break; }
                        Put(s.X, s.Y, s.Heat);
                        StepX(ref s, (sbyte)s.A); StepY(ref s, (sbyte)s.B);
                        break;
                    case 0x2a: // Fountain child: cools by D, gravity every other step
                    {
                        s.Heat -= s.D;
                        if (s.Heat < 0x33) { Delete(i); break; }
                        Put(s.X, s.Y, s.Heat);
                        StepX(ref s, (sbyte)s.A);
                        sbyte b = (sbyte)s.B;
                        StepY(ref s, b);
                        if ((_globalPhase & 1) != 0 && b < '|') s.B = (byte)(b + 3);
                        break;
                    }
                    case 0x2b: // Gametes child: wobbling heading
                    {
                        s.C--;
                        if (s.C == 0xff) { Delete(i); break; }
                        Put(s.X, s.Y, s.Heat);
                        s.A += 7;
                        int t = s.A & 0x7f;
                        if (t > 0x3f) t = 0x7f - t;
                        byte h = (byte)(s.D + t);
                        sbyte dy = (sbyte)(sin[(h + 0x40) & 0xff] - 0x7f);
                        sbyte dx = (sbyte)(sin[h] - 0x7f);
                        StepX(ref s, dx); StepY(ref s, dy);
                        break;
                    }
                    default: break; // 31 and > 0x2b: nothing (jump-table default)
                }
            }
        }

        /// <summary>
        /// Fire.dll!0x2320 UFireTexture::DrawFlashRamp(LineSeg{X,Y,dX,dY}, heat0, heat1): a jagged line whose
        /// deltas are magnitude bytes with bit 0 = negative; it is drawn from its far end when that makes the
        /// dominant axis positive, with per-pixel random jitter that sums to zero over the line and a linear heat ramp.
        /// </summary>
        void DrawFlashRamp(byte x, byte y, byte dx, byte dy, byte h0, byte h1)
        {
            bool flip = dx > dy * 2 ? (dx & 1) != 0 : (dy & 1) != 0;
            if (flip)
            {
                x = (byte)(x + ((dx & 1) != 0 ? -dx : dx));
                y = (byte)(y + ((dy & 1) != 0 ? -dy : dy));
                dx ^= 1; dy ^= 1;
                byte t = h0; h0 = h1; h1 = t;
            }
            int n = (dx > dy ? dx : dy) | 1;
            int sum = 0;
            for (int i = 0; i < n; i++) { byte r = (byte)Rand(); _flashBuf[i] = r; sum += r; }
            int ys = (dy & 1) == 0 ? 1 : -1, yd = ys * dy;
            int xs = (dx & 1) == 0 ? 1 : -1, xd = xs * dx;
            int hstep = ((h1 - h0) * 0x800000) / n;
            int heat = h0 << 23;
            if (dx < dy)
            {
                int slope = (xd * 0x40 - sum) / n;
                int acc = x << 6;
                for (int i = 0; i < dy; i++)
                {
                    acc += _flashBuf[i] + slope;
                    int yy = y; y = (byte)(y + ys);
                    heat += hstep;
                    Indices[(((yy & VMask) << UBits) + ((acc >> 6) & UMask)) & (Indices.Length - 1)] = (byte)(heat >> 23);
                }
            }
            else
            {
                int slope = (yd * 0x40 - sum) / n;
                int acc = y << 6;
                for (int i = 0; i < dx; i++)
                {
                    int xx = x; x = (byte)(x + xs);
                    acc += _flashBuf[i] + slope;
                    heat += hstep;
                    Indices[((((acc >> 6) & VMask) << UBits) + (xx & UMask)) & (Indices.Length - 1)] = (byte)(heat >> 23);
                }
            }
        }

        /// <summary>Fire.dll!0x5960 UFireTexture::PostDrawSparks (Stars twinkle; StarStatus is transient 0 at load).</summary>
        void PostDrawSparks()
        {
            if (_starStatus == 0) return;
            bool any = false;
            for (int i = 0; i < _numSparks; i++)
            {
                ref Spark s = ref _sparks[i];
                if (s.Type != 0x16) continue;
                any = true;
                int idx = ((s.Y << UBits) + s.X) & (Indices.Length - 1);
                byte v = Indices[idx];
                s.B = v;
                if (v < 0x26) Indices[idx] = s.A;
            }
            if (!any) _starStatus = 0;
        }
    }
}
