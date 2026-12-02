using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unreal.Formats.Core;
using Unreal.Formats.Script.Bytecode;

namespace Unreal.Formats.Script.Decompiler
{
    /// <summary>
    /// Prints bytecode expression trees as UnrealScript source: operators with minimal parentheses (UFunction
    /// OperatorPrecedence, lower binds tighter), implicit numeric conversions omitted, byte constants named through
    /// the enum of the variable/parameter they meet (assignment, comparison, call argument, case label, return).
    /// </summary>
    public sealed class ExprPrinter
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        readonly ClassRegistry _reg;
        readonly ScriptClass _cls;
        readonly UStruct _owner;
        readonly Package _pkg;
        readonly Dictionary<string, Dictionary<string, UFunction>> _fnCache;

        public ExprPrinter(ClassRegistry reg, ScriptClass cls, UStruct owner,
                           Dictionary<string, Dictionary<string, UFunction>> functionCache = null)
        {
            _reg = reg;
            _cls = cls;
            _owner = owner;
            _pkg = owner.Package;
            _fnCache = functionCache ?? new Dictionary<string, Dictionary<string, UFunction>>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Statement text of a top-level token (no trailing semicolon).</summary>
        public string Statement(Token t) => Print(t, null, out _);

        /// <summary>Expression text; <paramref name="hint"/> = enum names for a byte constant.</summary>
        public string Expr(Token t, IReadOnlyList<string> hint = null) => Print(t, hint, out _);

        // ------------------------------------------------------------------------------------------------
        // Types

        /// <summary>Declaration of the variable an expression reads (null for non-variables / unknown).</summary>
        public PropertyDecl TypeOf(Token t)
        {
            if (t == null) return null;
            switch (t.Op)
            {
                case TokenOp.LocalVariable: case TokenOp.InstanceVariable: case TokenOp.DefaultVariable:
                case TokenOp.StructMember: case TokenOp.NativeParm:
                    return Decl(t.ObjRef);
                case TokenOp.BoolVariable: return TypeOf(t.Args[0]);
                case TokenOp.ArrayElement: return TypeOf(t.Args[1]);
                case TokenOp.DynArrayElement: { var d = TypeOf(t.Args[1]); return d?.Inner ?? d; }
                case TokenOp.Context: case TokenOp.ClassContext: return TypeOf(t.Args[1]);
                case TokenOp.FinalFunction: return ReturnDecl(Function(t.ObjRef));
                case TokenOp.VirtualFunction: case TokenOp.GlobalFunction: return ReturnDecl(FindFunction(_cls, t.NameValue));
                case TokenOp.NativeCall: return ReturnDecl(_reg.NativeFunction(t.NativeIndex));
                default: return null;
            }
        }

        static IReadOnlyList<string> EnumOf(PropertyDecl d) => d != null && d.Kind == PropertyKind.Byte ? d.EnumValues : null;

        PropertyDecl Decl(int objRef)
        {
            if (objRef == 0) return null;
            try { return _reg.FieldRef(_pkg, objRef) is UProperty p ? _reg.DeclOf(p) : null; }
            catch (UFormatException) { return null; }
        }

        UFunction Function(int objRef)
        {
            try { return _reg.FieldRef(_pkg, objRef) as UFunction; }
            catch (UFormatException) { return null; }
        }

        PropertyDecl ReturnDecl(UFunction f)
        {
            if (f == null) return null;
            foreach (var p in _reg.PropertiesOf(f))
                if ((p.Flags & PropertyFlagBits.ReturnParm) != 0) return p;
            return null;
        }

        List<PropertyDecl> Params(UFunction f)
        {
            var list = new List<PropertyDecl>();
            if (f == null) return list;
            foreach (var p in _reg.PropertiesOf(f))
                if ((p.Flags & PropertyFlagBits.Parm) != 0 && (p.Flags & PropertyFlagBits.ReturnParm) == 0) list.Add(p);
            return list;
        }

        /// <summary>Function by name through a class chain (class-level functions only; enough for parameter types).</summary>
        public UFunction FindFunction(ScriptClass cls, string name)
        {
            for (var c = cls; c != null; c = c.Super)
            {
                if (!_fnCache.TryGetValue(c.FullName, out var map))
                {
                    map = new Dictionary<string, UFunction>(StringComparer.OrdinalIgnoreCase);
                    foreach (var e in c.Package.Exports)
                        if (e.ClassName == "Function" && e.Outer == c.Export.Ref)
                        {
                            try { map[e.Name] = (UFunction)_reg.Field(c.Package, e); }
                            catch (UFormatException) { }
                        }
                    _fnCache[c.FullName] = map;
                }
                if (map.TryGetValue(name, out var f)) return f;
            }
            return null;
        }

        ScriptClass ClassOfDecl(PropertyDecl d) => d != null && d.Kind == PropertyKind.Object ? _reg.FindClass(d.ClassName) : null;

        // ------------------------------------------------------------------------------------------------
        // Printing

        static bool IsImplicitConversion(string name)
        {
            switch (name)
            {
                case "ByteToInt": case "IntToByte": case "ByteToFloat": case "IntToFloat": case "FloatToInt":
                case "FloatToByte":
                    return true;
                default: return false;
            }
        }

        string Obj(int r) => r == 0 ? "None" : _pkg.ObjectName(r);

        string Print(Token t, IReadOnlyList<string> hint, out int prec)
        {
            prec = 0;
            var a = t.Args;
            switch (t.Op)
            {
                case TokenOp.NativeCall: return Native(t, hint, out prec);
                case TokenOp.LocalVariable: case TokenOp.InstanceVariable: case TokenOp.NativeParm:
                    return Obj(t.ObjRef);
                case TokenOp.DefaultVariable: return "Default." + Obj(t.ObjRef);
                case TokenOp.Return:
                    if (a[0].Op == TokenOp.Nothing) return "return";
                    return "return " + Expr(a[0], EnumOf(ReturnDecl(_owner as UFunction)));
                case TokenOp.Let: case TokenOp.LetBool: case TokenOp.LetDelegate:
                    return Expr(a[0]) + " = " + Expr(a[1], EnumOf(TypeOf(a[0])));
                case TokenOp.DynArrayElement: case TokenOp.ArrayElement:
                    return Atom(a[1]) + "[" + Expr(a[0]) + "]";
                case TokenOp.New:
                {
                    var outer = new List<string>();
                    for (int i = 0; i < 3; i++) outer.Add(a[i].Op == TokenOp.Nothing ? "" : Expr(a[i]));
                    while (outer.Count > 0 && outer[outer.Count - 1].Length == 0) outer.RemoveAt(outer.Count - 1);
                    return "new" + (outer.Count > 0 ? "(" + string.Join(", ", outer) + ")" : "") + " " + Atom(a[3]);
                }
                case TokenOp.ClassContext:
                    // Class default access: class'X'.default.Y (the compiler wraps it in a class context).
                    if (a[1].Op == TokenOp.DefaultVariable || a[1].Op == TokenOp.BoolVariable && a[1].Args[0].Op == TokenOp.DefaultVariable) return Atom(a[0]) + "." + Expr(a[1]).Replace("Default.", "default.");
                    return Atom(a[0]) + ".static." + Expr(a[1]);
                case TokenOp.Context:
                    // Constants reached through an object (Obj.EEnum.Value, Obj.Const) compile to the constant alone.
                    if (IsConstant(a[1])) return Print(a[1], hint, out prec);
                    // UE2 `within` classes reach the outer object's members without a prefix; the compiler emits
                    // Context(Outer, member) only when the name is not found in the class itself.
                    if (IsImplicitOuter(a[0], a[1])) return Print(a[1], hint, out prec);
                    return Atom(a[0]) + "." + Expr(a[1]);
                case TokenOp.MetaCast: return "class<" + Obj(t.ObjRef) + ">(" + Expr(a[0]) + ")";
                case TokenOp.DynamicCast: return Obj(t.ObjRef) + "(" + Expr(a[0]) + ")";
                case TokenOp.Self: return "self";
                case TokenOp.VirtualFunction:
                    return t.NameValue + "(" + Args(a, Params(FindFunction(_cls, t.NameValue))) + ")";
                case TokenOp.GlobalFunction:
                    return "Global." + t.NameValue + "(" + Args(a, Params(FindFunction(_cls, t.NameValue))) + ")";
                case TokenOp.DelegateFunction: return t.NameValue + "(" + Args(a, null) + ")";
                case TokenOp.FinalFunction: return Final(t, hint, out prec);
                case TokenOp.IntConst: return t.IntValue.ToString(CI);
                case TokenOp.FloatConst: return Float(t.FloatValue);
                case TokenOp.StringConst: case TokenOp.UnicodeStringConst: return Token.Quote(t.Text);
                case TokenOp.ObjectConst: return ObjectLiteral(t.ObjRef);
                case TokenOp.NameConst: return string.Equals(t.NameValue, "None", StringComparison.OrdinalIgnoreCase) ? "''" : "'" + t.NameValue + "'";
                case TokenOp.DelegateProperty: return t.NameValue;
                case TokenOp.RotationConst: return $"rot({t.Ints[0]},{t.Ints[1]},{t.Ints[2]})";
                case TokenOp.VectorConst: return $"vect({Float(t.Floats[0])},{Float(t.Floats[1])},{Float(t.Floats[2])})";
                case TokenOp.ByteConst: case TokenOp.IntConstByte:
                    if (hint != null && t.ByteValue < hint.Count) return hint[t.ByteValue];
                    return t.ByteValue.ToString(CI);
                case TokenOp.IntZero:
                    if (hint != null && hint.Count > 0) return hint[0];
                    return "0";
                case TokenOp.IntOne:
                    if (hint != null && hint.Count > 1) return hint[1];
                    return "1";
                case TokenOp.True: return "true";
                case TokenOp.False: return "false";
                case TokenOp.NoObject: return "None";
                case TokenOp.Nothing: return "";
                case TokenOp.Iterator: return Expr(a[0]);
                case TokenOp.StructCmpEq: prec = 24; return Bin(a[0], "==", a[1], 24);
                case TokenOp.StructCmpNe: prec = 24; return Bin(a[0], "!=", a[1], 24);
                case TokenOp.StructMember: return Atom(a[0]) + "." + Obj(t.ObjRef);
                case TokenOp.DynArrayLength: return Atom(a[0]) + ".Length";
                case TokenOp.EatString: case TokenOp.BoolVariable: case TokenOp.Skip:
                    return Print(a[0], hint, out prec);
                case TokenOp.GotoLabel: return "goto " + Expr(a[0]);
                case TokenOp.Assert: return "assert(" + Expr(a[0]) + ")";
                case TokenOp.Stop: return "stop";
                case TokenOp.Conversion: case TokenOp.PrimitiveCast:
                {
                    if (IsImplicitConversion(t.Text)) return Print(a[0], hint, out prec);
                    string target = t.Text;
                    int i = target.IndexOf("To", StringComparison.Ordinal);
                    if (i >= 0) target = target.Substring(i + 2);
                    return target.ToLowerInvariant() + "(" + Expr(a[0]) + ")";
                }
                case TokenOp.DynArrayInsert: return Atom(a[0]) + ".Insert(" + Expr(a[1]) + ", " + Expr(a[2]) + ")";
                case TokenOp.DynArrayRemove: return Atom(a[0]) + ".Remove(" + Expr(a[1]) + ", " + Expr(a[2]) + ")";
                default: return "/*" + t.Op + "*/";
            }
        }

        bool? _within;

        /// <summary>True when the class (or a superclass) is declared `within` a class other than Object (UE2).</summary>
        bool IsWithinClass()
        {
            if (_within.HasValue) return _within.Value;
            bool w = false;
            for (var c = _cls; c != null && !w; c = c.Super)
                if (c.Object != null && c.Object.ClassWithin != 0 &&
                    !string.Equals(c.Package.ObjectName(c.Object.ClassWithin), "Object", StringComparison.OrdinalIgnoreCase))
                    w = true;
            _within = w;
            return w;
        }

        /// <summary>Context(Outer, member) in a `within` class whose own scope does not declare the member name.</summary>
        bool IsImplicitOuter(Token obj, Token member)
        {
            if (_cls == null || obj.Op != TokenOp.InstanceVariable || !string.Equals(Obj(obj.ObjRef), "Outer", StringComparison.OrdinalIgnoreCase)) return false;
            if (!IsWithinClass()) return false;
            string name = MemberName(member);
            if (name == null) return false;
            foreach (var c in _cls.Chain())
                foreach (var p in c.Properties)
                    if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return false;
            if (member.Op != TokenOp.InstanceVariable && member.Op != TokenOp.BoolVariable && FindFunction(_cls, name) != null) return false;
            return true;
        }

        string MemberName(Token t)
        {
            switch (t.Op)
            {
                case TokenOp.InstanceVariable: return Obj(t.ObjRef);
                case TokenOp.BoolVariable: return MemberName(t.Args[0]);
                case TokenOp.VirtualFunction: return t.NameValue;
                case TokenOp.FinalFunction: return Obj(t.ObjRef);
                case TokenOp.ArrayElement: case TokenOp.DynArrayElement: return MemberName(t.Args[1]);
                case TokenOp.Iterator: return MemberName(t.Args[0]);
                case TokenOp.NativeCall: return _reg.NativeFunction(t.NativeIndex)?.Name;
                default: return null;
            }
        }

        /// <summary>Expression that must bind as a unit (context base, array base): parenthesised when it is an operator.</summary>
        string Atom(Token t)
        {
            string s = Print(t, null, out int p);
            return p > 0 ? "(" + s + ")" : s;
        }

        static string Float(float f)
        {
            string s = f.ToString("R", CI);
            if (s.IndexOf('.') < 0 && s.IndexOf('E') < 0 && s.IndexOf("Infinity", StringComparison.Ordinal) < 0 && s != "NaN") s += ".0";
            return s;
        }

        string ObjectLiteral(int r)
        {
            if (r == 0) return "None";
            var v = ObjectValue.From(_pkg, r);
            string path = v.Path ?? Obj(r);
            if (string.Equals(v.ClassName, "Class", StringComparison.OrdinalIgnoreCase))
            {
                // Class literals: the short name is what the source writes (classes are unique by name in a game).
                int dot = path.LastIndexOf('.');
                return "class'" + (dot >= 0 ? path.Substring(dot + 1) : path) + "'";
            }
            return v.ClassName + "'" + path + "'";
        }

        static bool IsConstant(Token t)
        {
            switch (t.Op)
            {
                case TokenOp.ByteConst: case TokenOp.IntConstByte: case TokenOp.IntConst: case TokenOp.IntZero: case TokenOp.IntOne:
                case TokenOp.FloatConst: case TokenOp.StringConst: case TokenOp.NameConst: case TokenOp.True: case TokenOp.False:
                    return true;
                default: return false;
            }
        }

        /// <summary>
        /// Call arguments. Skipped optional parameters at the end are left out; after a skipped one in the middle,
        /// the following arguments are written with KnowWonder's named-parameter syntax "[Name] value" (as in the
        /// HP1 source, e.g. PlaySound(S, 0, [Radius] 3000)) when the parameter names are known, else as empty slots.
        /// </summary>
        string Args(List<Token> args, List<PropertyDecl> pars)
        {
            int last = args.Count - 1;
            while (last >= 0 && args[last].Op == TokenOp.Nothing) last--;
            var parts = new List<string>(last + 1);
            bool named = false;
            for (int i = 0; i <= last; i++)
            {
                var hint = pars != null && i < pars.Count ? EnumOf(pars[i]) : null;
                if (args[i].Op == TokenOp.Nothing)
                {
                    if (pars != null && i < pars.Count) { named = true; continue; }
                    parts.Add("");
                    continue;
                }
                string v = Expr(args[i], hint);
                parts.Add(named ? "[" + pars[i].Name + "] " + v : v);
            }
            return string.Join(", ", parts);
        }

        string Bin(Token l, string sym, Token r, int prec, IReadOnlyList<string> lh = null, IReadOnlyList<string> rh = null)
        {
            string ls = Print(l, lh, out int lp);
            string rs = Print(r, rh, out int rp);
            if (lp > prec) ls = "(" + ls + ")";
            if (rp >= prec && rp > 0) rs = "(" + rs + ")";
            return ls + " " + sym + " " + rs;
        }

        string Native(Token t, IReadOnlyList<string> hint, out int prec)
        {
            prec = 0;
            var fn = _reg.NativeFunction(t.NativeIndex);
            var a = t.Args;
            if (fn == null) return "native" + t.NativeIndex + "(" + Args(a, null) + ")";
            if (fn.IsOperator && TryOperator(fn, a, out string op, out prec)) return op;
            string name = fn.Name;
            return name + "(" + Args(a, Params(fn)) + ")";
        }

        bool TryOperator(UFunction fn, List<Token> a, out string text, out int prec)
        {
            prec = 0;
            text = null;
            {
                string sym = fn.FriendlyName;
                if (a.Count == 1)
                {
                    string s = Print(a[0], null, out int cp);
                    if (cp > 0) s = "(" + s + ")";
                    // Post-operator: operator, not PreOperator, precedence 0 (e.g. Object.AddAdd_Int "++").
                    if (!fn.IsPreOperator && fn.OperatorPrecedence == 0) { text = s + sym; return true; }
                    // "- -x" must not print as "--x".
                    if ((sym == "-" || sym == "!" || sym == "+") && (s.StartsWith("-", StringComparison.Ordinal) || s.StartsWith("+", StringComparison.Ordinal) || s.StartsWith("!", StringComparison.Ordinal))) s = "(" + s + ")";
                    text = sym + s;
                    return true;
                }
                if (a.Count == 2)
                {
                    prec = fn.OperatorPrecedence > 0 ? fn.OperatorPrecedence : 1;
                    var lh = EnumOf(TypeOf(Unwrap(a[0])));
                    var rh = EnumOf(TypeOf(Unwrap(a[1])));
                    text = Bin(a[0], sym, a[1], prec, rh, lh);
                    return true;
                }
            }
            return false;
        }

        static Token Unwrap(Token t)
        {
            while ((t.Op == TokenOp.Conversion && IsImplicitConversion(t.Text)) || t.Op == TokenOp.Skip || t.Op == TokenOp.BoolVariable)
                t = t.Args[0];
            return t;
        }

        string Final(Token t, IReadOnlyList<string> hint, out int prec)
        {
            prec = 0;
            var f = Function(t.ObjRef);
            // Script-defined operators (e.g. Object plane operators) are called as final functions.
            if (f != null && f.IsOperator && TryOperator(f, t.Args, out string op, out prec)) return op;
            string name = Obj(t.ObjRef);
            string prefix = "";
            if (_reg.Resolve(_pkg, t.ObjRef, out var fp, out var fe))
            {
                name = fe.Name;
                // A final-call token to a function that is not declared final is an explicit Super call.
                string calleeClass = ClassNameOfExport(fp, fe);
                bool superCall = f != null && _cls != null &&
                    ((f.FunctionFlags & (FunctionFlagBits.Final | FunctionFlagBits.Static)) == 0 ||
                     // static functions are always called final; same name in another class = Super call
                     (f.FunctionFlags & FunctionFlagBits.Static) != 0 && string.Equals(fe.Name, _owner.Name, StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(calleeClass, _cls.Name, StringComparison.OrdinalIgnoreCase));
                if (superCall)
                {
                    // Super.F() calls the nearest definition in the superclass chain; Super(X) names another one.
                    var nearest = _cls.Super != null ? FindFunction(_cls.Super, fe.Name) : null;
                    bool direct = nearest != null && ReferenceEquals(nearest.Export, fe) ||
                                  string.Equals(calleeClass, _cls.Name, StringComparison.OrdinalIgnoreCase);
                    prefix = direct ? "Super." : "Super(" + calleeClass + ").";
                }
            }
            return prefix + name + "(" + Args(t.Args, Params(f)) + ")";
        }

        static string ClassNameOfExport(Package pkg, ExportEntry e)
        {
            int o = e.Outer;
            for (int guard = 0; o > 0 && guard < 64; guard++)
            {
                var oe = pkg.Exports[o - 1];
                if (oe.ClassName == "Class") return oe.Name;
                o = oe.Outer;
            }
            return "";
        }

        /// <summary>Key identifying the variable a token names (local/instance), or null.</summary>
        public static string VarKey(Token t)
        {
            if (t == null) return null;
            if (t.Op == TokenOp.BoolVariable) t = t.Args[0];
            switch (t.Op)
            {
                case TokenOp.LocalVariable: return "L" + t.ObjRef;
                case TokenOp.InstanceVariable: return "I" + t.ObjRef;
                default: return null;
            }
        }

        /// <summary>
        /// Variable a for-loop step changes: ++, --, +=, -=, *=, /= on a variable, or "v = v op x". Null otherwise.
        /// </summary>
        public string StepVar(Token t)
        {
            if (t.Op == TokenOp.Let)
            {
                string v = VarKey(t.Args[0]);
                var r = t.Args[1];
                if (v != null && r.Op == TokenOp.NativeCall && r.Args.Count == 2 && _reg.NativeFunction(r.NativeIndex)?.IsOperator == true &&
                    VarKey(Unwrap(r.Args[0])) == v)
                    return v;
                return null;
            }
            return ModifiedVar(t);
        }

        /// <summary>Variable a statement assigns or steps (Let, ++, --, +=, -=, *=, /=), or null.</summary>
        public string ModifiedVar(Token t)
        {
            if (t.Op == TokenOp.Let || t.Op == TokenOp.LetBool) return VarKey(t.Args[0]);
            if (t.Op == TokenOp.NativeCall && t.Args.Count >= 1)
            {
                var fn = _reg.NativeFunction(t.NativeIndex);
                if (fn != null && fn.IsOperator)
                {
                    string s = fn.FriendlyName ?? "";
                    if (s == "++" || s == "--" || (s.Length == 2 && s[1] == '=' && "+-*/".IndexOf(s[0]) >= 0))
                        return VarKey(t.Args[0]);
                }
            }
            return null;
        }
    }
}
