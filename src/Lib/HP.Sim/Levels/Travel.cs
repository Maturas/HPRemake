using System;
using System.Collections.Generic;
using System.Reflection;
using HP.Sim.Engine;
using Unreal.Formats.Script;

namespace HP.Sim.Levels
{
    /// <summary>
    /// UE1 level travel of the player's <c>travel</c> properties (moved from HP.Game.HP1.Hp1LevelFlow in H2.2 so HP2 shares
    /// it; the HP1 entry points forward here). HP2 carries its GState this way (<c>Engine.PlayerPawn.CurrentGameState</c> is
    /// a travel property).
    /// </summary>
    public static class Travel
    {
        /// <summary>
        /// UE1 travel with bItems (ULevel::GetTravelInfo / UGameEngine travel): the player pawn's <c>travel</c> properties
        /// (CPF_Travel, its script class and supers) that the C# class has as fields, by value (arrays cloned; actor
        /// references are not carried — HP1's Harry travels no inventory). The same rule as the Unity host's level flow.
        /// </summary>
        public static Dictionary<string, object> Capture(PlayerPawn p, ClassRegistry reg)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var sc = p == null || reg == null ? null : reg.FindClass(p.ClassName);
            if (sc == null) return d;
            foreach (var c in sc.Chain())
                foreach (var prop in c.Properties)
                {
                    if ((prop.Flags & PropertyFlagBits.Travel) == 0 || d.ContainsKey(prop.Name)) continue;
                    var f = FieldOf(p.GetType(), prop.Name);
                    if (f == null) continue;
                    // Actor references (Pawn.Weapon, SelectedItem) are never carried, None included: UE1 travels the
                    // inventory actors themselves and the reference resolves to the travelled wand; here the next map's
                    // Harry keeps the wand his PostBeginPlay made (a None Weapon from a dead Harry must not erase it).
                    if (typeof(Actor).IsAssignableFrom(f.FieldType)) continue;
                    var v = f.GetValue(p);
                    if (v is Actor) continue;
                    d[prop.Name] = v is Array a ? a.Clone() : v;
                }
            return d;
        }

        /// <summary>Sets captured travel properties on the pawn of the next level (fields of matching type only).</summary>
        public static void Apply(PlayerPawn p, Dictionary<string, object> values)
        {
            if (p == null || values == null) return;
            int defaultHealth = p.Health;   // the fresh pawn's Health = its class default (Default.Health)
            foreach (var kv in values)
            {
                var f = FieldOf(p.GetType(), kv.Key);
                if (f == null || f.IsInitOnly) continue;
                if (typeof(Actor).IsAssignableFrom(f.FieldType)) continue;   // see Capture
                var v = kv.Value is Array a ? a.Clone() : kv.Value;
                if (v == null ? f.FieldType.IsValueType : !f.FieldType.IsInstanceOfType(v)) continue;
                f.SetValue(p, v);
            }
            // Engine.PlayerPawn.TravelPostAccept: a pawn that travelled dead starts with its default Health.
            if (p.Health <= 0) p.Health = defaultHealth;
        }

        static FieldInfo FieldOf(Type t, string name)
        {
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
            {
                var f = c.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly | BindingFlags.IgnoreCase);
                if (f != null) return f;
            }
            return null;
        }

    }
}
