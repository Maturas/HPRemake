using System;
using System.Collections.Generic;
using Unreal.Formats.Script.Bytecode;

namespace Unreal.Formats.Script.Decompiler
{
    /// <summary>
    /// Rebuilds structured statements from the jump-based bytecode of one function or state (UE1 code generation:
    /// <c>if</c> = JumpIfNot over the then-block [+ Jump over the else-block]; <c>while</c> = JumpIfNot to the end +
    /// Jump back to the condition; <c>for</c> = init, while-shape, step before the back jump; <c>do..until</c> =
    /// backward JumpIfNot; <c>switch</c> = Switch + chained Case tokens, breaks jump to the end; <c>foreach</c> =
    /// Iterator(end) .. IteratorNext, IteratorPop at end; <c>continue</c> = jump to the loop's step/condition
    /// (foreach: IteratorNext + jump to the pop); state code ends with an implicit Stop and the label table).
    /// Anything that does not fit becomes <c>goto Lxxxx</c> and is counted in <see cref="Fallbacks"/>.
    /// </summary>
    public sealed class FunctionDecompiler
    {
        readonly IReadOnlyList<Token> _s;
        readonly ExprPrinter _p;
        readonly int _scriptEnd;
        readonly Dictionary<int, int> _index = new Dictionary<int, int>();
        readonly Dictionary<int, List<int>> _doLoops = new Dictionary<int, List<int>>();
        readonly HashSet<int> _doneDo = new HashSet<int>();
        readonly Dictionary<int, List<string>> _labels = new Dictionary<int, List<string>>();
        readonly HashSet<int> _labelsDone = new HashSet<int>();
        readonly bool _isStateCode;
        int _lastReal = -1;

        /// <summary>Unstructured jumps left as goto (0 = fully structured).</summary>
        public int Fallbacks { get; private set; }
        /// <summary>Goto target offsets that need a label (fallback only).</summary>
        public HashSet<int> GotoTargets { get; } = new HashSet<int>();

        sealed class Ctx
        {
            public Ctx Parent;
            public int Break = -1;
            public int Continue = -1;
            /// <summary>foreach: offset of the IteratorPop (IteratorNext + jump there = continue).</summary>
            public int ForEachEnd = -1;
        }

        public FunctionDecompiler(UStruct s, ExprPrinter printer)
        {
            _s = s.Script;
            _p = printer;
            _scriptEnd = s.ScriptSize;
            _isStateCode = s is UState;
            for (int i = 0; i < _s.Count; i++)
            {
                _index[_s[i].Mem] = i;
                var t = _s[i];
                if (t.Op == TokenOp.JumpIfNot && t.Word <= t.Mem)
                {
                    if (!_doLoops.TryGetValue(t.Word, out var l)) _doLoops[t.Word] = l = new List<int>();
                    l.Add(i);
                }
                if (t.Op == TokenOp.LabelTable)
                    foreach (var kv in t.Labels)
                    {
                        if (!_labels.TryGetValue(kv.Value, out var names)) _labels[kv.Value] = names = new List<string>();
                        names.Add(kv.Key);
                    }
            }
            // Unconditional back jumps that do not close a while/for (top is not a JumpIfNot to just after the jump):
            // condition-less loops ("while (true)", "for (;;)"), kept with the do-loops (same nesting rules).
            for (int j = 0; j < _s.Count; j++)
            {
                var t = _s[j];
                if (t.Op != TokenOp.Jump || t.Word > t.Mem || !_index.TryGetValue(t.Word, out int top)) continue;
                var head = _s[top];
                int after = j + 1 < _s.Count ? _s[j + 1].Mem : _scriptEnd;
                if (head.Op == TokenOp.JumpIfNot && head.Word == after) continue;
                if (!_doLoops.TryGetValue(t.Word, out var l)) _doLoops[t.Word] = l = new List<int>();
                l.Add(j);
            }
            foreach (var l in _doLoops.Values) l.Sort((x, y) => y.CompareTo(x)); // outermost (furthest) first
            _index[_scriptEnd] = _s.Count;
            // Last statement that is not padding (Nothing / label table / implicit trailing Stop or Return).
            for (int i = _s.Count - 1; i >= 0; i--)
            {
                var op = _s[i].Op;
                if (op == TokenOp.Nothing || op == TokenOp.LabelTable) continue;
                _lastReal = i;
                break;
            }
        }

