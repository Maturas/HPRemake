using System;
using System.Collections.Generic;
using Unreal.Formats.Core;
using Unreal.Formats.Script.Bytecode;

namespace Unreal.Formats.Script
{
    /// <summary>Kind of a UProperty export, from its class name ("IntProperty" → Int).</summary>
    public enum PropertyKind
    {
        Unknown = 0, Byte, Int, Bool, Float, Object, Name,
        /// <summary>UStringProperty: fixed-length string (not used by HP1 data).</summary>
        String,
        Class, Array, Struct,
        /// <summary>UStrProperty: dynamic FString.</summary>
        Str,
        Map, FixedArray,
        /// <summary>UE2 only (HP3 v129).</summary>
        Delegate,
    }

    /// <summary>
    /// Base of every script field export (UField). Fields are read by <see cref="ScriptObjectReader"/>.
    /// Object references (<see cref="SuperField"/>, <see cref="Next"/>, ...) are package-relative compact
    /// indices (&gt;0 export, &lt;0 import, 0 = None) of <see cref="Package"/>.
    /// </summary>
    public abstract class UField
    {
        public Package Package { get; internal set; }
        public ExportEntry Export { get; internal set; }
        public string Name => Export.Name;
        /// <summary>Export class name: "Class", "Function", "IntProperty", ...</summary>
        public string Kind => Export.ClassName;
        /// <summary>"Package.Outer.Name", e.g. "HarryPotter.mrsnorris.targeted".</summary>
        public string FullPath => Package.Name + "." + Export.Path;

        /// <summary>Leading tagged properties of non-class fields (normally just "None"; docs/analysis/HP1.md §3).</summary>
        public PropertyList LeadingProperties { get; internal set; }

        // Core.dll!0x1e65 UField::Serialize: SuperField(obj) Next(obj)
        public int SuperField { get; internal set; }
        public int Next { get; internal set; }

        public override string ToString() => $"{Kind} {FullPath}";
    }

    /// <summary>UConst: Value as source text (Core.dll!0x2ca80 UConst::Serialize).</summary>
    public sealed class UConst : UField
    {
        public string Value { get; internal set; }
    }

    /// <summary>UEnum: TArray&lt;FName&gt; (Core.dll!0x63b60 UEnum::Serialize).</summary>
    public sealed class UEnum : UField
    {
        public List<string> Names { get; } = new List<string>();
    }

    /// <summary>
    /// UStruct (also the base of UFunction/UState/UClass).
    /// Core.dll!0x2d15 UStruct::Serialize: ScriptText(obj) Children(obj) FriendlyName(name) [CppText(obj), UE2]
    /// Line(i32) TextPos(i32) ScriptSize(i32, in-memory size) + bytecode (Core.dll!0x2bdc0 UStruct::SerializeExpr).
    /// </summary>
    public class UStruct : UField
    {
        public int ScriptText { get; internal set; }
        public int Children { get; internal set; }
        public string FriendlyName { get; internal set; }
        /// <summary>UE2 (HP3 v129) only; 0 elsewhere. tools/hp3/hp3lib.py read_struct.</summary>
        public int CppText { get; internal set; }
        public int Line { get; internal set; }
        public int TextPos { get; internal set; }
        /// <summary>In-memory bytecode size (object/name refs count 4 bytes; on disk they are compact indices).</summary>
        public int ScriptSize { get; internal set; }
        /// <summary>Absolute file offset of the first bytecode byte.</summary>
        public int ScriptDiskOffset { get; internal set; }
        /// <summary>On-disk size of the bytecode (found by walking the token stream).</summary>
        public int ScriptDiskSize { get; internal set; }
        /// <summary>Top-level statements of the bytecode (each one expression tree); empty if ScriptSize is 0.</summary>
        public IReadOnlyList<Token> Script { get; internal set; } = Array.Empty<Token>();
    }

    /// <summary>
    /// UFunction tail (Core.dll!0x2c400 UFunction::Serialize): [ParmsSize u16, v&lt;64] iNative(u16)
    /// [NumParms u8, v&lt;64] OperPrecedence(u8) [ReturnValueOffset u16, v&lt;64] FunctionFlags(u32)
    /// [RepOffset(u16) if FUNC_Net].
    /// </summary>
    public sealed class UFunction : UStruct
    {
        public int ParmsSize { get; internal set; }
        public int NumParms { get; internal set; }
        public int ReturnValueOffset { get; internal set; }
        public int NativeIndex { get; internal set; }
        public int OperatorPrecedence { get; internal set; }
        public uint FunctionFlags { get; internal set; }
        public int RepOffset { get; internal set; } = -1;

        public bool IsOperator => (FunctionFlags & FunctionFlagBits.Operator) != 0;
        public bool IsPreOperator => (FunctionFlags & FunctionFlagBits.PreOperator) != 0;
    }

