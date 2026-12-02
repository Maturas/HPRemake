using System.Collections.Generic;
using System.Text;
using Unreal.Formats.Core;

namespace Unreal.Formats.Script.Bytecode
{
    /// <summary>
    /// Parses a UStruct's token-serialised bytecode from disk into expression trees, tracking the in-memory
    /// offset: object and name references are compact indices on disk but 4 bytes in memory, so the on-disk
    /// end of a script is only known by walking it to exactly <c>ScriptSize</c> in-memory bytes
    /// (Core.dll!0x2d15 UStruct::Serialize loops Core.dll!0x2bdc0 UStruct::SerializeExpr until iCode == ScriptSize).
    /// </summary>
    public sealed class BytecodeWalker
    {
        readonly Package _pkg;
        readonly UReader _r;
        readonly TokenTable _table;
        readonly int[] _histogram;
        int _mem;

        BytecodeWalker(Package pkg, UReader r, TokenTable table, int[] histogram)
        {
            _pkg = pkg;
            _r = r;
            _table = table;
            _histogram = histogram;
        }

        /// <summary>
        /// Walks <paramref name="scriptSize"/> in-memory bytes starting at the reader position; the reader is left
        /// at the on-disk end. Throws <see cref="UFormatException"/> on an unknown token or a size mismatch.
        /// </summary>
        /// <param name="histogram">Optional 256-entry opcode histogram (natives counted by first byte; the
        /// 0x16 that ends a parameter list is not counted, matching tools/hp1/validate_script.py).</param>
        public static List<Token> Walk(Package pkg, UReader r, int scriptSize, TokenTable table = null, int[] histogram = null)
        {
            var w = new BytecodeWalker(pkg, r, table ?? TokenTable.ForVersion(pkg.Version), histogram);
            var statements = new List<Token>();
            while (w._mem < scriptSize)
                statements.Add(w.Expr());
            if (w._mem != scriptSize)
                throw new UFormatException($"script size mismatch: walked {w._mem} in-memory bytes, ScriptSize {scriptSize}");
            return statements;
        }

        byte U8() { _mem += 1; return _r.U8(); }
        int U16() { _mem += 2; return _r.U16(); }
        int I32() { _mem += 4; return _r.I32(); }
        float F32() { _mem += 4; return _r.F32(); }
        int Obj() { _mem += 4; return _r.Index(); }
        string NameRef() { _mem += 4; return _pkg.NameAt(_r.Index()); }

        void Params(Token t)
        {
            var args = new List<Token>();
            while (true)
            {
                if (_r.Position >= _r.Limit) throw new UFormatException($"parameter list runs past the export end at 0x{_r.Position:X}");
                if (_r.Data[_r.Position] == 0x16) { U8(); break; } // EX_EndFunctionParms
                args.Add(Expr());
            }
            t.Args = args;
        }