        /// <summary>Structured body; labels are emitted as <see cref="StmtKind.Label"/> statements.</summary>
        public List<Stmt> Decompile()
        {
            var list = Block(0, _s.Count, null);
            // Labels for fallback gotos (and label-table entries never reached by Block, e.g. at the very end).
            if (GotoTargets.Count > 0) InsertGotoLabels(list);
            return list;
        }

        int IndexOf(int offset) => _index.TryGetValue(offset, out int i) ? i : -1;
        int OffsetAt(int index) => index < _s.Count ? _s[index].Mem : _scriptEnd;

        Stmt S(StmtKind k, int offset, string text = null) => new Stmt { Kind = k, Offset = offset, Text = text };

        void EmitLabels(int offset, List<Stmt> list)
        {
            if (!_labels.TryGetValue(offset, out var names) || !_labelsDone.Add(offset)) return;
            // Label tables list labels in reverse declaration order (hash chain); keep a stable order.
            var sorted = new List<string>(names);
            sorted.Reverse();
            foreach (var n in sorted) list.Add(S(StmtKind.Label, offset, n));
        }

        List<Stmt> Block(int from, int to, Ctx ctx)
        {
            var list = new List<Stmt>();
            int i = from;
            while (i < to)
            {
                var t = _s[i];
                EmitLabels(t.Mem, list);
                if (TryDoUntil(i, to, ctx, list, out int next)) { i = next; continue; }
                switch (t.Op)
                {
                    case TokenOp.JumpIfNot:
                        if (t.Word > t.Mem) { i = If(i, to, ctx, list); continue; }
                        Fallback(list, t, "if ( !(" + _p.Expr(t.Args[0]) + ") ) goto");
                        i++;
                        continue;
                    case TokenOp.Jump:
                        // A jump from the last statement of a block to the block's own end changes nothing
                        // (empty else bodies; jumps shared by nested ifs that end at the same place).
                        if (i == to - 1 && t.Word == OffsetAt(to) && t.Word > t.Mem && !IsLoopJump(t.Word, ctx)) { i++; continue; }
                        list.Add(JumpStmt(t, ctx, list));
                        i++;
                        continue;
                    case TokenOp.Iterator:
                        i = ForEach(i, to, ctx, list);
                        continue;
                    case TokenOp.Switch:
                        i = Switch(i, to, ctx, list);
                        continue;
                    case TokenOp.Return:
                        // The compiler ends every function with "return;" (Return + Nothing).
                        if (i == _lastReal && t.Args[0].Op == TokenOp.Nothing && !_isStateCode) { i++; continue; }
                        list.Add(S(StmtKind.Return, t.Mem, t.Args[0].Op == TokenOp.Nothing ? null : ReturnText(t)));
                        i++;
                        continue;
                    case TokenOp.Stop:
                        // State code ends with an implicit stop.
                        if (i == _lastReal) { i++; continue; }
                        list.Add(S(StmtKind.Stop, t.Mem));
                        i++;
                        continue;
                    case TokenOp.IteratorPop:
                        // "return" inside foreach pops the iterator first.
                        if (i + 1 < to && _s[i + 1].Op == TokenOp.Return) { i++; continue; }
                        list.Add(S(StmtKind.Comment, t.Mem, "iterator pop"));
                        Fallbacks++;
                        i++;
                        continue;
                    case TokenOp.IteratorNext:
                        if (i + 1 < to && _s[i + 1].Op == TokenOp.Jump && ForEachEnd(ctx) == _s[i + 1].Word)
                        {
                            list.Add(S(StmtKind.Continue, t.Mem));
                            i += 2;
                            continue;
                        }
                        list.Add(S(StmtKind.Comment, t.Mem, "iterator next"));
                        Fallbacks++;
                        i++;
                        continue;
                    case TokenOp.Nothing: case TokenOp.LabelTable: case TokenOp.EndFunctionParms:
                        i++;
                        continue;
                    case TokenOp.Case:
                        list.Add(S(StmtKind.Comment, t.Mem, "stray case"));
                        Fallbacks++;
                        i++;
                        continue;
                    default:
                        if (TryFor(i, to, ctx, list, out next)) { i = next; continue; }
                        list.Add(S(StmtKind.Expr, t.Mem, _p.Statement(t)));
                        i++;
                        continue;
                }
            }
            return list;
        }

