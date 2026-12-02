using Psx.Formats.Strat;
using F = Psx.Vm.StratField;

namespace Psx.Vm
{
    /// <summary>
    /// P1.1: progression flags (bit array !0x82695, per-map bit bank !0x82818, byte flags !0x82479), the per-strat
    /// auto-allocated flag slots, the level triple and model assignment. HP1 addresses.
    /// </summary>
    public static class GameOps
    {
        const uint FlagBits = 0x80082695, MapBits = 0x80082818, FlagBytes = 0x80082479;
        const uint ByteDst = 0x80077928, BitDst = 0x8007792A, ByteSrc = 0x8007792C, BitSrc = 0x8007792E, MapBank = 0x80077930;

        public static void Register(StratVm vm)
        {
            Ext(vm, 0x173, (v, s) => v.Push(s, ByteFlag(v, v.Pop(s) >> 12) << 12));                 // !0x37D8C get byte flag
            Ext(vm, 0x174, (v, s) => v.Push(s, BitFlag(v, v.Pop(s) >> 12) << 12));                  // !0x37DDC get flag
            Ext(vm, 0x175, (v, s) => { int x = v.Pop(s), n = v.Pop(s); SetByteFlag(v, n >> 12, x >> 12); }); // !0x37D04 set byte flag
            Ext(vm, 0x176, (v, s) => { int x = v.Pop(s), n = v.Pop(s); SetBitFlag(v, n >> 12, x); });       // !0x37D4C set flag
            Ext(vm, 0x1B7, (v, s) => v.Push(s, ByteFlag(v, OwnByte(v, s)) << 12));                   // !0x37EF4 own byte flag
            Ext(vm, 0x1B8, (v, s) => { int x = v.Pop(s); SetByteFlag(v, OwnByte(v, s), x >> 12); }); // !0x37E2C
            Ext(vm, 0x1B9, (v, s) => v.Push(s, BitFlag(v, OwnBit(v, s)) << 12));                     // !0x37F50 own flag
            Ext(vm, 0x1BA, (v, s) => { int x = v.Pop(s); SetBitFlag(v, OwnBit(v, s), x); });        // !0x37E90
            Ext(vm, 0x15E, (v, s) =>                                                                // !0x3AFCC a0 bit 0x80 from an inline word
            {
                uint w = v.FetchInline(s), f = v.Ram.U32(s + F.FlagsA0);
                v.Ram.W32(s + F.FlagsA0, w != 0 ? f | 0x80 : f & 0xFFFFFF7F);
            });
            Ext(vm, 0x54, SetModel);                                                                // !0x3EDB8 set model
        }

        static void Ext(StratVm vm, int op, ExtOp h)
        {
            if (op - Psx.Formats.Strat.Opcodes.ExtFirst < vm.Ext.Length) vm.Ext[op - Psx.Formats.Strat.Opcodes.ExtFirst] = h;
        }

        /// <summary>!0x3EDB8: model pointer -> +0xC8; a0 bit 0x20 when the model has a skeleton (+0x5C), flag 0x80 for single-part billboard models.</summary>
        static void SetModel(StratVm v, uint s)
        {
            uint m = (uint)v.Pop(s);
            v.Ram.W32(s + F.Model, m);
            uint a0 = v.Ram.U32(s + 0xA0);
            v.Ram.W32(s + 0xA0, m == 0 || v.Ram.U32(m + 0x5C) == 0 ? a0 & 0xFFFFFFDF : a0 | 0x20);
            bool bb = m != 0 && v.Ram.S32(m + 0x54) == 1 && (v.Ram.U16(v.Ram.U32(m + 0x58) + 0x12) & 0x100) != 0;
            v.SetFlags(s, bb ? v.Flags(s) | 0x80 : v.Flags(s) & 0xFFFFFF7F);
        }

        static int OwnByte(StratVm v, uint s)
        {
            if (v.Ram.S16(s + 0x152) == 0) v.Ram.W16(s + 0x152, (short)FlagByteCopy(v));
            return v.Ram.S16(s + 0x152);
        }

        static int OwnBit(StratVm v, uint s)
        {
            if (v.Ram.S16(s + 0xC2) == 0) v.Ram.W16(s + 0xC2, (short)FlagBitCopy(v));
            return v.Ram.S16(s + 0xC2);
        }

