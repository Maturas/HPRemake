using System;

namespace Unreal.Formats.Script.Bytecode
{
    /// <summary>Semantic bytecode token (independent of its opcode byte, which differs per version).</summary>
    public enum TokenOp
    {
        Unknown = 0,
        LocalVariable, InstanceVariable, DefaultVariable, Return, Switch, Jump, JumpIfNot, Stop, Assert, Case,
        Nothing, LabelTable, GotoLabel, EatString, Let, DynArrayElement, New, ClassContext, MetaCast, LetBool,
        EndFunctionParms, Self, Skip, Context, ArrayElement, VirtualFunction, FinalFunction, IntConst, FloatConst,
        StringConst, ObjectConst, NameConst, RotationConst, VectorConst, ByteConst, IntZero, IntOne, True, False,
        NativeParm, NoObject, IntConstByte, BoolVariable, DynamicCast, Iterator, IteratorPop, IteratorNext,
        StructCmpEq, StructCmpNe, UnicodeStringConst, StructMember, DynArrayLength, GlobalFunction,
        /// <summary>UE1 primitive conversion (one token per conversion; name in <see cref="Token.Text"/>).</summary>
        Conversion,
        /// <summary>UE2: PrimitiveCast(castcode u8, expr).</summary>
        PrimitiveCast,
        DynArrayInsert, DynArrayRemove, DebugInfo, DelegateFunction, DelegateProperty, LetDelegate,
        /// <summary>Native function call (opcode ≥ 0x70, or extended 0x60-0x6F + byte); index in <see cref="Token.NativeIndex"/>.</summary>
        NativeCall,
    }

    /// <summary>
    /// Opcode → token mapping for one package version family.
    /// <list type="bullet">
    /// <item><b>v76 (HP1)</b>: stock UE1 numbering. Verified against HP1's own serializer
    /// Core.dll!0x2bdc0 UStruct::SerializeExpr (cases 0x1b/0x38 = name + params, 0x39..0x5F = one expression,
    /// 0x37 = one expression) and by walking every HP1 script to its exact ScriptSize (docs/analysis/HP1.md §4.1).
    /// 0x5A StringToName is used 10× in HP1 (Core.dll has UObject::execStringToName).</item>
    /// <item><b>v79 (HP2)</b>: KnowWonder-shifted: 0x39 GlobalFunction, conversions 0x3A..0x46 one slot higher,
    /// 0x47..0x5A stock, 0x37 DynArrayLength, 0x5A StringToName; no 0x38 (docs/analysis/HP2.md §4 "Bytecode",
    /// docs/analysis/COMPARISON.md §2.3).</item>
    /// <item><b>v129 (HP3, UE2)</b>: tools/hp3/hp3lib.py TOK table (0x38 GlobalFunction, 0x39 PrimitiveCast,
    /// 0x40..0x45 dynamic-array/delegate tokens) — ported for completeness, not tested here.</item>
    /// </list>
    /// </summary>
    public sealed class TokenTable
    {
        public string Name { get; }
        readonly TokenOp[] _ops = new TokenOp[0x60];
        readonly string[] _conversions = new string[0x60];

        TokenTable(string name) { Name = name; }

        public TokenOp this[byte code] => code >= 0x60 ? TokenOp.NativeCall : _ops[code];

        /// <summary>Conversion name ("IntToFloat") for a <see cref="TokenOp.Conversion"/> opcode, else null.</summary>
        public string ConversionName(byte code) => code < 0x60 ? _conversions[code] : null;

        /// <summary>
        /// Table for a package version: ≤ 76 → <see cref="UE1"/> (HP1), 77..99 → <see cref="KnowWonderV79"/> (HP2),
        /// ≥ 100 → <see cref="UE2"/> (HP3). **Uncertain** range boundaries: only v76, v79 and v129 carry script in
        /// the three games; HP1's v61..v69 packages hold no bytecode.
        /// </summary>
        public static TokenTable ForVersion(int packageVersion) =>
            packageVersion <= 76 ? UE1 : packageVersion < 100 ? KnowWonderV79 : UE2;

        static readonly string[] StockConversions =
        {
            // 0x39.. stock UE1 order (RotatorToVector first). 0x46 is unused in HP1 (never occurs) — name **uncertain**.
            "RotatorToVector", "ByteToInt", "ByteToBool", "ByteToFloat", "IntToByte", "IntToBool", "IntToFloat",
            "BoolToByte", "BoolToInt", "BoolToFloat", "FloatToByte", "FloatToInt", "FloatToBool", "ObjectToInt",
            "ObjectToBool", "NameToBool", "StringToByte", "StringToInt", "StringToBool", "StringToFloat",
            "StringToVector", "StringToRotator", "VectorToBool", "VectorToRotator", "RotatorToBool", "ByteToString",
            "IntToString", "BoolToString", "FloatToString", "ObjectToString", "NameToString", "VectorToString",
            "RotatorToString", "StringToName",
        };

        // Declared after StockConversions: static initialisers run in textual order.
        public static readonly TokenTable UE1 = BuildUE1();
        public static readonly TokenTable KnowWonderV79 = BuildV79();
        public static readonly TokenTable UE2 = BuildUE2();