        string ReturnText(Token t)
        {
            string s = _p.Statement(t);
            return s.StartsWith("return ", StringComparison.Ordinal) ? s.Substring(7) : s;
        }

        void Fallback(List<Stmt> list, Token t, string prefix)
        {
            Fallbacks++;
            GotoTargets.Add(t.Word);
            string target = "L" + t.Word.ToString("X4");
            if (t.Op == TokenOp.Jump) list.Add(S(StmtKind.Goto, t.Mem, target));
            else list.Add(S(StmtKind.Expr, t.Mem, prefix + " " + target));
        }

        static int ForEachEnd(Ctx ctx)
        {
            for (var c = ctx; c != null; c = c.Parent)
            {
                if (c.ForEachEnd >= 0) return c.ForEachEnd;
                if (c.Continue >= 0) return -1; // an inner loop owns "continue"
            }
            return -1;
        }

        Stmt JumpStmt(Token t, Ctx ctx, List<Stmt> list)
        {
            int target = t.Word;
            // Innermost breakable (loop or switch) and innermost loop (continue).
            for (var c = ctx; c != null; c = c.Parent)
                if (c.Break >= 0) { if (c.Break == target) return S(StmtKind.Break, t.Mem); break; }
            for (var c = ctx; c != null; c = c.Parent)
            {
                if (c.Continue >= 0) { if (c.Continue == target) return S(StmtKind.Continue, t.Mem); break; }
                if (c.ForEachEnd >= 0) break;
            }
            // A jump to the function's final "return;".
            int ti = IndexOf(target);
            if (ti == _lastReal && ti >= 0 && _s[ti].Op == TokenOp.Return && _s[ti].Args[0].Op == TokenOp.Nothing && !_isStateCode)
                return S(StmtKind.Return, t.Mem);
            Fallbacks++;
            GotoTargets.Add(target);
            return S(StmtKind.Goto, t.Mem, "L" + target.ToString("X4"));
        }

        bool TryDoUntil(int i, int to, Ctx ctx, List<Stmt> list, out int next)
        {
            next = i;
            if (!_doLoops.TryGetValue(_s[i].Mem, out var ends)) return false;
            foreach (int j in ends)
            {
                if (j >= to || j < i || _doneDo.Contains(j)) continue;
                _doneDo.Add(j);
                var c = new Ctx { Parent = ctx, Break = OffsetAt(j + 1), Continue = _s[j].Mem };
                var body = Block(i, j, c);
                if (_s[j].Op == TokenOp.Jump)
                    list.Add(new Stmt { Kind = StmtKind.While, Offset = _s[i].Mem, Body = body, Text = "true" });
                else
                    list.Add(new Stmt { Kind = StmtKind.DoUntil, Offset = _s[i].Mem, Body = body, Text = _p.Expr(_s[j].Args[0]) });
                next = j + 1;
                return true;
            }
            return false;
        }

