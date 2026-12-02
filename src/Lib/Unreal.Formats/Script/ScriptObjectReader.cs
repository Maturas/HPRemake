using System;
using Unreal.Formats.Core;
using Unreal.Formats.Script.Bytecode;

namespace Unreal.Formats.Script
{
    /// <summary>
    /// Reads script field exports (Class/State/Function/Struct/Const/Enum/*Property) and TextBuffers.
    /// Version switches (all explicit, see the per-field comments):
    /// <list type="bullet">
    /// <item>v &lt; 62: UClass has a dummy i32 before ClassFlags and no ClassWithin/ClassConfigName (Core.dll!0x2b360).</item>
    /// <item>v &lt; 64: UFunction has ParmsSize/NumParms/ReturnValueOffset (Core.dll!0x2c400).</item>
    /// <item>v ≥ 100 (UE2, verified only at HP3 v129): UStruct.CppText after FriendlyName, UClass.HideCategories after
    /// ClassConfigName (tools/hp3/hp3lib.py read_struct). **Uncertain** threshold: no UE2 package below v129 is in scope.</item>
    /// </list>
    /// Every read checks that the object ends exactly at its export end (docs/analysis/HP1.md §4.1 golden).
    /// </summary>
    public static class ScriptObjectReader
    {
        public const int UE2Version = 100;

        public static bool IsScriptField(string className) =>
            className == "Class" || className == "State" || className == "Function" || className == "Struct" ||
            className == "Const" || className == "Enum" || className.EndsWith("Property", StringComparison.Ordinal);

        /// <summary>Reads one field export. Throws <see cref="UFormatException"/> on any mismatch.</summary>
        /// <param name="histogram">Optional 256-entry token histogram, see <see cref="BytecodeWalker.Walk"/>.</param>
        public static UField Read(Package pkg, ExportEntry e, TokenTable table = null, int[] histogram = null)
        {
            if (e.SerialSize <= 0) throw new UFormatException($"{pkg.Name}.{e.Path}: export has no data");
            table ??= TokenTable.ForVersion(pkg.Version);
            int ver = pkg.Version;
            var r = ObjectReader.BodyStart(pkg, e);
            string cn = e.ClassName;
            PropertyList leading = null;
            // Class exports have no leading tagged-property block; every other field has one (normally just None).
            // docs/analysis/HP1.md §3: HarryPotter.u class HPath_A body begins da 01 00 4a 10 (SuperField first).
            if (cn != "Class") leading = ObjectReader.ReadProperties(pkg, r);

            UField f;
            switch (cn)
            {
                case "Class":
                {
                    var c = new UClass();
                    ReadFieldHeader(r, c);
                    ReadStruct(pkg, r, c, table, histogram);
                    ReadStateTail(r, c);
                    // Core.dll!0x2b360 UClass::Serialize
                    if (ver < 62) r.I32();
                    c.ClassFlags = r.U32();
                    c.Guid = r.Bytes(16);
                    int n = r.Index();
                    for (int i = 0; i < n; i++)
                        c.Dependencies.Add(new ClassDependency { Class = r.Index(), Deep = r.U32(), ScriptTextCrc = r.U32() });
                    n = r.Index();
                    for (int i = 0; i < n; i++) c.PackageImports.Add(pkg.NameAt(r.Index()));
                    if (ver >= 62)
                    {
                        c.ClassWithin = r.Index();
                        c.ConfigName = pkg.NameAt(r.Index());
                    }
                    else c.ConfigName = "System";
                    if (ver >= UE2Version)
                    {
                        n = r.Index();
                        for (int i = 0; i < n; i++) c.HideCategories.Add(pkg.NameAt(r.Index()));
                    }
                    c.DefaultsOffset = r.Position;
                    c.Defaults = ObjectReader.ReadProperties(pkg, r);
                    f = c;
                    break;
                }
                case "State":
                {
                    var s = new UState();
                    ReadFieldHeader(r, s);
                    ReadStruct(pkg, r, s, table, histogram);
                    ReadStateTail(r, s);
                    f = s;
                    break;
                }
                case "Function":
                {
                    var fn = new UFunction();
                    ReadFieldHeader(r, fn);
                    ReadStruct(pkg, r, fn, table, histogram);
                    // Core.dll!0x2c400 UFunction::Serialize
                    if (ver < 64) fn.ParmsSize = r.U16();
                    fn.NativeIndex = r.U16();
                    if (ver < 64) fn.NumParms = r.U8();
                    fn.OperatorPrecedence = r.U8();
                    if (ver < 64) fn.ReturnValueOffset = r.U16();
                    fn.FunctionFlags = r.U32();
                    if ((fn.FunctionFlags & FunctionFlagBits.Net) != 0) fn.RepOffset = r.U16();
                    f = fn;
                    break;
                }
                case "Struct":
                {
                    var s = new UStruct();
                    ReadFieldHeader(r, s);
                    ReadStruct(pkg, r, s, table, histogram);
                    f = s;
                    break;
                }
                case "Const":
                {
                    var k = new UConst();
                    ReadFieldHeader(r, k);
                    k.Value = r.FString();
                    f = k;
                    break;
                }
                case "Enum":
                {
                    var en = new UEnum();
                    ReadFieldHeader(r, en);
                    int n = r.Index();
                    for (int i = 0; i < n; i++) en.Names.Add(pkg.NameAt(r.Index()));
                    f = en;
                    break;
                }
                default:
                    if (!cn.EndsWith("Property", StringComparison.Ordinal))
                        throw new UFormatException($"{pkg.Name}.{e.Path}: '{cn}' is not a script field class");
                    f = ReadProperty(pkg, r, cn);
                    break;
            }
            f.Package = pkg;
            f.Export = e;
            f.LeadingProperties = leading;
            if (r.Position != r.Limit)
                throw new UFormatException($"{pkg.Name}.{e.Path} ({cn}): parse ended at +{r.Position - e.SerialOffset} of {e.SerialSize}");
            return f;
        }

