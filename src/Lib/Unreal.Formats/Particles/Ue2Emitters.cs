using System;
using System.Collections.Generic;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Script;

namespace Unreal.Formats.Particles
{
    /// <summary>A UE2 Range (Min, Max).</summary>
    public struct Ue2Range
    {
        public float Min, Max;
        public Ue2Range(float min, float max) { Min = min; Max = max; }
    }

    /// <summary>A UE2 RangeVector (X, Y, Z ranges).</summary>
    public struct Ue2RangeVector
    {
        public Ue2Range X, Y, Z;
        public Ue2RangeVector(float min, float max) { X = Y = Z = new Ue2Range(min, max); }
    }

    /// <summary>One key of ParticleEmitter.ColorScale (RelativeTime 0..1, Color BGRA bytes as RGBA floats 0..1).</summary>
    public struct Ue2ColorKey { public float Time; public float R, G, B, A; }

    /// <summary>One key of ParticleEmitter.SizeScale (RelativeTime 0..1, RelativeSize).</summary>
    public struct Ue2SizeKey { public float Time, Size; }

    /// <summary>
    /// The data of one UE2 Engine.SpriteEmitter sub-object (HP3 Engine.u ParticleEmitter/SpriteEmitter; defaults from
    /// ParticleEmitter.defaultproperties) the presentation needs to spawn and draw its particles. Only the properties
    /// HP3's spell and level emitters set are read; unread ones keep the engine default.
    /// </summary>
    public sealed class Ue2SpriteEmitterDef
    {
        public string Path;
        public string ClassName;
        public int MaxParticles = 10;
        public float ParticlesPerSecond, InitialParticlesPerSecond;
        public bool AutomaticInitialSpawning = true, RespawnDeadParticles = true, Disabled;
        public Ue2Range LifetimeRange = new Ue2Range(4, 4);
        public Ue2Range InitialDelayRange;
        public float StartLocationOffsetX, StartLocationOffsetY, StartLocationOffsetZ;
        public Ue2RangeVector StartLocationRange;
        /// <summary>EParticleStartLocationShape: 0 box, 1 sphere, 2 polar.</summary>
        public byte StartLocationShape;
        public Ue2Range SphereRadiusRange;
        public Ue2RangeVector StartLocationPolarRange;
        public Ue2RangeVector StartVelocityRange;
        public Ue2RangeVector VelocityLossRange;
        public float AccelerationX, AccelerationY, AccelerationZ;
        public Ue2RangeVector StartSizeRange = new Ue2RangeVector(100, 100);
        public bool UniformSize;
        public bool UseSizeScale, UseRegularSizeScale = true;
        public List<Ue2SizeKey> SizeScale = new List<Ue2SizeKey>();
        public float SizeScaleRepeats;
        public bool UseColorScale;
        public List<Ue2ColorKey> ColorScale = new List<Ue2ColorKey>();
        public float ColorScaleRepeats;
        public Ue2RangeVector ColorMultiplierRange = new Ue2RangeVector(1, 1);
        public float Opacity = 1f;
        public bool FadeOut, FadeIn;
        public float FadeOutStartTime, FadeInEndTime;
        public bool SpinParticles;
        public Ue2RangeVector StartSpinRange, SpinsPerSecondRange;
        public float SpinCCWorCWX = 0.5f;
        /// <summary>EParticleCoordinateSystem: 0 independent, 1 relative (particles move with the actor), 2 absolute.</summary>
        public byte CoordinateSystem;
        /// <summary>EParticleDrawStyle: 0 regular, 1 alpha blend, 2 modulated, 3 translucent, 4 alpha-modulate, 5 darken, 6 brighten.</summary>
        public byte DrawStyle = 3;
        public string Texture = "Engine.S_Emitter";
        public int TextureUSubdivisions, TextureVSubdivisions;
        public bool UseRandomSubdivision;
        public int SubdivisionStart, SubdivisionEnd;
        public bool ZTest = true, ZWrite, AlphaTest = true;
        public int AlphaRef;
        public bool UseRevolution;
        public Ue2RangeVector RevolutionsPerSecondRange;

        public override string ToString() => $"{ClassName} {Path} max {MaxParticles} pps {ParticlesPerSecond}/{InitialParticlesPerSecond} life {LifetimeRange.Min}..{LifetimeRange.Max} tex {Texture} style {DrawStyle}";
    }

