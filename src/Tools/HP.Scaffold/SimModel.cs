using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

namespace HP.Scaffold
{
    /// <summary>
    /// What HP.Sim already provides, read by reflection: ported Engine classes, their members, state bases
    /// (docs/specs/sim-core.md §4) and Engine enums/structs. The generator overrides these instead of redeclaring them.
    /// </summary>
    public sealed class SimModel
    {
        public readonly Assembly Assembly;
        public readonly Type ActorType;
        readonly Dictionary<string, Type> _engineClasses = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Type> _topTypes = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Whether members marked [HP.Sim.KwV79] (HP2-only engine additions) are visible. False for HP1: the HP1 scaffold
        /// must not see them (HP.Game.HP1/Generated stays independent of HP2 work); true for HP2 (H2.1).
        /// </summary>
        public readonly bool IncludeKwV79;

        /// <summary>
        /// Whether members marked [HP.Sim.Ue2] (the KW-UE2 engine layer, H3.1b) are visible: only for HP3, so HP1/HP2's
        /// Generated trees do not change when the UE2 layer grows.
        /// </summary>
        public readonly bool IncludeUe2;

        public SimModel(Assembly sim) : this(sim, false) { }

        public SimModel(Assembly sim, bool includeKwV79) : this(sim, includeKwV79, false) { }

        public SimModel(Assembly sim, bool includeKwV79, bool includeUe2)
        {
            Assembly = sim;
            IncludeKwV79 = includeKwV79;
            IncludeUe2 = includeUe2;
            ActorType = sim.GetType("HP.Sim.Engine.Actor", true);
            foreach (var t in sim.GetTypes())
            {
                if (t.IsNested || !t.IsPublic || !Visible(t)) continue;
                if (t.Namespace == "HP.Sim.Engine" && ActorType.IsAssignableFrom(t)) _engineClasses[t.Name] = t;
                if (t.Namespace == "HP.Sim.Engine" || t.Namespace == "HP.Sim") _topTypes[t.Name] = t;
            }
        }

        /// <summary>The ported HP.Sim class for an Engine script class, or null.</summary>
        public Type EngineClass(string name) => _engineClasses.TryGetValue(name, out var t) ? t : null;

        /// <summary>HP.Sim top-level enum or struct (HP.Sim / HP.Sim.Engine) by name.</summary>
        public Type TopType(string name, bool isEnum)
        {
            if (!_topTypes.TryGetValue(name, out var t)) return null;
            if (isEnum ? !t.IsEnum : !(t.IsValueType && !t.IsEnum)) return null;
            return t;
        }

        /// <summary>The model for one game: only HP2 sees the [KwV79] members (HP3 is UE2: its engine layer is separate,
        /// and HP.Game.HP3/Generated must not change when HP2 engine work lands).</summary>
        public SimModel ForGame(Unreal.Formats.Core.GameId game) =>
            (game == Unreal.Formats.Core.GameId.HP2) == IncludeKwV79 && (game == Unreal.Formats.Core.GameId.HP3) == IncludeUe2
                ? this : new SimModel(Assembly, game == Unreal.Formats.Core.GameId.HP2, game == Unreal.Formats.Core.GameId.HP3);

        bool Visible(MemberInfo m)
        {
            foreach (var a in m.GetCustomAttributes(false))
            {
                string n = a.GetType().Name;
                if (n == "KwV79Attribute" && !IncludeKwV79) return false;
                if (n == "Ue2Attribute" && !IncludeUe2) return false;
            }
            return true;
        }

        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        /// <summary>Nearest [StateBase] nested type in the class chain.</summary>
        public Type StateBaseOf(Type t)
        {
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
                foreach (var n in c.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (n.GetCustomAttributes(false).Any(a => a.GetType().Name == "StateBaseAttribute")) return n;
            return null;
        }

        public MethodInfo FindMethod(Type t, string name, bool ignoreCase = true)
        {
            var cmp = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
                foreach (var m in c.GetMethods(All | BindingFlags.DeclaredOnly))
                    if (string.Equals(m.Name, name, cmp) && !m.IsSpecialName && Visible(m)) return m;
            return null;
        }

        /// <summary>Any member (field, method, property, nested type) with this name in the chain.</summary>
        public bool HasMember(Type t, string name, bool ignoreCase = false)
        {
            var cmp = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
                foreach (var m in c.GetMembers(All | BindingFlags.DeclaredOnly))
                    if (string.Equals(m.Name, name, cmp) && Visible(m)) return true;
            return false;
        }

        public FieldInfo FindField(Type t, string name)
        {
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
            {
                var f = c.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly | BindingFlags.IgnoreCase);
                if (f != null && Visible(f)) return f;
            }
            return null;
        }

        public Type FindNested(Type t, string name)
        {
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
                foreach (var n in c.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase) && Visible(n)) return n;
            return null;
        }

        /// <summary>C# source name of a reflected type (global::-qualified, keywords for primitives).</summary>
        public static string CsName(Type t)
        {
            if (t == typeof(void)) return "void";
            if (t.IsByRef) return CsName(t.GetElementType());
            if (t == typeof(float)) return "float";
            if (t == typeof(int)) return "int";
            if (t == typeof(bool)) return "bool";
            if (t == typeof(byte)) return "byte";
            if (t == typeof(string)) return "string";
            if (t == typeof(object)) return "object";
            if (t == typeof(double)) return "double";
            if (t == typeof(uint)) return "uint";
            if (t.IsArray) return CsName(t.GetElementType()) + "[]";
            if (t.IsGenericType)
            {
                var def = t.GetGenericTypeDefinition();
                string n = def.FullName.Substring(0, def.FullName.IndexOf('`')).Replace('+', '.');
                return "global::" + n + "<" + string.Join(", ", t.GetGenericArguments().Select(CsName)) + ">";
            }
            return "global::" + t.FullName.Replace('+', '.');
        }
    }
}
