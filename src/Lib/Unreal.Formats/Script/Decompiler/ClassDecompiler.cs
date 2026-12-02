using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unreal.Formats.Core;

namespace Unreal.Formats.Script.Decompiler
{
    /// <summary>Counts of one decompile run.</summary>
    public sealed class DecompileStats
    {
        public int Classes, Functions, StateCodes, Structured, WithFallbacks, Fallbacks, Failed;
        public List<string> FailedPaths = new List<string>();
        public List<string> FallbackPaths = new List<string>();

        public override string ToString() =>
            $"{Classes} classes, {Functions} function bodies + {StateCodes} state codes: {Structured} fully structured, " +
            $"{WithFallbacks} with {Fallbacks} goto fallbacks, {Failed} failed";
    }

    /// <summary>
    /// Whole-class UnrealScript output from compiled packages: header, consts, enums, structs, variables, functions,
    /// states (ignores, functions, labelled code) and defaultproperties. Comments, local-variable order inside a
    /// declaration line and formatting of the original are not recoverable; everything else is rebuilt from the
    /// field exports and bytecode.
    /// </summary>
    public sealed class ClassDecompiler
    {

        readonly ClassRegistry _reg;
        readonly Dictionary<string, Dictionary<string, UFunction>> _fnCache =
            new Dictionary<string, Dictionary<string, UFunction>>(StringComparer.OrdinalIgnoreCase);
        public DecompileStats Stats { get; } = new DecompileStats();

        public ClassDecompiler(ClassRegistry reg) { _reg = reg; }

        /// <summary>Structured statements of a function or state-code body (null when it has no bytecode).</summary>
        public List<Stmt> Body(ScriptClass cls, UStruct s, out int fallbacks)
        {
            fallbacks = 0;
            if (s.ScriptSize == 0 || s.Script.Count == 0) return null;
            var fd = new FunctionDecompiler(s, new ExprPrinter(_reg, cls, s, _fnCache));
            var body = fd.Decompile();
            fallbacks = fd.Fallbacks;
            return body;
        }

        /// <summary>Body text (statements only, one tab deep) or a failure comment; updates <see cref="Stats"/>.</summary>
        public string BodyText(ScriptClass cls, UStruct s, int depth)
        {
            if (s is UState) Stats.StateCodes++; else Stats.Functions++;
            try
            {
                var body = Body(cls, s, out int fb);
                if (fb == 0) Stats.Structured++;
                else
                {
                    Stats.WithFallbacks++;
                    Stats.Fallbacks += fb;
                    Stats.FallbackPaths.Add(s.FullPath);
                }
                var sb = new StringBuilder();
                if (body != null) StmtWriter.Write(sb, body, depth);
                return sb.ToString();
            }
            catch (Exception ex) when (ex is UFormatException || ex is ArgumentException || ex is InvalidOperationException ||
                                       ex is IndexOutOfRangeException || ex is NullReferenceException || ex is KeyNotFoundException)
            {
                Stats.Failed++;
                Stats.FailedPaths.Add(s.FullPath + ": " + ex.GetType().Name + ": " + ex.Message);
                return new string('\t', depth) + "// decompile failed: " + ex.GetType().Name + "\n";
            }
        }

        // ------------------------------------------------------------------------------------------------