        int If(int i, int to, Ctx ctx, List<Stmt> list)
        {
            var t = _s[i];
            int k = IndexOf(t.Word);
            string cond = _p.Expr(t.Args[0]);
            if (k < 0 || k > to)
            {
                Fallback(list, t, "if ( !(" + cond + ") ) goto");
                return i + 1;
            }
            if (k - 1 > i)
            {
                var last = _s[k - 1];
                if (last.Op == TokenOp.Jump)
                {
                    int j = last.Word;
                    if (j == t.Mem)
                    {
                        var c = new Ctx { Parent = ctx, Break = t.Word, Continue = last.Mem };
                        list.Add(new Stmt { Kind = StmtKind.While, Offset = t.Mem, Text = cond, Body = Block(i + 1, k - 1, c) });
                        return k;
                    }
                    // j == t.Word ("else" with an empty body, the jump lands where the else would start) is a plain
                    // if: Block drops a last-statement jump to the block's own end.
                    int toOff = OffsetAt(to);
                    if (j > t.Word && j <= toOff)
                    {
                        bool thenEmpty = k - 1 == i + 1;
                        if (!(thenEmpty && IsLoopJump(j, ctx)))
                        {
                            int m = IndexOf(j);
                            if (m >= k && m <= to)
                            {
                                var then = Block(i + 1, k - 1, ctx);
                                var els = Block(k, m, ctx);
                                list.Add(new Stmt { Kind = StmtKind.If, Offset = t.Mem, Text = cond, Body = then, Else = els });
                                return m;
                            }
                        }
                    }
                }
            }
            list.Add(new Stmt { Kind = StmtKind.If, Offset = t.Mem, Text = cond, Body = Block(i + 1, k, ctx) });
            return k;
        }

        static bool IsLoopJump(int target, Ctx ctx)
        {
            for (var c = ctx; c != null; c = c.Parent)
                if (c.Break == target || c.Continue == target || c.ForEachEnd == target) return true;
            return false;
        }

        bool TryFor(int i, int to, Ctx ctx, List<Stmt> list, out int next)
        {
            next = i;
            if (_s[i].Op != TokenOp.Let) return false;
            string v = _p.ModifiedVar(_s[i]);
            if (v == null) return false;
            if (i + 1 >= to) return false;
            var c = _s[i + 1];
            if (c.Op != TokenOp.JumpIfNot || c.Word <= c.Mem || _labels.ContainsKey(c.Mem) || _doLoops.ContainsKey(c.Mem)) return false;
            int k = IndexOf(c.Word);
            if (k < 0 || k > to || k - 2 <= i + 1) return false;
            var last = _s[k - 1];
            if (last.Op != TokenOp.Jump || last.Word != c.Mem) return false;
            var step = _s[k - 2];
            if (_p.StepVar(step) != v || _labels.ContainsKey(step.Mem)) return false;
            // The step must not be the target of a jump from outside the loop.
            var cx = new Ctx { Parent = ctx, Break = c.Word, Continue = step.Mem };
            var body = Block(i + 2, k - 2, cx);
            list.Add(new Stmt
            {
                Kind = StmtKind.For, Offset = _s[i].Mem, Init = _p.Statement(_s[i]), Text = _p.Expr(c.Args[0]),
                Step = _p.Statement(step), Body = body,
            });
            next = k;
            return true;
        }

        int ForEach(int i, int to, Ctx ctx, List<Stmt> list)
        {
            var t = _s[i];
            int e = IndexOf(t.Word);
            if (e < 0 || e > to || e <= i)
            {
                list.Add(S(StmtKind.Comment, t.Mem, "foreach (unstructured) " + _p.Expr(t.Args[0])));
                Fallbacks++;
                return i + 1;
            }
            int bodyEnd = e - 1 > i && _s[e - 1].Op == TokenOp.IteratorNext ? e - 1 : e;
            var c = new Ctx { Parent = ctx, Break = t.Word, ForEachEnd = t.Word };
            var body = Block(i + 1, bodyEnd, c);
            list.Add(new Stmt { Kind = StmtKind.ForEach, Offset = t.Mem, Text = _p.Expr(t.Args[0]), Body = body });
            return e < _s.Count && e < to && _s[e].Op == TokenOp.IteratorPop ? e + 1 : e;
        }

