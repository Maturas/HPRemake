using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unreal.Formats.Core;

namespace Unreal.Formats.Script.Bytecode
{
    /// <summary>
    /// Expression-level disassembler (port of tools/hp2/uscript.py Printer): one line per top-level statement,
    /// prefixed with its in-memory offset ("L0014"), jumps as gotos. No control-flow structuring — this is the base
    /// for the later HP2/HP3 decompiler. Native calls and operators are named through the registry's native table
    /// (operator symbols come from UFunction.FriendlyName, e.g. Object.AddAdd_PreInt → "++").
    /// </summary>
    public sealed class Disassembler
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        readonly ClassRegistry _registry;

        /// <param name="registry">Optional; without it native calls print as nativeN(...).</param>
        public Disassembler(ClassRegistry registry = null) { _registry = registry; }

        /// <summary>"L0000  p.ClientMessage("targeted")" lines for a function/state/class script.</summary>
        public List<string> Listing(UStruct s)
        {
            var lines = new List<string>();
            foreach (var t in s.Script)
            {
                string text = Expr(s, t);
                if (text.Length > 0) lines.Add("L" + t.Mem.ToString("X4") + "  " + text);
            }
            return lines;
        }

        /// <summary>Raw token listing: token names and operands, object references printed as names.</summary>
        public List<string> RawListing(UStruct s)
        {
            var lines = new List<string>();
            var pkg = s.Package;
            Func<int, string> name = r => r == 0 ? "None" : pkg.ObjectName(r);
            foreach (var t in s.Script)
            {
                var sb = new StringBuilder("L").Append(t.Mem.ToString("X4")).Append("  ");
                t.AppendRaw(sb, name);
                lines.Add(sb.ToString());
            }
            return lines;
        }

        string ObjName(UStruct owner, int r) => r == 0 ? "None" : owner.Package.ObjectName(r);

        /// <summary>Expression text of one token tree.</summary>
        public string Expr(UStruct owner, Token t)
        {
            var a = t.Args;
            switch (t.Op)
            {
                case TokenOp.NativeCall: return NativeCall(owner, t);
                case TokenOp.LocalVariable: case TokenOp.InstanceVariable: case TokenOp.NativeParm:
                    return ObjName(owner, t.ObjRef);
                case TokenOp.DefaultVariable: return "Default." + ObjName(owner, t.ObjRef);
                case TokenOp.Return: return a[0].Op == TokenOp.Nothing ? "return" : "return " + Expr(owner, a[0]);
                case TokenOp.Switch: return "switch (" + Expr(owner, a[0]) + ")";
                case TokenOp.Jump: return "goto L" + t.Word.ToString("X4");
                case TokenOp.JumpIfNot: return "if (!(" + Expr(owner, a[0]) + ")) goto L" + t.Word.ToString("X4");
                case TokenOp.Stop: return "stop";
                case TokenOp.Assert: return "assert(" + Expr(owner, a[0]) + ")  // line " + t.Word;
                case TokenOp.Case: return t.Word == 0xFFFF ? "default:" : "case " + Expr(owner, a[0]) + ":  // next L" + t.Word.ToString("X4");
                case TokenOp.Nothing: case TokenOp.EndFunctionParms: case TokenOp.DebugInfo: return "";
                case TokenOp.LabelTable:
                {
                    var parts = new List<string>();
                    foreach (var l in t.Labels) parts.Add(l.Key + "=L" + l.Value.ToString("X4"));
                    return "labels " + string.Join(", ", parts);
                }
                case TokenOp.GotoLabel: return "goto " + Expr(owner, a[0]);
                case TokenOp.EatString: case TokenOp.BoolVariable: case TokenOp.Skip: return Expr(owner, a[0]);
                case TokenOp.Let: case TokenOp.LetBool: case TokenOp.LetDelegate:
                    return Expr(owner, a[0]) + " = " + Expr(owner, a[1]);
                case TokenOp.DynArrayElement: case TokenOp.ArrayElement:
                    // Operands: index expression first, then the array (tools/hp2/uscript.py).
                    return Expr(owner, a[1]) + "[" + Expr(owner, a[0]) + "]";
                case TokenOp.New:
                    return $"new({Expr(owner, a[0])}, {Expr(owner, a[1])}, {Expr(owner, a[2])}) {Expr(owner, a[3])}";
                case TokenOp.ClassContext: return Expr(owner, a[0]) + ".static." + Expr(owner, a[1]);
                case TokenOp.Context: return Expr(owner, a[0]) + "." + Expr(owner, a[1]);
                case TokenOp.MetaCast: return "class<" + ObjName(owner, t.ObjRef) + ">(" + Expr(owner, a[0]) + ")";
                case TokenOp.DynamicCast: return ObjName(owner, t.ObjRef) + "(" + Expr(owner, a[0]) + ")";
                case TokenOp.Self: return "self";
                case TokenOp.VirtualFunction: return t.NameValue + "(" + Args(owner, a) + ")";
                case TokenOp.GlobalFunction: return "global." + t.NameValue + "(" + Args(owner, a) + ")";
                case TokenOp.DelegateFunction: return t.NameValue + "(" + Args(owner, a) + ")";
                case TokenOp.FinalFunction: return FinalCall(owner, t);
                case TokenOp.IntConst: return t.IntValue.ToString(CI);
                case TokenOp.FloatConst: return t.FloatValue.ToString("R", CI);
                case TokenOp.StringConst: case TokenOp.UnicodeStringConst: return Token.Quote(t.Text);
                case TokenOp.ObjectConst:
                    return t.ObjRef == 0 ? "None" : ObjectValue.From(owner.Package, t.ObjRef).ToText();
                case TokenOp.NameConst: return "'" + t.NameValue + "'";
                case TokenOp.DelegateProperty: return t.NameValue;
                case TokenOp.RotationConst: return $"rot({t.Ints[0]},{t.Ints[1]},{t.Ints[2]})";
                case TokenOp.VectorConst:
                    return $"vect({t.Floats[0].ToString("R", CI)},{t.Floats[1].ToString("R", CI)},{t.Floats[2].ToString("R", CI)})";
                case TokenOp.ByteConst: case TokenOp.IntConstByte: return t.ByteValue.ToString(CI);
                case TokenOp.IntZero: return "0";
                case TokenOp.IntOne: return "1";
                case TokenOp.True: return "true";
                case TokenOp.False: return "false";
                case TokenOp.NoObject: return "None";
                case TokenOp.Iterator: return "foreach " + Expr(owner, a[0]) + "  // end L" + t.Word.ToString("X4");
                case TokenOp.IteratorPop: return "iterator pop";
                case TokenOp.IteratorNext: return "iterator next";
                case TokenOp.StructCmpEq: return "(" + Expr(owner, a[0]) + " == " + Expr(owner, a[1]) + ")";
                case TokenOp.StructCmpNe: return "(" + Expr(owner, a[0]) + " != " + Expr(owner, a[1]) + ")";
                case TokenOp.StructMember: return Expr(owner, a[0]) + "." + ObjName(owner, t.ObjRef);
                case TokenOp.DynArrayLength: return Expr(owner, a[0]) + ".Length";
                case TokenOp.Conversion: case TokenOp.PrimitiveCast:
                {
                    string target = t.Text;
                    int i = target.IndexOf("To", StringComparison.Ordinal);
                    if (i >= 0) target = target.Substring(i + 2);
                    return target.ToLowerInvariant() + "(" + Expr(owner, a[0]) + ")";
                }
                case TokenOp.DynArrayInsert: return Expr(owner, a[0]) + ".Insert(" + Expr(owner, a[1]) + ", " + Expr(owner, a[2]) + ")";
                case TokenOp.DynArrayRemove: return Expr(owner, a[0]) + ".Remove(" + Expr(owner, a[1]) + ", " + Expr(owner, a[2]) + ")";
                default: return "<" + t.Op + ">";
            }
        }

