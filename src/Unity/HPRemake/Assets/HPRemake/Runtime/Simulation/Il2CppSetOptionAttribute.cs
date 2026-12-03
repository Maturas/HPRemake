using System;

namespace Unity.IL2CPP.CompilerServices
{
    // PERF round 3: IL2CPP recognises this attribute by its full name (the copy shipped with Unity at
    // Editor\Data\il2cpp\Il2CppSetOptionAttribute.cs). Used only on code whose indices are checked by the code itself
    // (ByteWriter's Raw writers after Reserve, ByteReader after Need); no effect on Mono or .NET.
    internal enum Option
    {
        NullChecks = 1,
        ArrayBoundsChecks = 2,
        DivideByZeroChecks = 3,
    }

    [AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Struct | AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Delegate, Inherited = false, AllowMultiple = true)]
    internal class Il2CppSetOptionAttribute : Attribute
    {
        public Option Option { get; private set; }
        public object Value { get; private set; }

        public Il2CppSetOptionAttribute(Option option, object value)
        {
            Option = option;
            Value = value;
        }
    }
}