        static void Common(TokenTable t)
        {
            void S(int c, TokenOp op) => t._ops[c] = op;
            S(0x00, TokenOp.LocalVariable); S(0x01, TokenOp.InstanceVariable); S(0x02, TokenOp.DefaultVariable);
            S(0x04, TokenOp.Return); S(0x05, TokenOp.Switch); S(0x06, TokenOp.Jump); S(0x07, TokenOp.JumpIfNot);
            S(0x08, TokenOp.Stop); S(0x09, TokenOp.Assert); S(0x0A, TokenOp.Case); S(0x0B, TokenOp.Nothing);
            S(0x0C, TokenOp.LabelTable); S(0x0D, TokenOp.GotoLabel); S(0x0E, TokenOp.EatString); S(0x0F, TokenOp.Let);
            S(0x10, TokenOp.DynArrayElement); S(0x11, TokenOp.New); S(0x12, TokenOp.ClassContext);
            S(0x13, TokenOp.MetaCast); S(0x14, TokenOp.LetBool); S(0x16, TokenOp.EndFunctionParms);
            S(0x17, TokenOp.Self); S(0x18, TokenOp.Skip); S(0x19, TokenOp.Context); S(0x1A, TokenOp.ArrayElement);
            S(0x1B, TokenOp.VirtualFunction); S(0x1C, TokenOp.FinalFunction); S(0x1D, TokenOp.IntConst);
            S(0x1E, TokenOp.FloatConst); S(0x1F, TokenOp.StringConst); S(0x20, TokenOp.ObjectConst);
            S(0x21, TokenOp.NameConst); S(0x22, TokenOp.RotationConst); S(0x23, TokenOp.VectorConst);
            S(0x24, TokenOp.ByteConst); S(0x25, TokenOp.IntZero); S(0x26, TokenOp.IntOne); S(0x27, TokenOp.True);
            S(0x28, TokenOp.False); S(0x29, TokenOp.NativeParm); S(0x2A, TokenOp.NoObject);
            S(0x2C, TokenOp.IntConstByte); S(0x2D, TokenOp.BoolVariable); S(0x2E, TokenOp.DynamicCast);
            S(0x2F, TokenOp.Iterator); S(0x30, TokenOp.IteratorPop); S(0x31, TokenOp.IteratorNext);
            S(0x32, TokenOp.StructCmpEq); S(0x33, TokenOp.StructCmpNe); S(0x34, TokenOp.UnicodeStringConst);
            S(0x36, TokenOp.StructMember); S(0x37, TokenOp.DynArrayLength);
        }

        static TokenTable BuildUE1()
        {
            var t = new TokenTable("UE1 v76 (stock numbering)");
            Common(t);
            t._ops[0x38] = TokenOp.GlobalFunction;
            // Core.dll!0x2bdc0: every opcode 0x39..0x5F serialises as one sub-expression (conversion range).
            for (int c = 0x39; c < 0x60; c++)
            {
                t._ops[c] = TokenOp.Conversion;
                int i = c - 0x39;
                t._conversions[c] = i < StockConversions.Length ? StockConversions[i] : "Conversion" + c.ToString("X2");
            }
            return t;
        }

        static TokenTable BuildV79()
        {
            var t = new TokenTable("KnowWonder v79 (GlobalFunction 0x39, shifted conversions)");
            Common(t);
            t._ops[0x39] = TokenOp.GlobalFunction;
            // tools/hp2/uscript.py CONVERSIONS: 0x3A..0x46 = stock 0x39..0x45 shifted by one, 0x47..0x5A = stock.
            for (int c = 0x3A; c <= 0x46; c++) { t._ops[c] = TokenOp.Conversion; t._conversions[c] = StockConversions[c - 0x3A]; }
            for (int c = 0x47; c <= 0x5A; c++) { t._ops[c] = TokenOp.Conversion; t._conversions[c] = StockConversions[c - 0x39]; }
            return t;
        }

        static TokenTable BuildUE2()
        {
            var t = new TokenTable("UE2 v129");
            Common(t);
            t._ops[0x38] = TokenOp.GlobalFunction;
            t._ops[0x39] = TokenOp.PrimitiveCast;
            t._ops[0x40] = TokenOp.DynArrayInsert;
            t._ops[0x41] = TokenOp.DynArrayRemove;
            t._ops[0x42] = TokenOp.DebugInfo;
            t._ops[0x43] = TokenOp.DelegateFunction;
            t._ops[0x44] = TokenOp.DelegateProperty;
            t._ops[0x45] = TokenOp.LetDelegate;
            for (int c = 0x39; c < 0x5A; c++) t._conversions[c] = StockConversions[c - 0x39]; // PrimitiveCast sub-codes
            return t;
        }

        /// <summary>UE2 PrimitiveCast sub-code name (same numbering as the stock UE1 conversion opcodes).</summary>
        public static string CastName(int castCode) =>
            castCode >= 0x39 && castCode - 0x39 < StockConversions.Length ? StockConversions[castCode - 0x39] : "Cast" + castCode.ToString("X2");

        public override string ToString() => Name;
    }
}