        string Args(UStruct owner, List<Token> args)
        {
            var parts = new string[args.Count];
            for (int i = 0; i < parts.Length; i++) parts[i] = Expr(owner, args[i]);
            return string.Join(", ", parts);
        }

        string NativeCall(UStruct owner, Token t)
        {
            var fn = _registry?.NativeFunction(t.NativeIndex);
            var args = new List<string>();
            foreach (var x in t.Args) args.Add(Expr(owner, x));
            if (fn == null) return "native" + t.NativeIndex + "(" + string.Join(", ", args) + ")";
            if (fn.IsOperator)
            {
                string sym = fn.FriendlyName;
                if (args.Count == 1)
                {
                    // Post-operator: operator, not PreOperator, precedence 0 (e.g. Object.AddAdd_Int "++").
                    if (!fn.IsPreOperator && fn.OperatorPrecedence == 0) return "(" + args[0] + sym + ")";
                    return sym + args[0];
                }
                if (args.Count == 2) return "(" + args[0] + " " + sym + " " + args[1] + ")";
            }
            return fn.Name + "(" + string.Join(", ", args) + ")";
        }

        string FinalCall(UStruct owner, Token t)
        {
            string name = ObjName(owner, t.ObjRef);
            string prefix = "";
            if (_registry != null && _registry.Resolve(owner.Package, t.ObjRef, out var fp, out var fe))
            {
                name = fe.Name;
                // A final call to a same-named function of another class is a super call.
                string calleeClass = fp.ObjectName(fe.Outer);
                string ownClass = OwnerClassName(owner);
                if (string.Equals(fe.Name, owner.Name, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(calleeClass, ownClass, StringComparison.OrdinalIgnoreCase))
                    prefix = "super(" + calleeClass + ").";
            }
            return prefix + name + "(" + Args(owner, t.Args) + ")";
        }

        static string OwnerClassName(UStruct s)
        {
            var pkg = s.Package;
            int o = s.Export.Outer;
            for (int guard = 0; o > 0 && guard < 64; guard++)
            {
                var e = pkg.Exports[o - 1];
                if (e.ClassName == "Class") return e.Name;
                o = e.Outer;
            }
            return s.Export.ClassName == "Class" ? s.Name : "";
        }
    }
}
