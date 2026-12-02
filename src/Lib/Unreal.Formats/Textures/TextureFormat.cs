namespace Unreal.Formats.Textures
{
    /// <summary>
    /// ETextureFormat byte values. 0..5 are shared by UE1 and UE2; 6..12 are UE2 only.
    /// HP1's Engine.u Bitmap.uc names 0..4 TEXF_P8, TEXF_RGB32, TEXF_RGB64, TEXF_DXT1, TEXF_RGB24
    /// (work/hp1/src/Engine/Bitmap.uc); HP1 data uses only P8 (all base mips) and DXT1 (30 CompMips),
    /// docs/analysis/HP1.md §3 / assets_summary.txt. The UE2 names follow tools/hp3/textures.py.
    /// </summary>
    public enum TextureFormat : byte
    {
        P8 = 0,
        /// <summary>UE2 RGBA7; HP1 Bitmap.uc calls value 1 TEXF_RGB32 (never used in HP1).</summary>
        RGBA7 = 1,
        /// <summary>UE2 RGB16; HP1 Bitmap.uc calls value 2 TEXF_RGB64 (never used in HP1).</summary>
        RGB16 = 2,
        DXT1 = 3,
        /// <summary>24-bit B,G,R in memory (HP1 Bitmap.uc: TEXF_RGB24).</summary>
        RGB8 = 4,
        /// <summary>32-bit B,G,R,A in memory (UE2; tools/hp3/textures.py, docs/analysis/HP3.md).</summary>
        RGBA8 = 5,
        NoData = 6,
        DXT3 = 7,
        DXT5 = 8,
        L8 = 9,
        G16 = 10,
        RRRGGGBBB = 11,
        CxV8U8 = 12,
    }
}
