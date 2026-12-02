namespace Unreal.Formats.Levels
{
    /// <summary>
    /// EPolyFlags (FBspSurf.PolyFlags / FPoly.PolyFlags). Bits 0-23 follow the declaration order of the surface
    /// bools in HP1 Engine.u Texture.uc (bInvisible, bMasked, bTransparent, ... bHighShadowDetail), which UE1 packs
    /// into UTexture::PolyFlags and ORs into the surfaces; where the stock UT poly-flag name differs it is given in
    /// the comment. AutoUPan 0x200, AutoVPan 0x400 and SmallWavy 0x2000 are also tested by Render.dll!0x251b0
    /// URender::DrawFrame next to PanU/PanV. Portal 0x04000000 is the UT value (**uncertain**: not traced in HP1
    /// code) and matches the data: zone portals in Lev_Tut1 carry Invisible|NotSolid|TwoSided|Portal = 0x04000109.
    /// </summary>
    public static class PolyFlags
    {
        public const uint Invisible = 0x00000001;
        public const uint Masked = 0x00000002;
        public const uint Translucent = 0x00000004;
        public const uint NotSolid = 0x00000008;
        public const uint Environment = 0x00000010;
        public const uint Semisolid = 0x00000020;
        public const uint Modulated = 0x00000040;
        public const uint FakeBackdrop = 0x00000080;
        public const uint TwoSided = 0x00000100;
        public const uint AutoUPan = 0x00000200;
        public const uint AutoVPan = 0x00000400;
        public const uint NoSmooth = 0x00000800;
        public const uint BigWavy = 0x00001000;
        public const uint SmallWavy = 0x00002000;
        public const uint WaterWavy = 0x00004000; // Texture.uc bWaterWavy; UT poly name PF_Flat
        public const uint LowShadowDetail = 0x00008000;
        public const uint NoMerge = 0x00010000;
        public const uint CloudWavy = 0x00020000;
        public const uint DirtyShadows = 0x00040000;
        public const uint HighLedge = 0x00080000; // Texture.uc bHighLedge; UT poly name PF_BrightCorners
        public const uint SpecialLit = 0x00100000;
        public const uint Gouraud = 0x00200000;
        public const uint Unlit = 0x00400000;
        public const uint HighShadowDetail = 0x00800000;
        public const uint Portal = 0x04000000;
        public const uint Mirrored = 0x08000000;

        static readonly (uint, string)[] Names =
        {
            (Invisible, "Invisible"), (Masked, "Masked"), (Translucent, "Translucent"), (NotSolid, "NotSolid"),
            (Environment, "Environment"), (Semisolid, "Semisolid"), (Modulated, "Modulated"), (FakeBackdrop, "FakeBackdrop"),
            (TwoSided, "TwoSided"), (AutoUPan, "AutoUPan"), (AutoVPan, "AutoVPan"), (NoSmooth, "NoSmooth"),
            (BigWavy, "BigWavy"), (SmallWavy, "SmallWavy"), (WaterWavy, "WaterWavy"), (LowShadowDetail, "LowShadowDetail"),
            (NoMerge, "NoMerge"), (CloudWavy, "CloudWavy"), (DirtyShadows, "DirtyShadows"), (HighLedge, "HighLedge"),
            (SpecialLit, "SpecialLit"), (Gouraud, "Gouraud"), (Unlit, "Unlit"), (HighShadowDetail, "HighShadowDetail"),
            (Portal, "Portal"), (Mirrored, "Mirrored"),
        };

        public static string Describe(uint flags)
        {
            if (flags == 0) return "";
            var sb = new System.Text.StringBuilder();
            uint known = 0;
            foreach (var (bit, name) in Names)
            {
                if ((flags & bit) == 0) continue;
                known |= bit;
                if (sb.Length > 0) sb.Append('|');
                sb.Append(name);
            }
            uint rest = flags & ~known;
            if (rest != 0) { if (sb.Length > 0) sb.Append('|'); sb.Append("0x").Append(rest.ToString("X")); }
            return sb.ToString();
        }

        /// <summary>Surfaces the renderer never draws (invisible brushes and zone portals).</summary>
        public static bool IsHidden(uint flags) => (flags & (Invisible | Portal)) != 0;
    }
}