        int Switch(int i, int to, Ctx ctx, List<Stmt> list)
        {
            var t = _s[i];
            var hint = _p.TypeOf(Unwrap(t.Args[0]));
            var enumHint = hint != null && hint.Kind == PropertyKind.Byte ? hint.EnumValues : null;
            var caseIdx = new List<int>();
            int ci = i + 1;
            while (ci < to && _s[ci].Op == TokenOp.Case)
            {
                caseIdx.Add(ci);
                if (_s[ci].Word == 0xFFFF) break;
                int n = IndexOf(_s[ci].Word);
                if (n <= ci || n > to) break;
                ci = n;
            }
            if (caseIdx.Count == 0)
            {
                list.Add(S(StmtKind.Expr, t.Mem, "switch ( " + _p.Expr(t.Args[0]) + " ) /* no cases */"));
                Fallbacks++;
                return i + 1;
            }
            int lastCase = caseIdx[caseIdx.Count - 1];
            int lastOff = _s[lastCase].Mem;
            int toOff = OffsetAt(to);
            int endOff = -1;
            if (_s[lastCase].Word != 0xFFFF)
            {
                endOff = _s[lastCase].Word; // no default: the last case's "next" is the end
            }
            else
            {
                // Breaks of earlier cases jump to the end; a trailing break of the default jumps to the next statement.
                for (int j = i + 1; j < lastCase; j++)
                    if (_s[j].Op == TokenOp.Jump && _s[j].Word > lastOff && _s[j].Word <= toOff && (endOff < 0 || _s[j].Word < endOff))
                        endOff = _s[j].Word;
                if (endOff < 0)
                    for (int j = lastCase + 1; j < to; j++)
                        if (_s[j].Op == TokenOp.Jump && _s[j].Word == _s[j].MemEnd) { endOff = _s[j].Word; break; }
                if (endOff < 0) endOff = toOff;
            }
            int endIdx = IndexOf(endOff);
            if (endIdx < 0 || endIdx > to) endIdx = to;
            var c = new Ctx { Parent = ctx, Break = OffsetAt(endIdx) };
            var st = new Stmt { Kind = StmtKind.Switch, Offset = t.Mem, Text = _p.Expr(t.Args[0]), Cases = new List<SwitchCase>() };
            for (int n = 0; n < caseIdx.Count; n++)
            {
                var ct = _s[caseIdx[n]];
                int bodyEnd = n + 1 < caseIdx.Count ? caseIdx[n + 1] : endIdx;
                EmitLabels(ct.Mem, list);
                st.Cases.Add(new SwitchCase
                {
                    Value = ct.Word == 0xFFFF ? null : _p.Expr(ct.Args[0], enumHint),
                    Body = Block(caseIdx[n] + 1, bodyEnd, c),
                });
            }
            // The compiler closes every switch with a default case; an empty trailing one is implicit.
            var lc = st.Cases[st.Cases.Count - 1];
            if (lc.Value == null && lc.Body.Count == 0 && st.Cases.Count > 1) st.Cases.RemoveAt(st.Cases.Count - 1);
            list.Add(st);
            return endIdx;
        }

        static Token Unwrap(Token t)
        {
            while (t.Op == TokenOp.Conversion || t.Op == TokenOp.BoolVariable) t = t.Args[0];
            return t;
        }

        void InsertGotoLabels(List<Stmt> list)
        {
            for (int n = 0; n < list.Count; n++)
            {
                var s = list[n];
                if (GotoTargets.Remove(s.Offset) && s.Kind != StmtKind.Label)
                {
                    list.Insert(n, S(StmtKind.Label, s.Offset, "L" + s.Offset.ToString("X4")));
                    n++;
                }
                if (s.Body != null) InsertGotoLabels(s.Body);
                if (s.Else != null) InsertGotoLabels(s.Else);
                if (s.Cases != null) foreach (var c in s.Cases) InsertGotoLabels(c.Body);
            }
        }
    }
}
