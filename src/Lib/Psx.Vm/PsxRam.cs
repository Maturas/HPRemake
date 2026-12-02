using System;

namespace Psx.Vm
{
    /// <summary>
    /// Flat little-endian RAM for the strat VM. Strat bytecode manipulates raw pointers (addr_* ops push addresses,
    /// store_indirect writes through them, push_dataptr patches code), so the VM keeps every strat-visible object
    /// in one byte array addressed like the console: KSEG0 0x80000000 + offset (the low 23 bits index the array).
    /// Globals sit at the game's real address (HP1 0x8007C8C8), so global n = GlobalBase + 4n as in EURO1.GAM.
    /// // Not the original (P1.0): 8 MB instead of the PS1's 2 MB, because the XSPD chunk is loaded whole next to the
    /// // executable's data and the native heap layout is not reproduced; addresses above 2 MB never reach the strats as data.
    /// </summary>
    public sealed class PsxRam
    {
        public const uint Kseg0 = 0x80000000;
        public const int Size = 8 << 20;
        const uint Mask = Size - 1;
        public readonly byte[] Bytes = new byte[Size];

        public static int Index(uint addr) => (int)(addr & Mask);

        public int S32(uint a) { int i = Index(a); return Bytes[i] | Bytes[i + 1] << 8 | Bytes[i + 2] << 16 | Bytes[i + 3] << 24; }
        public uint U32(uint a) => (uint)S32(a);
        public short S16(uint a) { int i = Index(a); return (short)(Bytes[i] | Bytes[i + 1] << 8); }
        public byte U8(uint a) => Bytes[Index(a)];
        public ushort U16(uint a) => (ushort)S16(a);
        public sbyte S8(uint a) => (sbyte)Bytes[Index(a)];

        public void W32(uint a, int v)
        {
            int i = Index(a);
            Bytes[i] = (byte)v; Bytes[i + 1] = (byte)(v >> 8); Bytes[i + 2] = (byte)(v >> 16); Bytes[i + 3] = (byte)(v >> 24);
        }
        public void W32(uint a, uint v) => W32(a, (int)v);
        public void W16(uint a, short v) { int i = Index(a); Bytes[i] = (byte)v; Bytes[i + 1] = (byte)(v >> 8); }
        public void W8(uint a, byte v) => Bytes[Index(a)] = v;

        public void Load(uint addr, byte[] src, int offset, int count) => Buffer.BlockCopy(src, offset, Bytes, Index(addr), count);
        public void Clear(uint addr, int count) => Array.Clear(Bytes, Index(addr), count);
    }
}
