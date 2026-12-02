using System;
using System.Collections.Generic;
using Unreal.Formats.Levels;
using Unreal.Formats.Script;

namespace HPRemake.Content
{
    /// <summary>
    /// Effective properties of a placed actor: the instance tag if the map stores one, else the class default merged
    /// down the class chain (ClassRegistry.GetDefaults) — what the object holds after loading (UObject construction
    /// from the class defaults, then the saved deltas).
    /// </summary>
    public sealed class ActorProps
    {
        public PlacedActor Actor { get; }
        public ScriptClass Class { get; }
        public TypedProperties Placed { get; }
        public ClassDefaults Defaults { get; }

        readonly IReadOnlyDictionary<string, EffectiveProperty> _defaultsIndex;

        public ActorProps(PlacedActor actor, ScriptClass cls, TypedProperties placed, ClassDefaults defaults,
                          IReadOnlyDictionary<string, EffectiveProperty> defaultsIndex = null)
        {
            Actor = actor;
            Class = cls;
            Placed = placed;
            Defaults = defaults;
            _defaultsIndex = defaultsIndex ?? IndexOf(defaults);
        }

        /// <summary>Case-insensitive key → effective default (ClassDefaults.FindEffective is a linear search).</summary>
        public static Dictionary<string, EffectiveProperty> IndexOf(ClassDefaults d)
        {
            var map = new Dictionary<string, EffectiveProperty>(StringComparer.OrdinalIgnoreCase);
            if (d != null) foreach (var e in d.Effective) map[e.Key] = e;
            return map;
        }

        public string Name => Actor.Name;
        public string ClassName => Actor.ClassName;

        public bool IsA(string className) => Class != null ? Class.IsA(className) : string.Equals(className, Actor.ClassName, StringComparison.OrdinalIgnoreCase);

        public PropertyValue Get(string name, int index = 0)
        {
            var p = Placed?.Find(name, index);
            if (p != null && p.Error == null) return p.Value;
            return _defaultsIndex.TryGetValue(index == 0 ? name : name + "[" + index + "]", out var e) ? e.Value : null;
        }

        public bool Has(string name, int index = 0) => Get(name, index) != null;
        public bool IsPlaced(string name, int index = 0) => Placed?.Find(name, index) != null;

        public float Float(string name, float def = 0f) => Get(name) is FloatValue f ? f.Value : Get(name) is IntValue i ? i.Value : def;
        public int Int(string name, int def = 0, int index = 0) => Get(name, index) is IntValue i ? i.Value : Get(name, index) is ByteValue b ? b.Value : def;
        public byte Byte(string name, byte def = 0, int index = 0) => Get(name, index) is ByteValue b ? b.Value : Get(name, index) is IntValue i ? (byte)i.Value : def;
        public bool Bool(string name, bool def = false) => Get(name) is BoolValue b ? b.Value : def;
        public string GetName(string name) => Get(name) is NameValue n ? n.Value : null;
        public string Enum(string name) => Get(name) is ByteValue b ? b.EnumName ?? b.Value.ToString() : null;

        /// <summary>Object/class reference as "Package.Group.Name" (null for None).</summary>
        public string Object(string name, int index = 0) => Get(name, index) is ObjectValue o && !o.IsNone ? o.Path : null;

        public Vec3 Vector(string name, int index = 0) => ToVec(Get(name, index));
        public Rotator Rotator(string name, int index = 0) => ToRot(Get(name, index));

        public static Vec3 ToVec(PropertyValue v) => v is StructValue s
            ? new Vec3(F(s.Get("X")), F(s.Get("Y")), F(s.Get("Z")))
            : new Vec3();

        public static Rotator ToRot(PropertyValue v) => v is StructValue s
            ? new Rotator(I(s.Get("Pitch")), I(s.Get("Yaw")), I(s.Get("Roll")))
            : new Rotator();

        static float F(PropertyValue v) => v is FloatValue f ? f.Value : v is IntValue i ? i.Value : 0f;
        static int I(PropertyValue v) => v is IntValue i ? i.Value : v is FloatValue f ? (int)f.Value : 0;

        public Vec3 Location => Vector("Location");
        public Rotator Rotation => Rotator("Rotation");
        public float DrawScale => Float("DrawScale", 1f);
        /// <summary>EDrawType (Engine Actor.uc): DT_None, DT_Sprite, DT_Mesh, DT_Brush, DT_RopeSprite, DT_VerticalSprite, DT_Terraform, DT_SpriteAnimOnce, DT_Particles.</summary>
        public byte DrawType => Byte("DrawType");
        /// <summary>ERenderStyle: STY_None, STY_Normal, STY_Masked, STY_Translucent, STY_Modulated.</summary>
        public byte Style => Byte("Style");
        public bool Hidden => Bool("bHidden");

        /// <summary>All decoded keys (placed + defaults) for the inspector, placed values first.</summary>
        public IEnumerable<KeyValuePair<string, string>> Describe()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Placed != null)
                foreach (var p in Placed.Items)
                {
                    seen.Add(p.Key);
                    yield return new KeyValuePair<string, string>(p.Key, (p.Value?.ToText() ?? "?") + (p.Error != null ? "  !" + p.Error : ""));
                }
            if (Defaults != null)
                foreach (var e in Defaults.Effective)
                    if (!seen.Contains(e.Key))
                        yield return new KeyValuePair<string, string>(e.Key, (e.Value?.ToText() ?? "?") + "   (default, " + e.SetBy?.Name + ")");
        }
    }
}