        static void ReadFieldHeader(UReader r, UField f)
        {
            f.SuperField = r.Index();
            f.Next = r.Index();
        }

        static void ReadStruct(Package pkg, UReader r, UStruct s, TokenTable table, int[] histogram)
        {
            // Core.dll!0x2d15 UStruct::Serialize
            s.ScriptText = r.Index();
            s.Children = r.Index();
            s.FriendlyName = pkg.NameAt(r.Index());
            if (pkg.Version >= UE2Version) s.CppText = r.Index(); // tools/hp3/hp3lib.py read_struct (v129)
            s.Line = r.I32();
            s.TextPos = r.I32();
            s.ScriptSize = r.I32();
            s.ScriptDiskOffset = r.Position;
            if (s.ScriptSize > 0)
                s.Script = BytecodeWalker.Walk(pkg, r, s.ScriptSize, table, histogram);
            s.ScriptDiskSize = r.Position - s.ScriptDiskOffset;
        }

        static void ReadStateTail(UReader r, UState s)
        {
            // Core.dll!0x17ee UState::Serialize
            s.ProbeMask = r.U64();
            s.IgnoreMask = r.U64();
            s.LabelTableOffset = r.U16();
            s.StateFlags = r.U32();
        }

        static UProperty ReadProperty(Package pkg, UReader r, string cn)
        {
            var p = new UProperty { PropertyKind = UProperty.KindFromClassName(cn) };
            ReadFieldHeader(r, p);
            // Core.dll!0x6c8a0 UProperty::Serialize: ArrayDim(4) PropertyFlags(4) Category(name) [RepOffset(2) if CPF_Net]
            p.ArrayDim = r.I32();
            p.PropertyFlags = r.U32();
            p.Category = pkg.NameAt(r.Index());
            if ((p.PropertyFlags & PropertyFlagBits.Net) != 0) p.RepOffset = r.U16();
            switch (p.PropertyKind)
            {
                case PropertyKind.Byte: p.Enum = r.Index(); break;                 // Core.dll!0x6d140
                case PropertyKind.Object: p.PropertyClass = r.Index(); break;
                case PropertyKind.Class: p.PropertyClass = r.Index(); p.MetaClass = r.Index(); break;
                case PropertyKind.Struct: p.Struct = r.Index(); break;
                case PropertyKind.Array: p.Inner = r.Index(); break;
                case PropertyKind.FixedArray: p.Inner = r.Index(); p.Count = r.I32(); break;
                case PropertyKind.Map: p.Key = r.Index(); p.Value = r.Index(); break;
                case PropertyKind.Delegate: p.Function = r.Index(); break;         // UE2, tools/hp3/hp3lib.py read_propdef
                case PropertyKind.String: r.I32(); break; // **uncertain**: fixed-length StringProperty size (never used in HP data)
            }
            return p;
        }

        /// <summary>
        /// Reads a UTextBuffer export (class ScriptText): [tags] Pos(i32) Top(i32) Text(FString)
        /// (Core.dll!0x63890 UTextBuffer::Serialize; tools/upkg/upkg.py read_textbuffer).
        /// </summary>
        public static UTextBuffer ReadTextBuffer(Package pkg, ExportEntry e)
        {
            var r = ObjectReader.BodyStart(pkg, e);
            ObjectReader.ReadProperties(pkg, r);
            var t = new UTextBuffer { Package = pkg, Export = e, Pos = r.I32(), Top = r.I32() };
            t.Text = r.FString();
            return t;
        }
    }
}