        Token Expr()
        {
            var t = new Token { Mem = _mem, Disk = _r.Position };
            byte code = U8();
            t.Code = code;
            if (_histogram != null) _histogram[code]++;
            var op = _table[code];
            t.Op = op;
            switch (op)
            {
                case TokenOp.NativeCall:
                    // Core.dll!0x2bdc0: 0x60..0x6F = extended native (one more byte), >= 0x70 = native index = opcode.
                    t.NativeIndex = code >= 0x70 ? code : ((code - 0x60) << 8) | U8();
                    Params(t);
                    break;
                case TokenOp.LocalVariable: case TokenOp.InstanceVariable: case TokenOp.DefaultVariable:
                case TokenOp.NativeParm: case TokenOp.ObjectConst:
                    t.ObjRef = Obj();
                    break;
                case TokenOp.Return: case TokenOp.GotoLabel: case TokenOp.EatString: case TokenOp.DynArrayLength:
                case TokenOp.BoolVariable:
                    // EatString: one expression, no skip word in HP1 (docs/analysis/HP1.md §4.1).
                    // BoolVariable: HP1's serializer lists 0x2D among the operand-less tokens and lets the
                    // following variable token serialise on its own; the bytes are identical, and the
                    // interpreter evaluates that variable as BoolVariable's operand, so it is parsed as one here.
                    t.Args = One(Expr());
                    break;
                case TokenOp.Conversion:
                    t.Text = _table.ConversionName(code);
                    t.Args = One(Expr());
                    break;
                case TokenOp.Switch:
                    t.ByteValue = U8();
                    t.Args = One(Expr());
                    break;
                case TokenOp.Jump:
                    t.Word = U16();
                    break;
                case TokenOp.JumpIfNot: case TokenOp.Assert: case TokenOp.Skip:
                    t.Word = U16();
                    t.Args = One(Expr());
                    break;
                case TokenOp.Case:
                    t.Word = U16();
                    if (t.Word != 0xFFFF) t.Args = One(Expr());
                    break;
                case TokenOp.Stop: case TokenOp.Nothing: case TokenOp.EndFunctionParms: case TokenOp.Self:
                case TokenOp.IntZero: case TokenOp.IntOne: case TokenOp.True: case TokenOp.False:
                case TokenOp.NoObject: case TokenOp.IteratorPop: case TokenOp.IteratorNext:
                    break;
                case TokenOp.LabelTable:
                    // Core.dll!0x2bdc0 case 0xc: {FName, i32} pairs until the name None.
                    t.Labels = new List<KeyValuePair<string, int>>();
                    while (true)
                    {
                        string n = NameRef();
                        int off = I32();
                        if (string.Equals(n, "None", System.StringComparison.OrdinalIgnoreCase)) break;
                        t.Labels.Add(new KeyValuePair<string, int>(n, off));
                    }
                    break;
                case TokenOp.Let: case TokenOp.DynArrayElement: case TokenOp.LetBool: case TokenOp.ArrayElement:
                case TokenOp.LetDelegate:
                    t.Args = new List<Token>(2) { Expr(), Expr() };
                    break;
                case TokenOp.New:
                    t.Args = new List<Token>(4) { Expr(), Expr(), Expr(), Expr() };
                    break;
                case TokenOp.ClassContext: case TokenOp.Context:
                {
                    var obj = Expr();
                    t.Word = U16();
                    t.ByteValue = U8();
                    t.Args = new List<Token>(2) { obj, Expr() };
                    break;
                }
                case TokenOp.MetaCast: case TokenOp.DynamicCast: case TokenOp.StructMember:
                    t.ObjRef = Obj();
                    t.Args = One(Expr());
                    break;
                case TokenOp.VirtualFunction: case TokenOp.GlobalFunction:
                    t.NameValue = NameRef();
                    Params(t);
                    break;
                case TokenOp.FinalFunction:
                    t.ObjRef = Obj();
                    Params(t);
                    break;
                case TokenOp.IntConst:
                    t.IntValue = I32();
                    break;
                case TokenOp.FloatConst:
                    t.FloatValue = F32();
                    break;
                case TokenOp.StringConst:
                {
                    // Zero-terminated 8-bit string (Core.dll!0x2bdc0 case 0x1f).
                    var sb = new StringBuilder();
                    byte b;
                    while ((b = U8()) != 0) sb.Append((char)b);
                    t.Text = sb.ToString();
                    break;
                }
                case TokenOp.UnicodeStringConst:
                {
                    var sb = new StringBuilder();
                    int c;
                    while ((c = U16()) != 0) sb.Append((char)c);
                    t.Text = sb.ToString();
                    break;
                }
                case TokenOp.NameConst: case TokenOp.DelegateProperty:
                    t.NameValue = NameRef();
                    break;
                case TokenOp.RotationConst:
                    t.Ints = new[] { I32(), I32(), I32() };
                    break;
                case TokenOp.VectorConst:
                    t.Floats = new[] { F32(), F32(), F32() };
                    break;
                case TokenOp.ByteConst: case TokenOp.IntConstByte:
                    t.ByteValue = U8();
                    break;
                case TokenOp.Iterator:
                    t.Args = One(Expr());
                    t.Word = U16();
                    break;
                case TokenOp.StructCmpEq: case TokenOp.StructCmpNe:
                    t.ObjRef = Obj();
                    t.Args = new List<Token>(2) { Expr(), Expr() };
                    break;
                case TokenOp.PrimitiveCast:
                    t.ByteValue = U8();
                    t.Text = TokenTable.CastName(t.ByteValue);
                    t.Args = One(Expr());
                    break;
                case TokenOp.DynArrayInsert: case TokenOp.DynArrayRemove:
                    t.Args = new List<Token>(3) { Expr(), Expr(), Expr() };
                    break;
                case TokenOp.DebugInfo:
                    t.Ints = new[] { I32(), I32(), I32(), U8() };
                    break;
                case TokenOp.DelegateFunction:
                    t.ObjRef = Obj();
                    t.NameValue = NameRef();
                    Params(t);
                    break;
                default:
                    throw new UFormatException($"unknown token 0x{code:X2} ({_table.Name}) at file 0x{t.Disk:X}, script offset 0x{t.Mem:X}");
            }
            t.MemEnd = _mem;
            return t;
        }

        static List<Token> One(Token t) => new List<Token>(1) { t };
    }
}