        public string Class(ScriptClass cls)
        {
            Stats.Classes++;
            var sb = new StringBuilder();
            var c = cls.Object;
            sb.Append("// Decompiled by HP.Decompile from ").Append(cls.Package.Name).Append(".u (derived data, do not commit)\n");
            sb.Append("class ").Append(cls.Name);
            if (!string.IsNullOrEmpty(cls.SuperName)) sb.Append(" extends ").Append(cls.SuperName);
            if ((c.ClassFlags & ClassFlagBits.Abstract) != 0) sb.Append(" abstract");
            if ((cls.Export.Flags & ObjectFlags.Native) != 0) sb.Append(" native");
            if ((c.ClassFlags & ClassFlagBits.NativeReplication) != 0) sb.Append(" nativereplication");
            if ((c.ClassFlags & ClassFlagBits.Config) != 0 && !string.IsNullOrEmpty(c.ConfigName) &&
                !(cls.Super != null && string.Equals(cls.Super.Object.ConfigName, c.ConfigName, StringComparison.OrdinalIgnoreCase)))
                sb.Append(" config(").Append(c.ConfigName).Append(')');
            if ((c.ClassFlags & ClassFlagBits.Transient) != 0 && (cls.Super == null || (cls.Super.Object.ClassFlags & ClassFlagBits.Transient) == 0))
                sb.Append(" transient");
            if ((c.ClassFlags & ClassFlagBits.NoUserCreate) != 0) sb.Append(" nousercreate");
            if ((c.ClassFlags & ClassFlagBits.PerObjectConfig) != 0) sb.Append(" perobjectconfig");
            if (c.ClassWithin != 0)
            {
                string w = cls.Package.ObjectName(c.ClassWithin);
                if (!string.Equals(w, "Object", StringComparison.OrdinalIgnoreCase) &&
                    !(cls.Super != null && cls.Super.Object.ClassWithin != 0 && string.Equals(cls.Super.Package.ObjectName(cls.Super.Object.ClassWithin), w, StringComparison.OrdinalIgnoreCase)))
                    sb.Append(" within ").Append(w);
            }
            sb.Append(";\n\n");

            var children = SafeChildren(c);
            // Children lists are newest-first in UE1 packages; print in declaration order.
            children.Reverse();
            foreach (var k in children.OfType<UConst>())
                sb.Append("const ").Append(k.Name).Append(" = ").Append(k.Value).Append(";\n");
            foreach (var e in children.OfType<UEnum>())
                sb.Append("enum ").Append(e.Name).Append("\n{\n\t").Append(string.Join(",\n\t", e.Names)).Append("\n};\n\n");
            foreach (var s in children.OfType<UStruct>().Where(x => x.Kind == "Struct"))
                Struct(sb, cls, s);
            int vars = 0;
            foreach (var p in cls.Properties)
            {
                // UE2: `delegate F(...)` declares a hidden "__F__Delegate" holder; the declaration prints with the function.
                if (p.Kind == PropertyKind.Delegate && p.Name.StartsWith("__", StringComparison.Ordinal)) continue;
                sb.Append(VarLine(p)).Append('\n');
                vars++;
            }
            if (vars > 0) sb.Append('\n');
            foreach (var f in children.OfType<UFunction>())
                Function(sb, cls, f, 0);
            foreach (var st in children.OfType<UState>().Where(x => !(x is UFunction) && x.Kind == "State"))
                State(sb, cls, st);
            Defaults(sb, cls);
            return sb.ToString();
        }

        List<UField> SafeChildren(UStruct s)
        {
            var list = new List<UField>();
            try { foreach (var f in _reg.ChildrenOf(s)) list.Add(f); }
            catch (UFormatException) { }
            return list;
        }

        void Struct(StringBuilder sb, ScriptClass cls, UStruct s)
        {
            sb.Append("struct ").Append(s.Name);
            if (s.SuperField != 0) sb.Append(" extends ").Append(s.Package.ObjectName(s.SuperField));
            sb.Append("\n{\n");
            var fields = SafeChildren(s).OfType<UProperty>().ToList();
            fields.Reverse();
            foreach (var p in fields) sb.Append('\t').Append(VarLine(_reg.DeclOf(p))).Append('\n');
            sb.Append("};\n\n");
        }

        static string VarFlags(uint f)
        {
            var parts = new List<string>();
            if ((f & PropertyFlagBits.Config) != 0) parts.Add("config");
            if ((f & PropertyFlagBits.GlobalConfig) != 0) parts.Add("globalconfig");
            if ((f & PropertyFlagBits.Localized) != 0) parts.Add("localized");
            if ((f & PropertyFlagBits.Transient) != 0) parts.Add("transient");
            if ((f & PropertyFlagBits.Travel) != 0) parts.Add("travel");
            if ((f & PropertyFlagBits.Const) != 0) parts.Add("const");
            if ((f & PropertyFlagBits.EditConst) != 0) parts.Add("editconst");
            if ((f & PropertyFlagBits.Native) != 0) parts.Add("native");
            if ((f & PropertyFlagBits.Input) != 0) parts.Add("input");
            if ((f & PropertyFlagBits.ExportObject) != 0) parts.Add("export");
            return parts.Count > 0 ? string.Join(" ", parts) + " " : "";
        }

