using System;
using System.Collections.Generic;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace Unreal.Formats.Levels.Lighting
{
    /// <summary>
    /// <see cref="IActorDefaults"/> over the typed class defaults of the script packages (<see cref="ClassRegistry"/>):
    /// the effective default of a property for the actor's own class (merged down its chain). Thread-safe cache.
    /// </summary>
    public sealed class ScriptActorDefaults : IActorDefaults
    {
        readonly ClassRegistry _reg;
        readonly Dictionary<string, ClassDefaults> _cache = new Dictionary<string, ClassDefaults>(StringComparer.OrdinalIgnoreCase);

        public ScriptActorDefaults(ClassRegistry registry) { _reg = registry; }

        public ClassRegistry Registry => _reg;

        ClassDefaults Defaults(PlacedActor a)
        {
            string key = a.ClassName;
            lock (_cache)
                if (_cache.TryGetValue(key, out var d)) return d;
            var cls = _reg.ClassOf(a.Package, a.Export);
            var res = cls != null ? _reg.GetDefaults(cls) : null;
            lock (_cache) _cache[key] = res;
            return res;
        }

        /// <summary>True when the actor's class chain contains <paramref name="className"/>.</summary>
        public bool IsA(PlacedActor a, string className)
        {
            var cls = _reg.ClassOf(a.Package, a.Export);
            return cls != null && cls.IsA(className);
        }

        public bool TryGetDefault(PlacedActor actor, string property, out object value)
        {
            value = null;
            var d = Defaults(actor);
            var v = d?[property];
            if (v == null) return false;
            switch (v)
            {
                case ByteValue b: value = b.Value; return true;
                case IntValue i: value = i.Value; return true;
                case BoolValue bo: value = bo.Value; return true;
                case FloatValue f: value = f.Value; return true;
                case NameValue n: value = n.Value; return true;
                case ObjectValue o: value = o.IsNone ? null : o.Path; return true;
                case StructValue s when string.Equals(s.StructName, "Vector", StringComparison.OrdinalIgnoreCase):
                    value = new Vec3(F(s.Get("X")), F(s.Get("Y")), F(s.Get("Z"))); return true;
                case StructValue s when string.Equals(s.StructName, "Rotator", StringComparison.OrdinalIgnoreCase):
                    value = new Rotator(I(s.Get("Pitch")), I(s.Get("Yaw")), I(s.Get("Roll"))); return true;
            }
            return false;
        }

        static float F(PropertyValue v) => v is FloatValue f ? f.Value : 0f;
        static int I(PropertyValue v) => v is IntValue i ? i.Value : 0;
    }

    /// <summary>Instance-or-default property access for a placed actor (instance tag first, then class default, then 0).</summary>
    public readonly struct ActorProps
    {
        public readonly PlacedActor Actor;
        readonly IActorDefaults _defs;

        public ActorProps(PlacedActor actor, IActorDefaults defaults) { Actor = actor; _defs = defaults; }

        bool Def(string name, out object v)
        {
            v = null;
            return _defs != null && _defs.TryGetDefault(Actor, name, out v);
        }

        public byte Byte(string name, byte zero = 0)
        {
            var p = Actor.Properties;
            if (p != null && p.Has(name)) return p.GetByte(name);
            if (Def(name, out var d)) { if (d is byte b) return b; if (d is int i) return (byte)i; }
            return zero;
        }

        public float Float(string name, float zero = 0f)
        {
            var p = Actor.Properties;
            if (p != null && p.Has(name)) return p.GetFloat(name);
            if (Def(name, out var d) && d is float f) return f;
            return zero;
        }

        public bool Bool(string name, bool zero = false)
        {
            var p = Actor.Properties;
            if (p != null && p.Has(name)) return p.GetBool(name);
            if (Def(name, out var d) && d is bool b) return b;
            return zero;
        }

        public Vec3 Vector(string name)
        {
            var p = Actor.Properties;
            if (p != null && p.TryGetVector(name, out var x, out var y, out var z)) return new Vec3(x, y, z);
            if (Def(name, out var d) && d is Vec3 v) return v;
            return default;
        }

        public Rotator Rotator(string name)
        {
            var p = Actor.Properties;
            if (p != null && p.TryGetRotator(name, out var a, out var b, out var c)) return new Rotator(a, b, c);
            if (Def(name, out var d) && d is Rotator r) return r;
            return default;
        }
    }

    /// <summary>ELightType (Engine Actor.uc).</summary>
    public enum LightType : byte
    {
        None, Steady, Pulse, Blink, Flicker, Strobe, BackdropLight, SubtlePulse, TexturePaletteOnce, TexturePaletteLoop
    }

    /// <summary>ELightEffect (Engine Actor.uc).</summary>
    public enum LightEffect : byte
    {
        None, TorchWaver, FireWaver, WateryShimmer, Searchlight, SlowWave, FastWave, CloudCast, StaticSpot, Shock,
        Disco, Warp, Spotlight, NonIncidence, Shell, OmniBumpMap, Interference, Cylinder, Rotor, Unused
    }

    /// <summary>ELightSource, an HP1 addition to Actor (Actor.uc: LD_Point, LD_Plane, LD_Ambient; actor offset 0x1f4).</summary>
    public enum LightSourceKind : byte { Point, Plane, Ambient }

    /// <summary>
    /// How FLightManager treats a light on a surface (FLightInfo::Opt), set by AddLight (Render.dll!0x97a0):
    /// Static = baked into the cached base lightmap; Animated = static/no-delete light whose colour or spatial
    /// effect changes over time (re-merged every frame, illumination cached); Dynamic = movable light (no shadow
    /// mask, recomputed every frame); Skipped = not applied to lightmaps (LE_OmniBumpMap, LT_None, brightness 0).
    /// </summary>
    public enum LightOpt { Static = 0, Animated = 1, Dynamic = 2, Skipped = 3 }

    /// <summary>A light actor with every property the light manager reads (instance values over class defaults).</summary>
    public sealed class LightActor
    {
        /// <summary>Export reference in the map package (what Model.Lights stores).</summary>
        public int ObjectRef;
        public string Name, ClassName;
        public Vec3 Location;
        public Rotator Rotation;
        public float DrawScale = 1f;
        public LightType Type;
        public LightEffect Effect;
        public byte Brightness, Hue, Saturation, Radius, RadiusInner, Period, Phase, Cone;
        public byte VolumeBrightness, VolumeRadius, VolumeFog;
        public LightSourceKind Source;
        public bool bSpecialLit, bActorShadows, bCorona, bLensFlare, bDarkLight;
        public bool bStatic, bNoDelete, bDynamicLight, bMovable;

        /// <summary>
        /// AActor::WorldLightRadius (Engine.dll!0x11b9f0, HP1): max(DrawScale, 1) · (LightRadius + 1) · 25.
        /// (Stock UE1 has no DrawScale factor.)
        /// </summary>
        public float WorldRadius
        {
            get
            {
                double s = DrawScale < 1f ? 1.0 : DrawScale;
                return (float)(s * (Radius + 1) * 25.0);
            }
        }

        /// <summary>A copy placed at <paramref name="location"/> facing <paramref name="direction"/> (a mover brush's own frame, L60).</summary>
        public LightActor CloneAt(Vec3 location, Vec3 direction)
        {
            var c = (LightActor)MemberwiseClone();
            c.Location = location;
            double h = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
            c.Rotation = new Rotator((int)Math.Round(Math.Atan2(direction.Z, h) * 32768.0 / Math.PI),
                                     (int)Math.Round(Math.Atan2(direction.Y, direction.X) * 32768.0 / Math.PI), Rotation.Roll);
            return c;
        }

        /// <summary>Unit forward vector of Rotation (FRotator::Vector = (UnitCoords / Rotation).XAxis).</summary>
        public Vec3 Direction => RotatorVector(Rotation);

        public static Vec3 RotatorVector(Rotator r)
        {
            double p = r.Pitch * Math.PI / 32768.0, y = r.Yaw * Math.PI / 32768.0;
            return new Vec3((float)(Math.Cos(p) * Math.Cos(y)), (float)(Math.Cos(p) * Math.Sin(y)), (float)Math.Sin(p));
        }

        /// <summary>Spatial effect flags of the LightEffect table at Render.dll 0x38110 (3 dwords per effect).</summary>
        public static bool IsTimeVaryingSpatial(LightEffect e) =>
            e == LightEffect.Searchlight || e == LightEffect.SlowWave || e == LightEffect.FastWave || e == LightEffect.CloudCast ||
            e == LightEffect.Shock || e == LightEffect.Disco || e == LightEffect.Interference || e == LightEffect.Rotor;

        public static bool IsWaver(LightEffect e) =>
            e == LightEffect.TorchWaver || e == LightEffect.FireWaver || e == LightEffect.WateryShimmer;

        /// <summary>
        /// Opt of this light on a level-BSP surface (AddLight, Render.dll!0x97a0, with no surface actor and the
        /// viewport's "no dynamic lighting" switch off).
        /// </summary>
        public LightOpt Opt
        {
            get
            {
                if (Type == LightType.None || Brightness == 0) return LightOpt.Skipped;
                if (Effect == LightEffect.OmniBumpMap) return LightOpt.Skipped; // Opt 3 (bump-map only)
                if (!bDynamicLight && (bStatic || bNoDelete))
                {
                    bool steady = bStatic && Type == LightType.Steady && !IsTimeVaryingSpatial(Effect) && !IsWaver(Effect);
                    return steady ? LightOpt.Static : LightOpt.Animated;
                }
                return LightOpt.Dynamic;
            }
        }

        public static LightActor From(PlacedActor a, IActorDefaults defaults)
        {
            var p = new ActorProps(a, defaults);
            var l = new LightActor
            {
                ObjectRef = a.Export.Ref,
                Name = a.Name,
                ClassName = a.ClassName,
                Location = p.Vector("Location"),
                Rotation = p.Rotator("Rotation"),
                DrawScale = p.Float("DrawScale", 1f),
                Type = (LightType)p.Byte("LightType"),
                Effect = (LightEffect)p.Byte("LightEffect"),
                Brightness = p.Byte("LightBrightness"),
                Hue = p.Byte("LightHue"),
                Saturation = p.Byte("LightSaturation"),
                Radius = p.Byte("LightRadius"),
                RadiusInner = p.Byte("LightRadiusInner"),
                Period = p.Byte("LightPeriod"),
                Phase = p.Byte("LightPhase"),
                Cone = p.Byte("LightCone"),
                VolumeBrightness = p.Byte("VolumeBrightness"),
                VolumeRadius = p.Byte("VolumeRadius"),
                VolumeFog = p.Byte("VolumeFog"),
                Source = (LightSourceKind)p.Byte("LightSource"),
                bSpecialLit = p.Bool("bSpecialLit"),
                bActorShadows = p.Bool("bActorShadows"),
                bCorona = p.Bool("bCorona"),
                bLensFlare = p.Bool("bLensFlare"),
                bDarkLight = p.Bool("bDarkLight"),
                bStatic = p.Bool("bStatic"),
                bNoDelete = p.Bool("bNoDelete"),
                bDynamicLight = p.Bool("bDynamicLight"),
                bMovable = p.Bool("bMovable"),
            };
            return l;
        }

        public override string ToString() => $"{Name} ({ClassName}) {Type}/{Effect} B={Brightness} H={Hue} S={Saturation} R={Radius}/{RadiusInner}";
    }

    /// <summary>Zone lighting (AZoneInfo, HP1 offsets 0x2d0..0x2d2: AmbientBrightness, AmbientHue, AmbientSaturation).</summary>
    public sealed class ZoneLight
    {
        public int ZoneIndex;
        public string ActorName;
        public byte AmbientBrightness, AmbientHue, AmbientSaturation;
        public bool bFogZone;

        /// <summary>
        /// Base lightmap value of the zone ambient, per channel (R, G, B) in 7-bit lightmap units:
        /// clamp(round(FGetHSV(Hue, Sat, Bright)·0.25·256 - 0.5), 0, 255) (Render.dll!0x77e0, SetupForSurf).
        /// </summary>
        public void LightmapAmbient(out int r, out int g, out int b)
        {
            LightTables.HSV(AmbientHue, AmbientSaturation, AmbientBrightness, out var fr, out var fg, out var fb);
            r = Q(fr); g = Q(fg); b = Q(fb);
            static int Q(float c)
            {
                int v = LightTables.Fistp((float)(c * 0.25f * 256.0f) - 0.5);
                return v < 0 ? 0 : v > 254 ? 255 : v;
            }
        }

        public static ZoneLight From(PlacedActor a, IActorDefaults defaults, int zoneIndex)
        {
            var p = new ActorProps(a, defaults);
            return new ZoneLight
            {
                ZoneIndex = zoneIndex,
                ActorName = a.Name,
                AmbientBrightness = p.Byte("AmbientBrightness"),
                AmbientHue = p.Byte("AmbientHue"),
                AmbientSaturation = p.Byte("AmbientSaturation"),
                bFogZone = p.Bool("bFogZone"),
            };
        }
    }
}
