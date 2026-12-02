using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>
    /// Source of effective class defaults (merged down the class chain) for properties an actor does not
    /// override. Values are float, int, byte, bool, string (names and object paths "Pkg.Group.Name"),
    /// <see cref="Vec3"/> or <see cref="Rotator"/>. The typed defaults decoder of the Script area is meant to
    /// implement this; until then <see cref="StockActorDefaults"/> supplies the Engine.Actor/Engine.Light values.
    /// </summary>
    public interface IActorDefaults
    {
        bool TryGetDefault(PlacedActor actor, string property, out object value);
    }

    /// <summary>
    /// Fallback defaults: Engine.Actor and Engine.Light defaults as decoded from HP1 Engine.u by
    /// tools/hp1/defaults.py (work/hp1/defaults/Engine/Actor.txt, Light.txt). Subclass overrides (e.g. a
    /// decoration's Mesh or CollisionRadius) are NOT known here — that needs the typed decoder.
    /// </summary>
    public sealed class StockActorDefaults : IActorDefaults
    {
        readonly ClassChains _chains;

        // Engine.Actor.default.* (Engine.u, defaults_offset 66068)
        static readonly Dictionary<string, object> Actor = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["DrawScale"] = 1.0f,
            ["CollisionRadius"] = 22.0f,
            ["CollisionHeight"] = 22.0f,
            ["bHidden"] = false,
            ["DrawType"] = (byte)1, // DT_Sprite
            ["Style"] = (byte)1,    // STY_Normal
            ["Texture"] = "Engine.S_Actor",
            ["LightType"] = (byte)0,
            ["LightEffect"] = (byte)0,
            ["LightBrightness"] = (byte)0,
            ["LightHue"] = (byte)0,
            ["LightSaturation"] = (byte)0,
            ["LightRadius"] = (byte)0,
        };

        // Engine.Light.default.* (Engine.u, defaults_offset 110857), on top of Actor
        static readonly Dictionary<string, object> Light = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["bHidden"] = true,
            ["Texture"] = "Engine.S_Light",
            ["CollisionRadius"] = 24.0f,
            ["CollisionHeight"] = 24.0f,
            ["LightType"] = (byte)1, // LT_Steady
            ["LightBrightness"] = (byte)64,
            ["LightSaturation"] = (byte)255,
            ["LightRadius"] = (byte)64,
        };

        public StockActorDefaults(ClassChains chains) { _chains = chains; }

        public bool TryGetDefault(PlacedActor actor, string property, out object value)
        {
            if (_chains != null && _chains.IsA(actor.Package, actor.Export.ClassRef, "Light") && Light.TryGetValue(property, out value))
                return true;
            return Actor.TryGetValue(property, out value);
        }
    }

    /// <summary>Value names of the Engine.Actor enums used by <see cref="ActorInfo"/>, read from Engine.u.</summary>
    public sealed class ActorEnums
    {
        public string[] LightType, LightEffect, DrawType, Style;

        public static ActorEnums Load(PackageSet set) => new ActorEnums
        {
            LightType = EnumNames.Read(set, "Engine", "Actor.ELightType"),
            LightEffect = EnumNames.Read(set, "Engine", "Actor.ELightEffect"),
            DrawType = EnumNames.Read(set, "Engine", "Actor.EDrawType"),
            Style = EnumNames.Read(set, "Engine", "Actor.ERenderStyle"),
        };
    }

    /// <summary>
    /// Common actor properties with defaults applied: the instance tag if present, else the class default
    /// from <see cref="IActorDefaults"/>, else the engine's zero value. <see cref="Explicit"/> lists which
    /// properties the instance sets itself.
    /// </summary>
    public sealed class ActorInfo
    {
        public string Name, ClassName;
        public Vec3 Location;
        public Rotator Rotation;
        public float DrawScale;
        /// <summary>
        /// Tag. ULevel::SpawnActor sets it to the class name, so placed actors normally save it; when the tag is
        /// absent the loaded value is the class default (None for Actor), e.g. Lev3_Dungeon CutScene6.
        /// </summary>
        public string Tag;
        public string Event;
        /// <summary>Editor groups, comma separated (a name property).</summary>
        public string Group;
        public float CollisionRadius, CollisionHeight;
        public bool bHidden;
        public byte DrawType, Style;
        /// <summary>Object paths "Package.Group.Name" (null = None).</summary>
        public string Mesh, Texture, Skin;
        public byte LightType, LightEffect, LightBrightness, LightHue, LightSaturation, LightRadius;
        public readonly HashSet<string> Explicit = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool IsLight => LightType != 0;

        public static ActorInfo From(PlacedActor a, IActorDefaults defaults = null)
        {
            var p = a.Properties;
            var info = new ActorInfo { Name = a.Name, ClassName = a.ClassName };
            object d;

            if (p != null && p.TryGetVector("Location", out var x, out var y, out var z)) { info.Location = new Vec3(x, y, z); info.Explicit.Add("Location"); }
            if (p != null && p.TryGetRotator("Rotation", out var pi, out var ya, out var ro)) { info.Rotation = new Rotator(pi, ya, ro); info.Explicit.Add("Rotation"); }

            info.DrawScale = Float(a, defaults, info, "DrawScale", 1f);
            info.CollisionRadius = Float(a, defaults, info, "CollisionRadius", 0f);
            info.CollisionHeight = Float(a, defaults, info, "CollisionHeight", 0f);
            info.Tag = NameProp(a, defaults, info, "Tag", "None");
            info.Event = NameProp(a, defaults, info, "Event", "None");
            info.Group = NameProp(a, defaults, info, "Group", "None");

            if (p != null && p.Has("bHidden")) { info.bHidden = p.GetBool("bHidden"); info.Explicit.Add("bHidden"); }
            else info.bHidden = defaults != null && defaults.TryGetDefault(a, "bHidden", out d) && d is bool b && b;

            info.DrawType = Byte(a, defaults, info, "DrawType");
            info.Style = Byte(a, defaults, info, "Style");
            info.Mesh = Obj(a, defaults, info, "Mesh");
            info.Texture = Obj(a, defaults, info, "Texture");
            info.Skin = Obj(a, defaults, info, "Skin");
            info.LightType = Byte(a, defaults, info, "LightType");
            info.LightEffect = Byte(a, defaults, info, "LightEffect");
            info.LightBrightness = Byte(a, defaults, info, "LightBrightness");
            info.LightHue = Byte(a, defaults, info, "LightHue");
            info.LightSaturation = Byte(a, defaults, info, "LightSaturation");
            info.LightRadius = Byte(a, defaults, info, "LightRadius");
            return info;
        }

        static float Float(PlacedActor a, IActorDefaults defs, ActorInfo info, string prop, float zero)
        {
            if (a.Properties != null && a.Properties.Has(prop)) { info.Explicit.Add(prop); return a.Properties.GetFloat(prop); }
            if (defs != null && defs.TryGetDefault(a, prop, out var d) && d is float f) return f;
            return zero;
        }

        static byte Byte(PlacedActor a, IActorDefaults defs, ActorInfo info, string prop)
        {
            if (a.Properties != null && a.Properties.Has(prop)) { info.Explicit.Add(prop); return a.Properties.GetByte(prop); }
            if (defs != null && defs.TryGetDefault(a, prop, out var d))
            {
                if (d is byte b) return b;
                if (d is int i) return (byte)i;
            }
            return 0;
        }

        static string NameProp(PlacedActor a, IActorDefaults defs, ActorInfo info, string prop, string zero)
        {
            if (a.Properties != null && a.Properties.Has(prop)) { info.Explicit.Add(prop); return a.Properties.GetName(prop); }
            if (defs != null && defs.TryGetDefault(a, prop, out var d) && d is string s) return s;
            return zero;
        }

        static string Obj(PlacedActor a, IActorDefaults defs, ActorInfo info, string prop)
        {
            if (a.Properties != null && a.Properties.Has(prop))
            {
                info.Explicit.Add(prop);
                return LevelMap.RefPathOf(a.Package, a.Properties.GetObject(prop));
            }
            if (defs != null && defs.TryGetDefault(a, prop, out var d) && d is string s) return s;
            return null;
        }
    }
}
