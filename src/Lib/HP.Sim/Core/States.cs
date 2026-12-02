using System;
using System.Collections.Generic;
using System.Reflection;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>Marks a nested class of an actor class as an UnrealScript <c>state</c> (docs/specs/sim-core.md §4).</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class StateAttribute : Attribute
    {
        /// <summary>State name if it differs from the C# type name.</summary>
        public string Name { get; set; }
        /// <summary>UnrealScript <c>auto state</c>.</summary>
        public bool Auto { get; set; }
    }

    /// <summary>
    /// Marks the nested "state base" class of an actor class: the type that declares one virtual per state-dispatched
    /// function of that class (docs/specs/sim-core.md §4). Every state node of the class derives from it.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class StateBaseAttribute : Attribute { }

    /// <summary>Field is not part of snapshots (caches, engine back-references).</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class NonSnapshotAttribute : Attribute { }

    /// <summary>
    /// One UnrealScript state as seen by one actor class (UE1 UState / FStateFrame.StateNode). Instances are
    /// stateless flyweights shared by all actors of the class; per-actor state lives in the actor's frame fields.
    /// The "no state" node of a class has <see cref="Name"/> = None.
    /// </summary>
    public abstract class StateNode
    {
        public const int Stop = -1;

        /// <summary>State name (None for the class's no-state node).</summary>
        public Name Name { get; internal set; }
        /// <summary>
        /// Super state: the parent class's same-named state (implicit when a subclass redeclares a state) or, for a
        /// wrapper node, the inherited node. Functions a node does not override forward here, then to the global body.
        /// </summary>
        public StateNode Super { get; internal set; }
        /// <summary>Actor class whose state table holds this node.</summary>
        public Type ActorClass { get; internal set; }
        public bool IsAuto { get; internal set; }

        /// <summary>
        /// Labels declared by this node's state code, index = program counter of the label (Begin is usually 0).
        /// Null when the node has no code of its own (labels are then searched in <see cref="Super"/>).
        /// </summary>
        public virtual string[] Labels => null;

        /// <summary>
        /// Runs state code from <paramref name="pc"/> until a latent function is called (return the resume pc) or the
        /// code ends (<see cref="Stop"/>). Written as a switch over pc, see docs/specs/sim-core.md §5.
        /// </summary>
        public virtual int Code(Actor self, int pc) => Stop;

        /// <summary>Finds the node (this or a super) that declares <paramref name="label"/> (UObject::GotoLabel, Core.dll!0x31de0).</summary>
        public StateNode FindLabel(Name label, out int pc)
        {
            for (var n = this; n != null; n = n.Super)
            {
                var labels = n.Labels;
                if (labels == null) continue;
                for (int i = 0; i < labels.Length; i++)
                    if (new Name(labels[i]) == label) { pc = i; return n; }
            }
            pc = Stop;
            return null;
        }

        public override string ToString() => $"{ActorClass?.Name}.{Name}";
    }

    /// <summary>
    /// State table per actor class (UE1 UClass state list + FindState). Built lazily by reflection from the nested
    /// [State]/[StateBase] classes, see docs/specs/sim-core.md §4 for the rules.
    /// </summary>
    public sealed class ClassStates
    {
        public Type ActorClass { get; private set; }
        public Type StateBaseType { get; private set; }
        public StateNode NullNode { get; private set; }
        public Name AutoState { get; private set; }
        readonly Dictionary<Name, StateNode> _states = new Dictionary<Name, StateNode>();

        public StateNode Find(Name name) => name.IsNone ? NullNode : (_states.TryGetValue(name, out var n) ? n : null);
        public IEnumerable<StateNode> All => _states.Values;

        static readonly Dictionary<Type, ClassStates> Cache = new Dictionary<Type, ClassStates>();
        static readonly object Lock = new object();

        public static ClassStates For(Type actorClass)
        {
            lock (Lock) return Build(actorClass);
        }

        static ClassStates Build(Type c)
        {
            if (Cache.TryGetValue(c, out var cs)) return cs;
            if (!typeof(Actor).IsAssignableFrom(c)) throw new ArgumentException($"{c} is not an Actor class");
            ClassStates parent = c == typeof(Actor) ? null : Build(c.BaseType);
            cs = new ClassStates { ActorClass = c };

            var nested = c.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            Type ownBase = null;
            var declared = new List<Type>();
            foreach (var t in nested)
            {
                if (!typeof(StateNode).IsAssignableFrom(t)) continue;
                if (t.GetCustomAttribute<StateBaseAttribute>(false) != null)
                {
                    if (ownBase != null) throw new InvalidOperationException($"{c.Name} declares two [StateBase] classes");
                    ownBase = t;
                }
                if (t.GetCustomAttribute<StateAttribute>(false) != null) declared.Add(t);
            }
            cs.StateBaseType = ownBase ?? parent?.StateBaseType;
            if (cs.StateBaseType == null) throw new InvalidOperationException($"{c.Name}: no [StateBase] in the class chain");
            if (ownBase != null && parent != null && !parent.StateBaseType.IsAssignableFrom(ownBase))
                throw new InvalidOperationException($"{c.Name}.{ownBase.Name} must derive from {parent.StateBaseType.FullName}");

            if (ownBase != null) cs.NullNode = NewNode(ownBase, c, Name.None, null);
            else cs.NullNode = parent.NullNode;
            cs.AutoState = parent?.AutoState ?? Name.None;

            // Inherited states (wrapped when this class adds a new state base so its dispatchers find the right type).
            if (parent != null)
                foreach (var kv in parent._states)
                    cs._states[kv.Key] = ownBase != null ? NewNode(ownBase, c, kv.Key, kv.Value, kv.Value.IsAuto) : kv.Value;

            // Declared states; a state whose C# base is another declared state ("state B extends A") is built after it.
            var built = new Dictionary<Type, StateNode>();
            foreach (var t in declared) BuildDeclared(t, c, cs, parent, declared, built);
            Cache[c] = cs;
            return cs;
        }

        static StateNode BuildDeclared(Type t, Type c, ClassStates cs, ClassStates parent, List<Type> declared, Dictionary<Type, StateNode> built)
        {
            if (built.TryGetValue(t, out var done)) return done;
            if (!cs.StateBaseType.IsAssignableFrom(t))
                throw new InvalidOperationException($"state {c.Name}.{t.Name} must derive from {cs.StateBaseType.FullName}");
            var attr = t.GetCustomAttribute<StateAttribute>(false);
            Name name = attr.Name ?? t.Name;
            StateNode super;
            if (declared.Contains(t.BaseType))
                super = BuildDeclared(t.BaseType, c, cs, parent, declared, built).Super; // C# inheritance stands for "extends"
            else
                super = parent?.Find(name);
            var node = NewNode(t, c, name, super, attr.Auto);
            built[t] = node;
            cs._states[name] = node;
            if (attr.Auto) cs.AutoState = name;
            return node;
        }

        static StateNode NewNode(Type t, Type actorClass, Name name, StateNode super, bool auto = false)
        {
            var n = (StateNode)Activator.CreateInstance(t, true);
            n.Name = name;
            n.Super = super;
            n.ActorClass = actorClass;
            n.IsAuto = auto;
            return n;
        }
    }
}
