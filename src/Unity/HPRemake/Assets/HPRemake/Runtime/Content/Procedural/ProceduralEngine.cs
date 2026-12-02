// Engine-free port of the HP1 (2001 PC) Fire.dll procedural textures. Plain C# (no UnityEngine), compiles in
// Unity and in a dotnet harness. Behaviour ported from the Ghidra decompilation + disassembly of the shipped
// HP1\System\Fire.dll (image base 0x10500000); every routine cites its address as Fire.dll!0x<RVA>.
//
// ---------------------------------------------------------------------------------------------------------
// HP1 procedural texture census (all *.utx / *.unr under HP1\, 2026-11-12; maps embed none):
//   111 procedural textures: 81 FireTexture, 23 WetTexture, 6 IceTexture, 1 WaveTexture (no plain WaterTexture).
//   Sizes 32x32 .. 256x256 (all powers of two, all >= 8, so every texture animates).
//
//   FireTexture (81; 28 bRising, 53 non-rising; SparksLimit 50..2048). Texture counts per ESpark type used
//   among the first NumSparks sparks:
//      0 Burn 16, 1 Sparkle 8 (HP_FX General.CauldronFire = potion cauldron), 2 Pulse 3, 3 Signal 7,
//      4 Blaze 24 (Spells.*Sparkle*), 5 OzHasSpoken 2, 6 Cone 3, 7 BlazeRight 2, 8 BlazeLeft 2,
//      10 Cylinder3D 3, 11 Lissajous 1, 12 Jugglers 3, 19 RandomCloud 1, 20 CustomCloud 1, 21 LocalCloud 8,
//      23 LineLightning 3, 25 SphereLightning 4, 26 Wheel 12 (HP_FX Particles.spin: 32x32, one Wheel spark,
//      RenderHeat 100, non-rising, PrimeCount 50, Min/MaxFrameRate 12/15; also SpinV/O/B/G, Flip_Wheel,
//      Spells.WIN_*), 27 Gametes 6 (General.lumos1, fx.sparkles).
//      Unused by HP1 but ported: 9, 13-18, 22, 24, 28 and internal 29/30. Runtime children 0x20-0x2b all ported.
//   WetTexture (23; 7x 128x128, 16x 256x256): active drop types (texture counts) PhaseSpot 11, ShallowSpot 2,
//      HalfAmpl 3, WhirlyThing 1, BigWhirly 1, HorizontalOsc 2, RainDrops 3, LeakyTap 1. Several sources live in
//      packages HP1 does not ship (genfluid.*, e.g. Liquids.*, FireEng lava): those stay inactive, as in the original.
//   WaveTexture (1; Detail.WaterDE2 256x256, 18 active RandomMover drops).
//   IceTexture (6; doors.SlydoorICE, General.les_spellbackgrnd/GreenFog/Bludger_Halo/BlueFog_01/Snitch_Halo):
//      all MoveIce=True; PanningStyle Linear 1, Circular 4, Gestation 1; TimeMethod RealTimeScroll 2.
//   All 20 WDrop types are ported. 95 of 111 have MaxFrameRate = 0 (step once per rendered frame).
//
// Verification: the fire diffusion (both CPU variants), the water passes, RedrawSparks (+DrawFlashRamp, RNG)
// and WaterRedrawDrops were run on random state in an x86 emulator of the original Fire.dll code and match
// this port byte for byte (scratch harness, not in the repo). SetWaveLight, SetRefractionTable, Ice and the
// RNG seed are ported by reading only.
//
// ---------------------------------------------------------------------------------------------------------
// Update cadence (Engine.dll!0x121470 UTexture::Tick, called with the frame delta whenever the renderer
// updates a visible texture):
//   * MaxFrameRate == 0 (the class default): ConstantTimeTick() once per rendered
//     frame. The remake has no "rendered frame" contract, so it steps at a fixed PerFrameRate (default 60 Hz,
//     the project's simulation rate) through an accumulator. **Uncertain**: the original's apparent speed
//     therefore depended on the machine's frame rate.
//   * MaxFrameRate > 0: MinTime = 1/clamp(MaxFrameRate,0.1,100), MaxTime = 1/clamp(MinFrameRate,0.1,100);
//     Accumulator += dt; below MinTime nothing; below MaxTime one step and Accumulator = 0; otherwise one step,
//     Accumulator -= MaxTime, capped at MaxTime. Ported exactly (Tick(dt) with the real frame delta).
//   * IceTexture overrides Tick (Fire.dll!0xa4b0): TimeMethod=RealTimeScroll renders every Tick with the
//     real dt; FrameRateSync goes through UTexture::Tick and renders with dt = 1/120 (Fire.dll!0xa340).
//   * PrimeCount (Engine.dll!0x1216c0 UTexture::Prime): that many steps are run at creation. **Uncertain**
//     when the original primes (FractalTexture::Prime Fire.dll!0x77d0 primes >= 48 steps in one client mode).
//
// Output: Indices (P8, Width*Height) are palette indices. Fire/Wave use the texture's own palette; Wet and
// Ice replace their palette with the SourceTexture's palette at load (Fire.dll!0x9900, Fire.dll!0x9f20), so
// for those the caller must map through the source palette (UsesSourcePalette).
//
// Random numbers: one global byte-table generator shared by all textures (see FireRandom). Its table is filled
// with appRand() at DLL init (Fire.dll!0x1050); the C runtime seed is **uncertain** (seed 1 assumed).
// Out-of-range spark/drop coordinates wrapped (index & (len-1)) where the original wrote outside the buffer.
// ---------------------------------------------------------------------------------------------------------
using System;
using Unreal.Formats.Textures;

