using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>How a UE2 material is drawn (H3.3 simplification of the UE2 material graph).</summary>
    public enum Ue2Blend : byte { Opaque, Masked, AlphaBlend, Translucent, Modulate, Invisible }

    /// <summary>A UE2 material reduced to one base texture and a blend (H3.3).</summary>
    public sealed class Ue2MaterialInfo
    {
        /// <summary>The material asked for ("Package.Group.Name").</summary>
        public string Material;
        /// <summary>The bitmap texture drawn ("Package.Group.Name"), null when none was found (constant colours, cubemaps).</summary>
        public string Texture;
        public Ue2Blend Blend;
        public bool TwoSided, Unlit;
        /// <summary>FinalBlend AlphaRef (0..255), Shader masked → 128.</summary>
        public byte AlphaRef = 128;
        /// <summary>TexPanner: UV units per second (PanDirection·PanRate, **uncertain** scale), 0 otherwise.</summary>
        public float PanU, PanV;
        /// <summary>The first switch on the diffuse path, if one is present.</summary>
        public string SwitchPath;
        public int SwitchCount, SwitchInitialIndex;
        /// <summary>The material classes walked (Shader → FinalBlend → Texture …) for reports.</summary>
        public string Chain;
        public override string ToString() => $"{Material} → {Texture} {Blend}{(TwoSided ? " 2s" : "")}";
    }

    /// <summary>
    /// Reduces a UE2 material (HP3: Texture, Shader, FinalBlend, Combiner, TexModifier family, MaterialSwitch,
    /// MaterialSequence, MovieTexture …) to the texture and blend the remake draws — **Not the original
    /// (approximation, H3.3)**: UE2 renders the full material graph (specular/env maps, combiner ops, opacity
    /// textures); here the diffuse chain is followed and the outermost blend wins:
    /// • Shader: Diffuse; OutputBlending 0 Normal, 1 Masked, 2 Modulate, 3 Translucent, 4 Invisible, 5 Brighten
    ///   (translucent), 6 Darken (modulate); TwoSided; an Opacity texture → alpha blend.
    /// • FinalBlend: Material; FrameBufferBlending 0 Overwrite, 1 Modulate, 2 AlphaBlend, 3 AlphaModulate, 4 Translucent,
    ///   5 Darken, 6 Brighten, 7 Invisible; AlphaTest (+AlphaRef) → masked; TwoSided.
    /// • Combiner: Material1 (else Material2). Modifiers (TexPanner, TexRotator, TexScaler, TexOscillator, TexEnvMap,
    ///   TexCoordSource, TexMatrix, ColorModifier, OpacityModifier, TexPannerTriggered …): Material.
    /// • MaterialSwitch: Materials[Current]; MaterialSequence: the first item's Material.
    /// • Bitmap textures: bMasked → masked, bAlphaTexture → alpha blend, bTwoSided; FallbackMaterial when nothing else.
    /// </summary>
    public static class Ue2Materials
    {
        static readonly HashSet<string> NonBitmap = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Shader", "FinalBlend", "Combiner", "MaterialSwitch", "MaterialSequence", "Cubemap", "ConstantColor", "FadeColor", "ConstantMaterial", "TexCoordMaterial" };

        public static Ue2MaterialInfo Resolve(PackageSet set, Package pkg, int objRef)
        {
            if (objRef == 0) return null;
            if (!set.Resolve(pkg, objRef, out var p, out var e)) return new Ue2MaterialInfo { Material = pkg.ObjectPath(objRef) };
            return Resolve(set, p, e);
        }

        public static Ue2MaterialInfo Resolve(PackageSet set, string fullPath, IReadOnlyDictionary<string, int> switchStates = null)
        {
            if (string.IsNullOrEmpty(fullPath)) return null;
            if (!set.Resolve(fullPath, null, out var p, out var e)) return new Ue2MaterialInfo { Material = fullPath };
            return Resolve(set, p, e, switchStates);
        }

        public static Ue2MaterialInfo Resolve(PackageSet set, Package p, ExportEntry e, IReadOnlyDictionary<string, int> switchStates = null)
        {
            var info = new Ue2MaterialInfo { Material = p.Name + "." + e.Path };
            var chain = new System.Text.StringBuilder();
            var visited = new HashSet<ExportEntry>();
            bool blendSet = false, twoSet = false;
            for (int guard = 0; guard < 16 && e != null && visited.Add(e); guard++)
            {
                chain.Append(guard > 0 ? ">" : "").Append(e.ClassName);
                PropertyList props;
                try { props = ObjectReader.ReadObject(p, e, out _); }
                catch (UFormatException) { break; }
                string c = e.ClassName;
                int next = 0;
                if (c.Equals("Shader", StringComparison.OrdinalIgnoreCase))
                {
                    if (!blendSet && props.Has("OutputBlending"))
                    {
                        blendSet = true;
                        switch (props.GetByte("OutputBlending"))
                        {
                            case 1: info.Blend = Ue2Blend.Masked; break;
                            case 2: case 6: info.Blend = Ue2Blend.Modulate; break;
                            case 3: case 5: info.Blend = Ue2Blend.Translucent; break;
                            case 4: info.Blend = Ue2Blend.Invisible; break;
                        }
                    }
                    if (!blendSet && props.GetObject("Opacity") != 0) { blendSet = true; info.Blend = Ue2Blend.AlphaBlend; }
                    if (!twoSet && props.Has("TwoSided")) { twoSet = true; info.TwoSided = props.GetBool("TwoSided"); }
                    next = props.GetObject("Diffuse");
                    if (next == 0) next = props.GetObject("SelfIllumination");
                }
                else if (c.Equals("FinalBlend", StringComparison.OrdinalIgnoreCase))
                {
                    if (!blendSet)
                    {
                        blendSet = true;
                        switch (props.GetByte("FrameBufferBlending"))
                        {
                            case 1: case 5: info.Blend = Ue2Blend.Modulate; break;
                            case 2: case 3: info.Blend = Ue2Blend.AlphaBlend; break;
                            case 4: case 6: info.Blend = Ue2Blend.Translucent; break;
                            case 7: info.Blend = Ue2Blend.Invisible; break;
                            default: blendSet = false; break;
                        }
                        if (props.GetBool("AlphaTest"))
                        {
                            info.AlphaRef = props.GetByte("AlphaRef", 0);
                            if (info.Blend == Ue2Blend.Opaque || info.Blend == Ue2Blend.AlphaBlend) info.Blend = Ue2Blend.Masked;
                            blendSet = true;
                        }
                    }
                    if (!twoSet && props.Has("TwoSided")) { twoSet = true; info.TwoSided = props.GetBool("TwoSided"); }
                    next = props.GetObject("Material");
                }
                else if (c.Equals("Combiner", StringComparison.OrdinalIgnoreCase))
                {
                    next = props.GetObject("Material1");
                    if (next == 0) next = props.GetObject("Material2");
                }
                else if (c.Equals("MaterialSwitch", StringComparison.OrdinalIgnoreCase))
                {
                    string path = p.Name + "." + e.Path;
                    int initial = props.GetInt("Current");
                    int current = initial;
                    if (switchStates != null && switchStates.TryGetValue(path, out int selected))
                        current = selected;
                    next = SwitchMaterial(props, current, out int count);
                    if (info.SwitchPath == null && count > 0)
                    {
                        info.SwitchPath = path;
                        info.SwitchCount = count;
                        info.SwitchInitialIndex = initial >= 0 && initial < count ? initial : 0;
                    }
                }
                else if (c.Equals("MaterialSequence", StringComparison.OrdinalIgnoreCase))
                    next = SequenceMaterial(props);
                else if (props.Has("Material") && !Textures.Texture.IsTextureClass(c))
                {
                    if (c.StartsWith("TexPanner", StringComparison.OrdinalIgnoreCase) && info.PanU == 0f && info.PanV == 0f)
                    {
                        // PanDirection (rotator, default yaw 0 → +U) × PanRate (UV per second; **uncertain**).
                        float rate = props.GetFloat("PanRate", 0.1f);
                        // N2: UTexPanner::GetMatrix (stock UE2) translates by PanDirection.Vector()·PanRate·t — X → U,
                        // Y → V (the Express's window landscape, Dirt3Moving/GrassPan2/TreesPan/MountainPan…, pans
                        // along its own direction). Before, the direction was ignored (always +U).
                        if (props.TryGetRotator("PanDirection", out int pitch, out int yaw, out _))
                        {
                            double pr = pitch * Math.PI / 32768.0, y = yaw * Math.PI / 32768.0;
                            info.PanU = (float)(Math.Cos(pr) * Math.Cos(y) * rate);
                            info.PanV = (float)(Math.Cos(pr) * Math.Sin(y) * rate);
                        }
                        else info.PanU = rate;
                    }
                    next = props.GetObject("Material");
                }
                else if (Textures.Texture.IsTextureClass(c) && !NonBitmap.Contains(c))
                {
                    info.Texture = p.Name + "." + e.Path;
                    if (!blendSet)
                    {
                        if (props.GetBool("bAlphaTexture")) info.Blend = Ue2Blend.AlphaBlend;
                        else if (props.GetBool("bMasked")) info.Blend = Ue2Blend.Masked;
                    }
                    if (!twoSet && props.GetBool("bTwoSided")) info.TwoSided = true;
                    break;
                }
                if (next == 0) next = props.GetObject("FallbackMaterial");
                if (next == 0) break;
                if (!set.Resolve(p, next, out var np, out var ne)) break;
                p = np; e = ne;
            }
            info.Chain = chain.ToString();
            return info;
        }

        static int SwitchMaterial(PropertyList properties, int current, out int count)
        {
            count = 0;
            var materials = properties.Find("Materials");
            if (materials?.Type != PropertyType.Array) return 0;

            var reader = properties.ValueReader(materials);
            int length = reader.Index();
            if (length < 1 || length > reader.Remaining) return 0;
            count = length;
            if (current < 0 || current >= count) return 0;
            for (int i = 0; i < current; i++) reader.Index();
            return reader.Index();
        }

        static int SequenceMaterial(PropertyList properties)
        {
            var items = properties.Find("SequenceItems");
            if (items?.Type != PropertyType.Array) return 0;
            var reader = properties.ValueReader(items);
            int count = reader.Index();
            if (count < 1 || count > reader.Remaining) return 0;

            return ObjectReader.ReadProperties(properties.Package, reader).GetObject("Material");
        }
    }
}