        static string VarLine(PropertyDecl p)
        {
            string cat = "";
            if ((p.Flags & PropertyFlagBits.Edit) != 0)
                cat = string.IsNullOrEmpty(p.Category) || string.Equals(p.Category, p.OwnerName, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(p.Category, "None", StringComparison.OrdinalIgnoreCase) ? "()" : "(" + p.Category + ")";
            return "var" + cat + " " + VarFlags(p.Flags) + p.TypeText + " " + p.Name + (p.ArrayDim > 1 ? "[" + p.ArrayDim + "]" : "") + ";";
        }

        static string ParamText(PropertyDecl p)
        {
            string m = "";
            if ((p.Flags & PropertyFlagBits.OptionalParm) != 0) m += "optional ";
            if ((p.Flags & PropertyFlagBits.OutParm) != 0) m += "out ";
            if ((p.Flags & PropertyFlagBits.CoerceParm) != 0) m += "coerce ";
            return m + p.TypeText + " " + p.Name + (p.ArrayDim > 1 ? "[" + p.ArrayDim + "]" : "");
        }

        /// <summary>Declaration line of a function ("simulated function bool Foo( int A, optional out float B )").</summary>
        public string Signature(UFunction f)
        {
            uint fl = f.FunctionFlags;
            var mods = new List<string>();
            if ((fl & FunctionFlagBits.Private) != 0) mods.Add("private");
            if ((fl & FunctionFlagBits.Protected) != 0) mods.Add("protected");
            if ((fl & FunctionFlagBits.Static) != 0) mods.Add("static");
            if ((fl & FunctionFlagBits.Final) != 0 && (fl & FunctionFlagBits.Operator) == 0) mods.Add("final");
            if ((fl & FunctionFlagBits.Simulated) != 0) mods.Add("simulated");
            if ((fl & FunctionFlagBits.Singular) != 0) mods.Add("singular");
            if ((fl & FunctionFlagBits.Native) != 0) mods.Add(f.NativeIndex != 0 ? "native(" + f.NativeIndex + ")" : "native");
            if ((fl & FunctionFlagBits.Latent) != 0) mods.Add("latent");
            if ((fl & FunctionFlagBits.Iterator) != 0) mods.Add("iterator");
            if ((fl & FunctionFlagBits.Exec) != 0) mods.Add("exec");
            var props = new List<PropertyDecl>();
            try { props = _reg.PropertiesOf(f); }
            catch (UFormatException) { }
            var pars = props.Where(p => (p.Flags & PropertyFlagBits.Parm) != 0 && (p.Flags & PropertyFlagBits.ReturnParm) == 0).ToList();
            var ret = props.FirstOrDefault(p => (p.Flags & PropertyFlagBits.ReturnParm) != 0);
            string kind;
            string name = f.Name;
            if ((fl & FunctionFlagBits.Operator) != 0)
            {
                name = f.FriendlyName;
                kind = (fl & FunctionFlagBits.PreOperator) != 0 ? "preoperator" : pars.Count == 1 ? "postoperator" : "operator(" + f.OperatorPrecedence + ")";
            }
            else kind = (fl & FunctionFlagBits.Delegate) != 0 ? "delegate" : (fl & FunctionFlagBits.Event) != 0 ? "event" : "function";
            mods.Add(kind);
            if (ret != null) mods.Add(ret.TypeText);
            return string.Join(" ", mods) + " " + name + "(" + (pars.Count > 0 ? " " + string.Join(", ", pars.Select(ParamText)) + " " : "") + ")";
        }

        void Function(StringBuilder sb, ScriptClass cls, UFunction f, int depth)
        {
            string ind = new string('\t', depth);
            sb.Append(ind).Append(Signature(f));
            if ((f.FunctionFlags & FunctionFlagBits.Defined) == 0 || (f.FunctionFlags & FunctionFlagBits.Native) != 0 && f.ScriptSize <= 1)
            {
                sb.Append(";\n\n");
                return;
            }
            sb.Append('\n').Append(ind).Append("{\n");
            var locals = new List<PropertyDecl>();
            try { locals = _reg.PropertiesOf(f).Where(p => (p.Flags & PropertyFlagBits.Parm) == 0).ToList(); }
            catch (UFormatException) { }
            locals.Reverse();
            foreach (var l in locals)
                sb.Append(ind).Append("\tlocal ").Append(l.TypeText).Append(' ').Append(l.Name).Append(l.ArrayDim > 1 ? "[" + l.ArrayDim + "]" : "").Append(";\n");
            if (locals.Count > 0) sb.Append('\n');
            sb.Append(BodyText(cls, f, depth + 1));
            sb.Append(ind).Append("}\n\n");
        }

        void State(StringBuilder sb, ScriptClass cls, UState st)
        {
            if ((st.StateFlags & StateFlagBits.Auto) != 0) sb.Append("auto ");
            if ((st.StateFlags & StateFlagBits.Simulated) != 0) sb.Append("simulated ");
            sb.Append((st.StateFlags & StateFlagBits.Editable) != 0 ? "state() " : "state ").Append(st.Name);
            if (st.SuperField != 0)
            {
                string sn = st.Package.ObjectName(st.SuperField);
                if (!string.Equals(sn, st.Name, StringComparison.OrdinalIgnoreCase)) sb.Append(" extends ").Append(sn);
            }
            sb.Append("\n{\n");
            var children = SafeChildren(st);
            children.Reverse();
            var ignores = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in children.OfType<UFunction>())
            {
                seen.Add(f.Name);
                if ((f.FunctionFlags & FunctionFlagBits.Defined) == 0 && !f.IsOperator) ignores.Add(f.Name);
            }
            var probes = global::Unreal.Formats.Script.ProbeNames.ForVersion(st.Package.Version);
            for (int bit = 0; bit < probes.Length; bit++)
            {
                if ((st.IgnoreMask & (1UL << bit)) != 0) continue;
                string n = probes[bit];
                if (n.StartsWith("Probe", StringComparison.Ordinal) || !seen.Add(n)) continue;
                ignores.Add(n);
            }
            if (ignores.Count > 0) sb.Append("\tignores ").Append(string.Join(", ", ignores)).Append(";\n\n");
            foreach (var f in children.OfType<UFunction>())
                if ((f.FunctionFlags & FunctionFlagBits.Defined) != 0) Function(sb, cls, f, 1);
            if (st.ScriptSize > 0) sb.Append(BodyText(cls, st, 1));
            sb.Append("}\n\n");
        }

        void Defaults(StringBuilder sb, ScriptClass cls)
        {
            sb.Append("defaultproperties\n{\n");
            try
            {
                var own = _reg.OwnDefaults(cls);
                foreach (var d in own.Items)
                {
                    string name = d.Name;
                    // UE2 delegate holder "__F__Delegate" is written as F in defaultproperties.
                    if (name.StartsWith("__", StringComparison.Ordinal) && name.EndsWith("__Delegate", StringComparison.Ordinal) && name.Length > 12)
                        name = name.Substring(2, name.Length - 12);
                    string key = d.ArrayIndex == 0 && (d.Declaration == null || d.Declaration.ArrayDim <= 1) ? name : name + "(" + d.ArrayIndex + ")";
                    sb.Append('\t').Append(key).Append('=').Append(d.Value?.ToText() ?? "?");
                    if (d.Error != null) sb.Append("   // undecoded: ").Append(d.Error);
                    sb.Append('\n');
                }
            }
            catch (UFormatException ex)
            {
                sb.Append("\t// defaults failed: ").Append(ex.Message).Append('\n');
            }
            sb.Append("}\n");
        }
    }
}