namespace HPRemake.Content.Procedural
{
    /// <summary>Base of the Fire.dll texture simulations: timing (UTexture::Tick) and the P8 output.</summary>
    public abstract class ProceduralEngine
    {
        /// <summary>Steps per second assumed for textures that the original stepped once per rendered frame
        /// (MaxFrameRate == 0). **Uncertain** (see header); 60 = the remake's fixed simulation rate.</summary>
        public static float PerFrameRate = 60f;

        public int Width { get; protected set; }
        public int Height { get; protected set; }
        /// <summary>P8 output, Width*Height, row-major (the texture's mip 0 in the original).</summary>
        public byte[] Indices { get; protected set; }
        /// <summary>True for Wet/Ice: map Indices through the SourceTexture's palette, not the texture's own.</summary>
        public virtual bool UsesSourcePalette => false;
        /// <summary>Number of simulation steps (ConstantTimeTick calls) taken so far.</summary>
        public int StepCount { get; private set; }

        protected int UBits, VBits, UMask, VMask;
        protected float MinFrameRate, MaxFrameRate, Accumulator;

        protected ProceduralEngine(ProceduralTexture p, int width, int height)
        {
            if (width <= 0 || height <= 0 || (width & (width - 1)) != 0 || (height & (height - 1)) != 0)
                throw new ArgumentException($"procedural texture size must be a power of two, got {width}x{height}");
            Width = width; Height = height;
            Indices = new byte[width * height];
            UBits = Log2(width); VBits = Log2(height);
            // Fire.dll!0x77b0 UFractalTexture::PostLoad: UMask = USize-1, VMask = VSize-1.
            UMask = width - 1; VMask = height - 1;
            MinFrameRate = p?.GetFloat("MinFrameRate") ?? 0f;
            MaxFrameRate = p?.GetFloat("MaxFrameRate") ?? 0f;
        }

        /// <summary>
        /// Builds the simulation for a Fire.dll texture. <paramref name="sourceIndices"/> = P8 mip 0 of the
        /// SourceTexture (Wet/Ice; may be null), <paramref name="glassIndices"/> = IceTexture GlassTexture mip 0.
        /// Returns null for kinds Fire.dll does not animate (None/Scripted/Fractal/Water base).
        /// </summary>
        public static ProceduralEngine Create(ProceduralTexture p, int width, int height,
            byte[] sourceIndices, int sourceW, int sourceH,
            byte[] glassIndices = null, int glassW = 0, int glassH = 0)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            ProceduralEngine e;
            switch (p.Kind)
            {
                case ProceduralKind.Fire: e = new FireEngine(p, width, height); break;
                case ProceduralKind.Wet: e = new WetEngine(p, width, height, sourceIndices, sourceW, sourceH); break;
                case ProceduralKind.Wave: e = new WaveEngine(p, width, height); break;
                case ProceduralKind.Ice:
                    e = new IceEngine(p, width, height, sourceIndices, sourceW, sourceH, glassIndices, glassW, glassH);
                    break;
                default: return null;
            }
            e.Prime(p.GetInt("PrimeCount"));
            return e;
        }

        /// <summary>Engine.dll!0x1216c0 UTexture::Prime: run PrimeCount steps up front.</summary>
        public void Prime(int primeCount)
        {
            for (int i = 0; i < primeCount; i++) Step();
        }