    /// <summary>
    /// Reads UE2 emitter definitions (H3.4): an Engine.Emitter's <c>Emitters</c> array of ParticleEmitter sub-objects,
    /// from a class's defaults (spawned effect actors, HGame.AloFlyEmitter → SpriteEmitter'HGame.AloFlyEmitter.SpriteEmitter11')
    /// or a placed actor's own properties (map emitters). Non-sprite emitters (MeshEmitter, BeamEmitter, SparkEmitter)
    /// are skipped. Engine-free.
    /// </summary>
    public static class Ue2EmitterReader
    {
        /// <summary>The sprite emitters of class <paramref name="className"/>'s defaults (its own or the nearest
        /// superclass's Emitters); empty when the class has none.</summary>
        public static List<Ue2SpriteEmitterDef> ForClass(ClassRegistry reg, string className)
        {
            var list = new List<Ue2SpriteEmitterDef>();
            var sc = reg?.FindClass(className);
            for (; sc != null; sc = sc.Super)
            {
                var defs = sc.Object?.Defaults;
                if (defs == null || !defs.Has("Emitters")) continue;
                ReadEmitters(reg.Packages, defs, list);
                break;
            }
            return list;
        }

        /// <summary>
        /// An object property of a class's defaults (the nearest class up the chain that sets it) as "Package.Path"
        /// (e.g. HGame.AlohomoraSpell's SpellIcon → "HGame.SpellFX.AlohomoraWet1"), null when none (H3.7: the spell
        /// symbol's texture).
        /// </summary>
        public static string ClassDefaultObject(ClassRegistry reg, string className, string property)
        {
            for (var sc = reg?.FindClass(className); sc != null; sc = sc.Super)
            {
                var defs = sc.Object?.Defaults;
                if (defs == null || !defs.Has(property)) continue;
                int r = defs.GetObject(property);
                return r != 0 && reg.Packages.Resolve(defs.Package, r, out var p, out var e) ? p.Name + "." + e.Path : null;
            }
            return null;
        }

        /// <summary>The sprite emitters named by an <c>Emitters</c> array property (class defaults or a placed actor).</summary>
        public static void ReadEmitters(PackageSet set, PropertyList props, List<Ue2SpriteEmitterDef> into)
        {
            var t = props.Find("Emitters");
            if (t == null) return;
            var r = props.ValueReader(t);
            int n = r.Index();
            for (int i = 0; i < n && r.Remaining > 0; i++)
            {
                int oref = r.Index();
                if (oref == 0 || !set.Resolve(props.Package, oref, out var p, out var e)) continue;
                if (!string.Equals(e.ClassName, "SpriteEmitter", StringComparison.OrdinalIgnoreCase)) continue;
                try { into.Add(Read(set, p, e)); } catch (Exception) { /* malformed sub-object: skipped */ }
            }
        }