    /// <summary>
    /// UState tail (Core.dll!0x17ee UState::Serialize): ProbeMask(u64) IgnoreMask(u64) LabelTableOffset(u16) StateFlags(u32).
    /// </summary>
    public class UState : UStruct
    {
        public ulong ProbeMask { get; internal set; }
        public ulong IgnoreMask { get; internal set; }
        public int LabelTableOffset { get; internal set; }
        public uint StateFlags { get; internal set; }
    }

    public struct ClassDependency
    {
        public int Class;
        public uint Deep;
        public uint ScriptTextCrc;
    }

    /// <summary>
    /// UClass tail (Core.dll!0x2b360 UClass::Serialize): [dummy i32, v&lt;62] ClassFlags(u32) Guid(16)
    /// Dependencies(TArray{obj,u32,u32}) PackageImports(TArray&lt;name&gt;) [ClassWithin(obj) ConfigName(name), v&gt;=62]
    /// [HideCategories TArray&lt;name&gt;, UE2] then the class default object as tagged properties (delta against
    /// the superclass defaults). Class exports have NO leading tag list (docs/analysis/HP1.md §3).
    /// </summary>
    public sealed class UClass : UState
    {
        public uint ClassFlags { get; internal set; }
        public byte[] Guid { get; internal set; } = Array.Empty<byte>();
        public List<ClassDependency> Dependencies { get; } = new List<ClassDependency>();
        public List<string> PackageImports { get; } = new List<string>();
        public int ClassWithin { get; internal set; }
        public string ConfigName { get; internal set; }
        /// <summary>UE2 (HP3 v129) only.</summary>
        public List<string> HideCategories { get; } = new List<string>();
        /// <summary>Absolute offset of the default-property tags.</summary>
        public int DefaultsOffset { get; internal set; }
        /// <summary>Class default object delta (raw tags; decode with <see cref="ClassRegistry"/>).</summary>
        public PropertyList Defaults { get; internal set; }
    }

    /// <summary>
    /// UProperty (Core.dll!0x6c8a0 UProperty::Serialize): ArrayDim(i32) PropertyFlags(u32) Category(name)
    /// [RepOffset(u16) if CPF_Net 0x20] + kind-specific references.
    /// ArrayDim is an i32 in v76 (Core.dll writes 4 bytes) and v79 (docs/analysis/HP2.md §4 "Script structure").
    /// </summary>
    public sealed class UProperty : UField
    {
        public PropertyKind PropertyKind { get; internal set; }
        public int ArrayDim { get; internal set; } = 1;
        public uint PropertyFlags { get; internal set; }
        public string Category { get; internal set; }
        public int RepOffset { get; internal set; } = -1;
        /// <summary>ByteProperty: UEnum reference (0 = plain byte).</summary>
        public int Enum { get; internal set; }
        /// <summary>ObjectProperty/ClassProperty: PropertyClass.</summary>
        public int PropertyClass { get; internal set; }
        /// <summary>ClassProperty: MetaClass.</summary>
        public int MetaClass { get; internal set; }
        /// <summary>StructProperty: UStruct reference.</summary>
        public int Struct { get; internal set; }
        /// <summary>ArrayProperty/FixedArrayProperty: inner UProperty reference.</summary>
        public int Inner { get; internal set; }
        /// <summary>FixedArrayProperty: element count.</summary>
        public int Count { get; internal set; }
        /// <summary>MapProperty: key / value UProperty references.</summary>
        public int Key { get; internal set; }
        public int Value { get; internal set; }
        /// <summary>DelegateProperty (UE2): function reference.</summary>
        public int Function { get; internal set; }

        public static PropertyKind KindFromClassName(string className)
        {
            switch (className)
            {
                case "ByteProperty": return PropertyKind.Byte;
                case "IntProperty": return PropertyKind.Int;
                case "BoolProperty": return PropertyKind.Bool;
                case "FloatProperty": return PropertyKind.Float;
                case "ObjectProperty": return PropertyKind.Object;
                case "NameProperty": return PropertyKind.Name;
                case "StringProperty": return PropertyKind.String;
                case "ClassProperty": return PropertyKind.Class;
                case "ArrayProperty": return PropertyKind.Array;
                case "StructProperty": return PropertyKind.Struct;
                case "StrProperty": return PropertyKind.Str;
                case "MapProperty": return PropertyKind.Map;
                case "FixedArrayProperty": return PropertyKind.FixedArray;
                case "DelegateProperty": return PropertyKind.Delegate;
                default: return PropertyKind.Unknown;
            }
        }
    }

    /// <summary>Text of a UTextBuffer (class ScriptText): Pos(i32) Top(i32) Text(FString).</summary>
    public sealed class UTextBuffer
    {
        public Package Package;
        public ExportEntry Export;
        public int Pos;
        public int Top;
        public string Text;
    }
}
