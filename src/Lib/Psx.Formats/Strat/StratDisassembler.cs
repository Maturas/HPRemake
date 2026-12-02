using System.Collections.Generic;
using System.Text;

namespace Psx.Formats.Strat
{
    public struct StratInstruction
    {
        public int Offset;   // absolute WAD offset of the opcode word
        public int Op;
        public int Arg;      // (s32)word >> 16 (meaningful for base ops)
        public uint[] Operands;
        public bool Bad;     // op beyond the table: undecodable
        public string Text;
        public int Next => Offset + 4 + 4 * (Operands?.Length ?? 0);
    }

    /// <summary>
    /// Recursive-traversal disassembler for strat bytecode. Port of tools/ps1/asl.py `sweep` (same traversal order,
    /// same operand rules) so the census numbers match the analysis (HP1 665,664 instructions / 2 undecodable).
    /// </summary>
    public static class StratDisassembler
    {
        public static Dictionary<int, StratInstruction> Sweep(byte[] d, int lo, int hi, IEnumerable<int> starts, int nops, bool withText = false)
        {
            var seen = new Dictionary<int, StratInstruction>();
            var work = new List<int>(starts);
            uint W(long p) => p >= 0 && p + 4 <= d.Length ? Bin.U32(d, (int)p) : 0;
            int S(long p) => (int)W(p);
            while (work.Count > 0)
            {
                long p = work[work.Count - 1];
                work.RemoveAt(work.Count - 1);
                while (lo <= p && p < hi && !seen.ContainsKey((int)p))
                {
                    uint w = W(p);
                    int op = (int)(w & 0xFFFF), arg = (int)w >> 16;
                    if (op >= nops)
                    {
                        seen[(int)p] = new StratInstruction { Offset = (int)p, Op = op, Arg = arg, Operands = new uint[0], Bad = true, Text = withText ? "?? 0x" + w.ToString("X8") : null };
                        break;
                    }
                    long nxt = p + 4;
                    uint[] ops = new uint[0];
                    StringBuilder txt = withText ? new StringBuilder(Opcodes.Name(op)) : null;
                    bool stop = false;
                    if (op < Opcodes.ExtFirst)
                    {
                        if (op == 0x02 || op == 0x03)
                        {
                            uint n = W(nxt); nxt += 4;
                            for (uint k = 0; k < n && nxt < d.Length; k++)
                            {
                                uint e = W(nxt) & 0xFFFF; nxt += 4;
                                if (e == 0x45 || e == 0xE2) nxt += 4;
                            }
                            txt?.Append(" n=").Append(n);
                        }
                        else if (op == 0x0C)
                        {
                            int rel = S(nxt), slot = S(nxt + 4);
                            long rec = nxt + 4 + (long)rel * 4;
                            nxt += 8;
                            if (lo <= rec && rec < hi - 8)
                            {
                                long tgt = nxt + (long)S(rec + 8) * 4 - 4;
                                txt?.Append(" slot=").Append(slot).Append(" type=0x").Append(W(rec).ToString("X")).Append(" value=0x").Append(W(rec + 4).ToString("X")).Append(" handler=").Append(tgt.ToString("X6"));
                                Push(work, tgt);
                            }
                            else txt?.Append(" slot=").Append(slot).Append(" rec=").Append(rec.ToString("X6"));
                        }
                        else if ((op >= 0x10 && op <= 0x16) || op == 0x2B)
                        {
                            long tgt = nxt + (long)arg * 4;
                            txt?.Append(' ').Append(tgt.ToString("X6"));
                            Push(work, tgt);
                            if (op == 0x16 || op == 0x2B) stop = true;
                        }
                        else if (op == 0x17)
                        {
                            long t = nxt + (long)arg * 4;
                            uint cnt = W(t + 4);
                            long q = t + 8;
                            txt?.Append(" table=").Append(t.ToString("X6"));
                            for (uint k = 0; k < cnt && k < 64; k++)
                            {
                                long val;
                                if ((W(q) & 0xFFFF) == 0x44) { val = S(q) >> 16; q += 4; }
                                else { val = W(q + 4); q += 8; }
                                long tgt = nxt + (long)W(q) * 4;
                                q += 4;
                                txt?.Append(' ').Append(val).Append("->").Append(tgt.ToString("X6"));
                                Push(work, tgt);
                            }
                        }
                        else txt?.Append(' ').Append(arg);
                    }
                    else
                    {
                        int k = Opcodes.InlineWords(op);
                        ops = new uint[k];
                        for (int i = 0; i < k; i++) ops[i] = W(nxt + 4 * i);
                        nxt += 4 * k;
                        if (op == 0xB2) stop = true;
                        if (txt != null)
                        {
                            if (op == 0xCF) txt.Append(" marker=0x").Append(ops[0].ToString("X")).Append(" data=").Append((nxt + (int)ops[1]).ToString("X6"));
                            else foreach (var v in ops) txt.Append(" 0x").Append(v.ToString("X"));
                        }
                    }
                    seen[(int)p] = new StratInstruction { Offset = (int)p, Op = op, Arg = arg, Operands = ops, Text = txt?.ToString() };
                    if (stop) break;
                    p = nxt;
                }
            }
            return seen;
        }

        static void Push(List<int> work, long tgt)
        {
            if (tgt >= int.MinValue && tgt <= int.MaxValue) work.Add((int)tgt);
        }

        /// <summary>Printable NUL-terminated strings (&gt;= 4 chars) embedded in a strat block: its name and debug text. The first is the strat name.</summary>
        public static List<string> BlockStrings(byte[] d, int p, int nwords)
        {
            var o = new List<string>();
            var sb = new StringBuilder();
            int end = p + nwords * 4;
            for (int i = p; i <= end; i++)
            {
                byte b = i < end ? d[i] : (byte)0;
                if (i < end && b >= 0x20 && b <= 0x7E) { sb.Append((char)b); continue; }
                if (sb.Length >= 4) o.Add(sb.ToString());
                sb.Clear();
            }
            return o;
        }
    }
}
