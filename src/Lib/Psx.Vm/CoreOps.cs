using System;
using Psx.Formats.Strat;
using F = Psx.Vm.StratField;

namespace Psx.Vm
{
    /// <summary>
    /// The ported opcode handlers (P1.0 skeleton: stack, arithmetic, control flow, variables, wait/end and the
    /// self-modifying push_dataptr). Each cites its HP1 handler (EURO1.GAM!address); HP2 shares these handlers
    /// unless noted (460 of 521 byte-identical). Values are 20.12 fixed point; comparisons push 0/1 (not 0x1000).
    /// </summary>
    public static class CoreOps
    {
        public static void Register(StratVm vm)
        {
            var b = vm.Base;
            b[0x00] = (v, s, a) => { };                                                         // !0x42754 nop
            b[0x01] = (v, s, a) => v.SetFlags(s, a != 0 ? v.Flags(s) | 0x1000000 : v.Flags(s) & 0xFEFFFFFF); // !0x3B6A8
            b[0x04] = (v, s, a) => v.Push(s, v.Ram.S32(Locals(v, s) + (uint)(a * 4)));             // !0x3E8F4 push_local
            b[0x05] = (v, s, a) => v.Push(s, v.Ram.S32(Pc(v, s) + (uint)(a * 4)));                 // !0x3E9F8 push_pcrel (pc = next word)
            b[0x06] = (v, s, a) => v.Push(s, v.Global(a));                                        // !0x3E880 push_global
            b[0x08] = (v, s, a) => v.Push(s, Locals(v, s) + (uint)(a * 4));                        // !0x3E8D4 addr_local
            b[0x09] = (v, s, a) => v.Push(s, Pc(v, s) + (uint)(a * 4));                            // !0x3E9D8 addr_pcrel
            b[0x0A] = (v, s, a) => v.Push(s, v.GlobalAddr(a));                                    // !0x3E85C addr_global
            b[0x10] = (v, s, a) => { Call(v, s, a); Yield(v, s); };                                // !0x3EF60 call_yield
            b[0x11] = (v, s, a) => Call(v, s, a);                                                 // !0x3EF34 call
            b[0x12] = (v, s, a) => { if (v.Pop(s) == 0) Jump(v, s, a); Yield(v, s); };            // !0x3F014 jz_yield
            b[0x13] = (v, s, a) => { if (v.Pop(s) != 0) Jump(v, s, a); Yield(v, s); };            // !0x3F0C8 jnz_yield
            b[0x14] = (v, s, a) => { if (v.Pop(s) == 0) Jump(v, s, a); };                         // !0x3F058 jz
            b[0x15] = (v, s, a) => { if (v.Pop(s) != 0) Jump(v, s, a); };                         // !0x3F090 jnz
            b[0x16] = (v, s, a) => Jump(v, s, a);                                                 // !0x3EF94 jmp
            b[0x2B] = (v, s, a) => { Jump(v, s, a); Yield(v, s); };                               // !0x3EFA8 jmp_yield
            // flag set/clear ops: arg != 0 sets the bit, 0 clears it
            FlagOp(vm, 0x2A, F.Flags, 0x20);        // !0x398A8
            FlagOp(vm, 0x2E, F.Flags, 0x10000000);  // !0x3AF6C
            FlagOp(vm, 0x2F, F.FlagsA0, 0x10000);   // !0x3AF9C
            FlagOp(vm, 0x31, F.FlagsA0, 2);         // !0x38598
            FlagOp(vm, 0x32, F.Flags, 0x80000000);  // !0x3813C
            FlagOp(vm, 0x33, F.FlagsA0, 0x100);     // !0x380DC
            FlagOp(vm, 0x34, F.FlagsA0, 0x200000);  // !0x3810C
            b[0x41] = (v, s, a) => v.Ram.W32(Locals(v, s) + (uint)(a * 4), v.Pop(s));              // !0x3EC80 pop_local
            b[0x42] = (v, s, a) => { int x = v.Pop(s); v.Ram.W32(Pc(v, s) + (uint)(a * 4), x); };  // !0x3ECA4 pop_pcrel
            b[0x43] = (v, s, a) => v.Ram.W32(v.GlobalAddr(a), v.Pop(s));                           // !0x3ECC8 pop_global
            b[0x44] = (v, s, a) => v.Push(s, a);                                                  // !0x3E7D4 push_imm (raw s16)

            Ext(vm, 0x45, (v, s) => v.Push(s, v.FetchInline(s)));                                 // !0x3E7B0 push_word
            Ext(vm, 0xD2, (v, s) => v.Push(s, v.FetchInline(s)));                                 // !0x3E7EC push_word2
            Ext(vm, 0x46, (v, s) => v.Poke(s, 1, -v.Peek(s)));                                    // !0x3C434 neg
            Ext(vm, 0x47, (v, s) => { uint p = (uint)v.Pop(s); v.Ram.W32(p, v.Ram.S32(p) + 0x1000); }); // !0x3EB74 inc *p
            Ext(vm, 0x48, (v, s) => { uint p = (uint)v.Pop(s); v.Ram.W32(p, v.Ram.S32(p) - 0x1000); }); // !0x3EBA0 dec *p
            Bin(vm, 0x49, (a, b2) => a + b2);                                                     // !0x55D44 add
            Bin(vm, 0x4A, (a, b2) => a - b2);                                                     // !0x55D6C sub
            Bin(vm, 0x4B, (a, b2) => (int)((long)a * b2 >> 12));                                  // !0x55E04 mul (64-bit product >> 12)
            Bin(vm, 0x4C, (a, b2) => b2 == 0 ? 0 : ((a << 8) / b2) << 4);                         // !0x3E1C8 div; // Not the original: /0 traps on the PS1, 0 here
            Bin(vm, 0x4E, (a, b2) => a == b2 ? 1 : 0);                                            // !0x55DB4 eq
            Bin(vm, 0x4F, (a, b2) => a < b2 ? 1 : 0);                                             // !0x3ED88 lt
            Bin(vm, 0x50, (a, b2) => a << ((int)((uint)b2 >> 12) & 31));                          // !0x3B824 shl (count in 20.12)
            Bin(vm, 0x51, (a, b2) => a >> ((int)((uint)b2 >> 12) & 31));                          // !0x3B858 shr (arithmetic)
            Bin(vm, 0x53, (a, b2) => b2 < a ? 1 : 0);                                             // !0x3ECF0 gt
            Ext(vm, 0xAE, (v, s) => v.Poke(s, 1, v.Peek(s) == 0 ? 1 : 0));                         // !0x55E40 not
            Bin(vm, 0xB5, (a, b2) => a != 0 && b2 != 0 ? 1 : 0);                                  // !0x55EA4 land
            Bin(vm, 0xB6, (a, b2) => a | b2);                                                     // !0x55E7C or
            Bin(vm, 0xB7, (a, b2) => a & b2);                                                     // !0x55ED4 and
            Bin(vm, 0xBA, (a, b2) => a != b2 ? 1 : 0);                                            // !0x55DDC ne
            Bin(vm, 0xBB, (a, b2) => a < b2 ? 0 : 1);                                             // !0x3ED54 ge
            Ext(vm, 0xD4, (v, s) => v.Poke(s, 1, Math.Abs(v.Peek(s))));                           // !0x3C45C abs
            Bin(vm, 0xD6, (a, b2) => b2 < a ? b2 : a);                                            // !0x37FF4 min
            Bin(vm, 0xD7, (a, b2) => a < b2 ? b2 : a);                                            // !0x37FAC max
            Ext(vm, 0xAC, (v, s) => v.Poke(s, 1, Sin(v, v.Peek(s) >> 12)));                        // !0x397BC sin (s16 table, 4096 steps)
            Ext(vm, 0xAD, (v, s) => v.Poke(s, 1, Sin(v, (v.Peek(s) >> 12) + 0x400)));              // cos = sin + quarter turn
            Ext(vm, 0xBD, Rand);                                                                  // !0x3B328 rand 0..n-1
            Ext(vm, 0xB2, (v, s) => v.Ram.W32(s + F.Pc, v.Pop(s)));                               // !0x3EA20 ret
            Ext(vm, 0x8A, (v, s) => { int n = v.Pop(s); Yield(v, s); v.Ram.W16(s + F.Wait, (short)(n >> 12)); }); // !0x3B7F8 wait_frames
            Ext(vm, 0x8D, (v, s) => v.SetFlags(s, v.Flags(s) | 6));                                // !0x3E788 end (yield + end)
            Ext(vm, 0xB3, (v, s) => v.SetFlags(s, v.Flags(s) | 6));                                // !0x3E79C end2
            Ext(vm, 0xCF, (v, s) =>                                                                // !0x3F10C entry: marker word, offset to the strat name string -> +0x20
            {
                v.FetchInline(s);
                uint rel = v.FetchInline(s);
                v.Ram.W32(s + F.Name, Pc(v, s) + rel);
            });
            Ext(vm, 0xB1, PushDataPtr);
            Ext(vm, 0x72, (v, s) => v.Ram.W32(s + 0x1C, v.Ram.U32(s + 0x14)));                    // !0x39A90 ref slot +0x1C = +0x14
        }

