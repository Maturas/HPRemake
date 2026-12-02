using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Unreal.Formats.Script.Bytecode
{
    /// <summary>
    /// One parsed bytecode token with its operands. Offsets: <see cref="Mem"/> is the in-memory script offset
    /// that jump targets and label tables refer to; <see cref="Disk"/> is the absolute file offset.
    /// Which operand fields are used depends on <see cref="Op"/>:
    /// <list type="bullet">
    /// <item>ObjRef: Local/Instance/Default variable, NativeParm, ObjectConst, MetaCast/DynamicCast class,
    /// StructCmpEq/Ne and StructMember struct/member, FinalFunction function, DelegateFunction property.</item>
    /// <item>NameValue: VirtualFunction/GlobalFunction/DelegateFunction name, NameConst, DelegateProperty.</item>
    /// <item>Word: Jump/JumpIfNot target, Assert line, Case next-offset (0xFFFF = default), Skip size,
    /// Context/ClassContext skip size, Iterator end offset.</item>
    /// <item>ByteValue: Switch size, Context size, ByteConst/IntConstByte, PrimitiveCast code.</item>
    /// <item>IntValue: IntConst. FloatValue: FloatConst. Text: StringConst/UnicodeStringConst, Conversion name.</item>
    /// <item>Ints: RotationConst (Pitch, Yaw, Roll), DebugInfo. Floats: VectorConst (X, Y, Z).</item>
    /// <item>NativeIndex: NativeCall. Labels: LabelTable. Args: sub-expressions / call parameters, in order.</item>
    /// </list>
    /// </summary>
    public sealed class Token
    {
        public TokenOp Op;
        /// <summary>Raw opcode byte (first byte for extended natives).</summary>
        public byte Code;
        public int Mem;
        /// <summary>In-memory offset just after this token and its operands.</summary>
        public int MemEnd;
        public int Disk;

        public int ObjRef;
        public string NameValue;
        public int Word;
        public int ByteValue;
        public int IntValue;
        public float FloatValue;
        public string Text;
        public int[] Ints;
        public float[] Floats;
        public int NativeIndex;
        public List<KeyValuePair<string, int>> Labels;
        public List<Token> Args = Empty;

        internal static readonly List<Token> Empty = new List<Token>(0);

        /// <summary>Raw form: token name and operands, sub-expressions nested in brackets.</summary>
        public override string ToString()
        {
            var sb = new StringBuilder();
            AppendRaw(sb, null);
            return sb.ToString();
        }

        /// <summary>Appends the raw form; <paramref name="objName"/> optionally turns object references into names.</summary>
        public void AppendRaw(StringBuilder sb, Func<int, string> objName)
        {
            sb.Append(Op == TokenOp.Conversion ? Text : Op == TokenOp.NativeCall ? "Native" + NativeIndex : Op.ToString());
            var ops = new List<string>();
            var ci = CultureInfo.InvariantCulture;
            switch (Op)
            {
                case TokenOp.LocalVariable: case TokenOp.InstanceVariable: case TokenOp.DefaultVariable:
                case TokenOp.NativeParm: case TokenOp.ObjectConst: case TokenOp.FinalFunction:
                case TokenOp.MetaCast: case TokenOp.DynamicCast: case TokenOp.StructCmpEq: case TokenOp.StructCmpNe:
                case TokenOp.StructMember:
                    ops.Add(objName != null ? objName(ObjRef) : "obj " + ObjRef); break;
                case TokenOp.DelegateFunction:
                    ops.Add(objName != null ? objName(ObjRef) : "obj " + ObjRef); ops.Add("'" + NameValue + "'"); break;
                case TokenOp.VirtualFunction: case TokenOp.GlobalFunction: case TokenOp.NameConst: case TokenOp.DelegateProperty:
                    ops.Add("'" + NameValue + "'"); break;
                case TokenOp.Jump: case TokenOp.JumpIfNot: case TokenOp.Case: case TokenOp.Iterator:
                    ops.Add("0x" + Word.ToString("X4")); break;
                case TokenOp.Assert: ops.Add("line " + Word); break;
                case TokenOp.Skip: ops.Add("skip " + Word); break;
                case TokenOp.Context: case TokenOp.ClassContext: ops.Add("skip " + Word); ops.Add("size " + ByteValue); break;
                case TokenOp.Switch: ops.Add("size " + ByteValue); break;
                case TokenOp.ByteConst: case TokenOp.IntConstByte: ops.Add(ByteValue.ToString(ci)); break;
                case TokenOp.PrimitiveCast: ops.Add(TokenTable.CastName(ByteValue)); break;
                case TokenOp.IntConst: ops.Add(IntValue.ToString(ci)); break;
                case TokenOp.FloatConst: ops.Add(FloatValue.ToString("R", ci)); break;
                case TokenOp.StringConst: case TokenOp.UnicodeStringConst: ops.Add(Quote(Text)); break;
                case TokenOp.RotationConst: case TokenOp.DebugInfo: ops.Add(string.Join(",", Ints)); break;
                case TokenOp.VectorConst:
                    ops.Add(string.Join(",", Array.ConvertAll(Floats, f => f.ToString("R", ci)))); break;
                case TokenOp.LabelTable:
                    foreach (var l in Labels) ops.Add(l.Key + "=0x" + l.Value.ToString("X4"));
                    break;
            }
            if (ops.Count > 0) sb.Append(' ').Append(string.Join(" ", ops));
            if (Args.Count > 0)
            {
                sb.Append(" [");
                for (int i = 0; i < Args.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    Args[i].AppendRaw(sb, objName);
                }
                sb.Append(']');
            }
        }

        internal static string Quote(string s)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        /// <summary>Visits this token and all sub-tokens depth-first.</summary>
        public IEnumerable<Token> Walk()
        {
            yield return this;
            foreach (var a in Args)
                foreach (var t in a.Walk())
                    yield return t;
        }
    }
}