        /// <summary>One SpriteEmitter sub-object.</summary>
        public static Ue2SpriteEmitterDef Read(PackageSet set, Package p, ExportEntry e)
        {
            var props = ObjectReader.ReadObject(p, e, out _);
            var d = new Ue2SpriteEmitterDef { Path = p.Name + "." + e.Path, ClassName = e.ClassName };
            foreach (var tg in props.Tags)
            {
                switch (tg.Name)
                {
                    case "MaxParticles": d.MaxParticles = props.GetInt(tg.Name); break;
                    case "ParticlesPerSecond": d.ParticlesPerSecond = props.GetFloat(tg.Name); break;
                    case "InitialParticlesPerSecond": d.InitialParticlesPerSecond = props.GetFloat(tg.Name); break;
                    case "AutomaticInitialSpawning": d.AutomaticInitialSpawning = tg.BoolValue; break;
                    case "RespawnDeadParticles": d.RespawnDeadParticles = tg.BoolValue; break;
                    case "Disabled": d.Disabled = tg.BoolValue; break;
                    case "LifetimeRange": d.LifetimeRange = Range(props, tg); break;
                    case "InitialDelayRange": d.InitialDelayRange = Range(props, tg); break;
                    case "StartLocationOffset": Vec(props, tg, out d.StartLocationOffsetX, out d.StartLocationOffsetY, out d.StartLocationOffsetZ); break;
                    case "StartLocationRange": d.StartLocationRange = RangeVec(props, tg); break;
                    case "StartLocationShape": d.StartLocationShape = props.GetByte(tg.Name); break;
                    case "SphereRadiusRange": d.SphereRadiusRange = Range(props, tg); break;
                    case "StartLocationPolarRange": d.StartLocationPolarRange = RangeVec(props, tg); break;
                    case "StartVelocityRange": d.StartVelocityRange = RangeVec(props, tg); break;
                    case "VelocityLossRange": d.VelocityLossRange = RangeVec(props, tg); break;
                    case "Acceleration": Vec(props, tg, out d.AccelerationX, out d.AccelerationY, out d.AccelerationZ); break;
                    case "StartSizeRange": d.StartSizeRange = RangeVec(props, tg); break;
                    case "UniformSize": d.UniformSize = tg.BoolValue; break;
                    case "UseSizeScale": d.UseSizeScale = tg.BoolValue; break;
                    case "UseRegularSizeScale": d.UseRegularSizeScale = tg.BoolValue; break;
                    case "SizeScaleRepeats": d.SizeScaleRepeats = props.GetFloat(tg.Name); break;
                    case "SizeScale":
                        foreach (var el in Elements(props, tg))
                            d.SizeScale.Add(new Ue2SizeKey { Time = el.GetFloat("RelativeTime"), Size = el.GetFloat("RelativeSize") });
                        break;
                    case "UseColorScale": d.UseColorScale = tg.BoolValue; break;
                    case "ColorScaleRepeats": d.ColorScaleRepeats = props.GetFloat(tg.Name); break;
                    case "ColorScale":
                        foreach (var el in Elements(props, tg))
                        {
                            var k = new Ue2ColorKey { Time = el.GetFloat("RelativeTime") };
                            var ct = el.Find("Color");
                            if (ct != null && ct.Size >= 4)
                            {
                                var cr = el.ValueReader(ct);
                                k.B = cr.U8() / 255f; k.G = cr.U8() / 255f; k.R = cr.U8() / 255f; k.A = cr.U8() / 255f;
                            }
                            d.ColorScale.Add(k);
                        }
                        break;
                    case "ColorMultiplierRange": d.ColorMultiplierRange = RangeVec(props, tg, 1f); break;
                    case "Opacity": d.Opacity = props.GetFloat(tg.Name); break;
                    case "FadeOut": d.FadeOut = tg.BoolValue; break;
                    case "FadeIn": d.FadeIn = tg.BoolValue; break;
                    case "FadeOutStartTime": d.FadeOutStartTime = props.GetFloat(tg.Name); break;
                    case "FadeInEndTime": d.FadeInEndTime = props.GetFloat(tg.Name); break;
                    case "SpinParticles": d.SpinParticles = tg.BoolValue; break;
                    case "StartSpinRange": d.StartSpinRange = RangeVec(props, tg); break;
                    case "SpinsPerSecondRange": d.SpinsPerSecondRange = RangeVec(props, tg); break;
                    case "SpinCCWorCW": Vec(props, tg, out d.SpinCCWorCWX, out _, out _); break;
                    case "CoordinateSystem": d.CoordinateSystem = props.GetByte(tg.Name); break;
                    case "DrawStyle": d.DrawStyle = props.GetByte(tg.Name); break;
                    case "Texture":
                        int tr = props.GetObject(tg.Name);
                        d.Texture = tr != 0 && set.Resolve(p, tr, out var tp, out var te) ? tp.Name + "." + te.Path : null;
                        break;
                    case "TextureUSubdivisions": d.TextureUSubdivisions = props.GetInt(tg.Name); break;
                    case "TextureVSubdivisions": d.TextureVSubdivisions = props.GetInt(tg.Name); break;
                    case "UseRandomSubdivision": d.UseRandomSubdivision = tg.BoolValue; break;
                    case "SubdivisionStart": d.SubdivisionStart = props.GetInt(tg.Name); break;
                    case "SubdivisionEnd": d.SubdivisionEnd = props.GetInt(tg.Name); break;
                    case "ZTest": d.ZTest = tg.BoolValue; break;
                    case "ZWrite": d.ZWrite = tg.BoolValue; break;
                    case "AlphaTest": d.AlphaTest = tg.BoolValue; break;
                    case "AlphaRef": d.AlphaRef = props.GetInt(tg.Name); break;
                    case "UseRevolution": d.UseRevolution = tg.BoolValue; break;
                    case "RevolutionsPerSecondRange": d.RevolutionsPerSecondRange = RangeVec(props, tg); break;
                }
            }
            return d;
        }

        static PropertyList Sub(PropertyList p, PropertyTag t) => ObjectReader.ReadProperties(p.Package, p.ValueReader(t));

        static Ue2Range Range(PropertyList p, PropertyTag t, float def = 0f)
        {
            var s = Sub(p, t);
            return new Ue2Range(s.GetFloat("Min", def), s.GetFloat("Max", def));
        }

        static Ue2RangeVector RangeVec(PropertyList p, PropertyTag t, float def = 0f)
        {
            var s = Sub(p, t);
            Ue2Range Axis(string n) { var a = s.Find(n); return a == null ? new Ue2Range(def, def) : Range(s, a, def); }
            return new Ue2RangeVector { X = Axis("X"), Y = Axis("Y"), Z = Axis("Z") };
        }

        /// <summary>A Vector struct (raw 12 bytes, or nested X/Y/Z tags).</summary>
        static void Vec(PropertyList p, PropertyTag t, out float x, out float y, out float z)
        {
            if (t.Size == 12)
            {
                var r = p.ValueReader(t);
                x = r.F32(); y = r.F32(); z = r.F32();
                return;
            }
            var s = Sub(p, t);
            x = s.GetFloat("X"); y = s.GetFloat("Y"); z = s.GetFloat("Z");
        }

        /// <summary>The elements of an array of tagged structs (compact count, then each element's tags).</summary>
        static IEnumerable<PropertyList> Elements(PropertyList p, PropertyTag t)
        {
            var r = p.ValueReader(t);
            int n = r.Index();
            for (int i = 0; i < n && r.Remaining > 0; i++) yield return ObjectReader.ReadProperties(p.Package, r);
        }
    }
}