        static void FlagOp(StratVm vm, int op, uint field, uint bit) => vm.Base[op] = (v, s, a) =>
        {
            uint f = v.Ram.U32(s + field);
            v.Ram.W32(s + field, a != 0 ? f | bit : f & ~bit);
        };

        /// <summary>
        /// !0x3E810 push_dataptr: on first execution the handler rewrites its own opcode word to 0x45 (push_word) and adds
        /// the XSPD data base (HP1 _DAT_0007b528, HP2 _DAT_0007e100) to its operand, then pushes the operand. Every later
        /// execution runs push_word on the relocated operand. Reproduced on the VM's RAM copy; the rewrite is logged.
        /// </summary>
        public static void PushDataPtr(StratVm v, uint s)
        {
            uint pc = Pc(v, s);                     // operand word
            v.Ram.W32(pc - 4, 0x45);
            v.Ram.W32(pc, v.Ram.U32(pc) + v.Ram.U32(v.Game.DataBaseVar | PsxRam.Kseg0));
            v.SelfModified.Add(pc - 4);
            v.Push(s, v.FetchInline(s));
        }

        static void Rand(StratVm v, uint s)
        {
            uint n = (uint)v.Pop(s);
            uint r;
            if (n == 0) { v.Push(s, 0); return; }
            if ((n & (n - 1)) != 0)
            {
                r = n < 0x10000 ? v.NextRand() : v.NextRand() + v.NextRand() * 0x10000;
                v.Push(s, r % n);
                return;
            }
            // power-of-two branch of !0x3B328 (masking) // uncertain: body after the first branch not ported yet; mask used
            r = n < 0x10000 ? v.NextRand() : v.NextRand() + v.NextRand() * 0x10000;
            v.Push(s, r & (n - 1));
        }

        static int Sin(StratVm v, int index) => v.Sin(index);

        static uint Pc(StratVm v, uint s) => v.Ram.U32(s + F.Pc);
        static uint Locals(StratVm v, uint s) => v.Ram.U32(s + F.Locals);
        static void Yield(StratVm v, uint s) => v.SetFlags(s, v.Flags(s) | F.FYield);
        static void Jump(StratVm v, uint s, int a) => v.Ram.W32(s + F.Pc, Pc(v, s) + (uint)(a * 4));
        static void Call(StratVm v, uint s, int a) { v.Push(s, Pc(v, s)); Jump(v, s, a); }

        static void Ext(StratVm vm, int op, ExtOp h)
        {
            if (op - Opcodes.ExtFirst < vm.Ext.Length) vm.Ext[op - Opcodes.ExtFirst] = h;
        }

        /// <summary>Binary op on the two top cells: second = f(second, top), pop one (the handlers' pattern).</summary>
        static void Bin(StratVm vm, int op, Func<int, int, int> f) => Ext(vm, op, (v, s) =>
        {
            int top = v.Pop(s);
            v.Poke(s, 1, f(v.Peek(s), top));
        });

    }
}