        /// <summary>!0x16E48: allocates the next auto byte flag, copying its saved value; returns the slot.</summary>
        public static int FlagByteCopy(StratVm v)
        {
            var r = v.Ram;
            int dst = r.U16(ByteDst), src = r.U16(ByteSrc);
            r.W8(FlagBytes + (uint)dst, r.U8(FlagBytes + (uint)src));
            r.W16(ByteSrc, (short)(src + 1)); r.W16(ByteDst, (short)(dst + 1));
            return dst;
        }

        /// <summary>!0x16E88: allocates the next auto bit flag, copying its saved value; returns the slot.</summary>
        public static int FlagBitCopy(StratVm v)
        {
            var r = v.Ram;
            int dst = r.U16(BitDst), src = r.U16(BitSrc);
            bool on = (r.U8(FlagBits + (uint)(src >> 3)) >> (src & 7) & 1) != 0;
            uint a = FlagBits + (uint)(dst >> 3);
            r.W8(a, on ? (byte)(r.U8(a) | 1 << (dst & 7)) : (byte)(r.U8(a) & ~(1 << (dst & 7))));
            r.W16(BitSrc, (short)(src + 1)); r.W16(BitDst, (short)(dst + 1));
            return dst;
        }

        /// <summary>!0x1706C: flag n; 200..255 are the current map's bank.</summary>
        public static int BitFlag(StratVm v, int n)
        {
            var r = v.Ram;
            if ((uint)(n - 200) < 0x38)
            {
                n += r.S16(MapBank) - 200;
                return r.U8(MapBits + (uint)(n >> 3)) >> (n & 7) & 1;
            }
            return r.U8(FlagBits + (uint)(n >> 3)) >> (n & 7) & 1;
        }

        /// <summary>!0x16F48.</summary>
        public static void SetBitFlag(StratVm v, int n, int on)
        {
            var r = v.Ram;
            uint baseA = FlagBits;
            if ((uint)(n - 200) < 0x38) { n += r.S16(MapBank) - 200; baseA = MapBits; }
            uint a = baseA + (uint)(n >> 3);
            r.W8(a, on != 0 ? (byte)(r.U8(a) | 1 << (n & 7)) : (byte)(r.U8(a) & ~(1 << (n & 7))));
        }

        public static int ByteFlag(StratVm v, int n) => v.Ram.S8(FlagBytes + (uint)n);   // !0x17054
        public static void SetByteFlag(StratVm v, int n, int x) => v.Ram.W8(FlagBytes + (uint)n, (byte)x); // !0x16F34

        /// <summary>
        /// Sets the current level (T, L, M; !0x82421..!0x82424) and runs !0x16D58 (game mode 3): the per-map flag bank
        /// and the auto-flag cursors from the per-map table at !0x6AC98 ({L, M, bytes, bits}).
        /// </summary>
        public static void EnterLevel(StratVm v, int t, int l, int m)
        {
            var r = v.Ram;
            r.W8(0x80082421, (byte)t); r.W8(0x80082422, (byte)l); r.W16(0x80082424, (short)m);
            if (v.Game.Game == PsxGame.HP2) { Hp2Layout.EnterLevel(v, l, m); return; }
            int bytes = 0x40, bits = 0x100;
            short bank = 0;
            int lastBytes = bytes, lastBits = bits;
            r.W16(ByteSrc, 0); r.W16(BitSrc, 0);
            uint p = 0x8006AC98;
            while (r.U32(p) != 0)
            {
                if (r.U32(p) == (uint)l && r.U32(p + 4) == (uint)m) { r.W16(ByteSrc, (short)bytes); r.W16(BitSrc, (short)bits); r.W16(MapBank, bank); }
                bank += 0x38;
                bytes += r.S32(p + 8); bits += r.S32(p + 12);
                lastBytes = bytes; lastBits = bits;
                p += 16;
            }
            if (l == 9) { r.W16(ByteSrc, (short)lastBytes); r.W16(BitSrc, (short)lastBits); }
            r.W16(ByteDst, (short)r.U16(ByteSrc));
            r.W16(BitDst, (short)r.U16(BitSrc));
        }
    }
}