        /// <summary>
        /// Advance by <paramref name="deltaSeconds"/> of real time (call once per rendered frame).
        /// Engine.dll!0x121470 UTexture::Tick; MaxFrameRate == 0 uses the fixed <see cref="PerFrameRate"/>.
        /// </summary>
        public virtual void Tick(float deltaSeconds)
        {
            if (deltaSeconds <= 0f) return;
            if (MaxFrameRate == 0f)
            {
                // Original: one ConstantTimeTick per rendered frame. Remake: fixed rate (see header).
                float step = 1f / PerFrameRate;
                Accumulator += deltaSeconds;
                int guard = 0;
                while (Accumulator >= step && guard++ < 8) { Accumulator -= step; Step(); }
                if (Accumulator > step) Accumulator = 0f; // drop backlog after a hitch
                return;
            }
            float maxRate = MaxFrameRate < 0.1f ? 0.1f : MaxFrameRate >= 100f ? 100f : MaxFrameRate;
            float minRate = MinFrameRate < 0.1f ? 0.1f : MinFrameRate >= 100f ? 100f : MinFrameRate;
            float minTime = 1f / maxRate, maxTime = 1f / minRate;
            Accumulator += deltaSeconds;
            if (Accumulator < minTime) return;
            if (Accumulator < maxTime) { Step(); Accumulator = 0f; return; }
            Step();
            Accumulator -= maxTime;
            if (Accumulator > maxTime) Accumulator = maxTime;
        }

        /// <summary>One ConstantTimeTick of the original.</summary>
        public void Step()
        {
            StepCount++;
            ConstantTimeTick();
        }

        protected abstract void ConstantTimeTick();

        static int Log2(int v) { int b = 0; while ((1 << b) < v) b++; return b; }

        protected static int Clamp255(int v) => v < 0 ? 0 : v > 255 ? 255 : v;
    }

    /// <summary>
    /// Fire.dll's global "fast random" generator: a 256-byte table read as dwords. Each call reads the dword at
    /// (index+0x80)&amp;0xfc, advances index by 4 (&amp;0xfc) and XORs the value into the dword at the new index.
    /// Inlined everywhere in Fire.dll!0x25e0 RedrawSparks / Fire.dll!0x6440 WaterRedrawDrops; table init
    /// Fire.dll!0x1050 (512 bytes of appRand(), index 0). One instance is shared by every texture, as in the
    /// original. **Uncertain**: appRand() = MSVC rand(); the seed (srand) is assumed to be 1.
    /// </summary>
    public static class FireRandom
    {
        static readonly byte[] Table = new byte[512];
        static int _index;

        static FireRandom() => Reset(1);

        /// <summary>Re-seed (tests). MSVC rand(): s = s*214013 + 2531011; return (s &gt;&gt; 16) &amp; 0x7fff.</summary>
        public static void Reset(uint seed)
        {
            uint s = seed;
            for (int i = 0; i < Table.Length; i++)
            {
                s = unchecked(s * 214013u + 2531011u);
                Table[i] = (byte)((s >> 16) & 0x7fff);
            }
            _index = 0;
        }

        public static uint Next()
        {
            int src = (_index + 0x80) & 0xfc;
            _index = (_index + 4) & 0xfc;
            uint v = BitConverter.ToUInt32(Table, src);
            uint d = BitConverter.ToUInt32(Table, _index) ^ v;
            Table[_index] = (byte)d; Table[_index + 1] = (byte)(d >> 8);
            Table[_index + 2] = (byte)(d >> 16); Table[_index + 3] = (byte)(d >> 24);
            return v;
        }
    }

    /// <summary>
    /// Fire.dll!0x1050 sine tables (256 entries per turn): Sin = round(sin*127.5 + 127.45) (x87 round-to-even),
    /// SinBright = min(Sin + 0x20, 255), SinCentered = (byte)(Sin + 0x80) (read as signed char by its users).
    /// </summary>
    public static class FireTables
    {
        public static readonly byte[] Sin = new byte[256];
        public static readonly byte[] SinBright = new byte[256];
        public static readonly byte[] SinCentered = new byte[256];

        static FireTables()
        {
            for (int i = 0; i < 256; i++)
            {
                double s = Math.Sin((float)i * 0.00390625f * 6.2831855f);
                Sin[i] = (byte)(int)Math.Round((float)(s * 127.5 + 127.44999694824219), MidpointRounding.ToEven);
            }
            for (int i = 0; i < 256; i++)
            {
                int v = Sin[i] + 0x20;
                SinBright[i] = (byte)(v > 0xfe ? 0xff : v);
                SinCentered[i] = (byte)(Sin[i] + 0x80);
            }
        }
    }
}
