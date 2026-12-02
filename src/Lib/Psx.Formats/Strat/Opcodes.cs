using System.Collections.Generic;

namespace Psx.Formats.Strat
{
    /// <summary>
    /// Opcode names (ours, from the decompiled handlers; HP1 numbering, which HP2 keeps up to 0x208) and inline
    /// operand counts. Source: tools/ps1/asl.py BASE_NAMES/EXT_NAMES/EXT_INLINE and docs/analysis/HP1_PS1.md §4.2.
    /// Word format: op = w &amp; 0xFFFF, arg = (s32)w &gt;&gt; 16. Ops &lt; 0x45 take arg; ops &gt;= 0x45 take inline words.
    /// </summary>
    public static class Opcodes
    {
        public const int ExtFirst = 0x45;

        public static readonly Dictionary<int, string> BaseNames = new Dictionary<int, string>
        {
            [0x00] = "nop", [0x01] = "flag9c_1000000", [0x02] = "decl", [0x03] = "decl2", [0x04] = "push_local",
            [0x05] = "push_pcrel", [0x06] = "push_global", [0x07] = "push_var", [0x08] = "addr_local", [0x09] = "addr_pcrel",
            [0x0A] = "addr_global", [0x0B] = "addr_var", [0x0C] = "trigger_set", [0x0D] = "trigger_clear",
            [0x0E] = "trigger_hold", [0x0F] = "trigger_release", [0x10] = "call_yield", [0x11] = "call", [0x12] = "jz_yield",
            [0x13] = "jnz_yield", [0x14] = "jz", [0x15] = "jnz", [0x16] = "jmp", [0x17] = "switch",
            [0x18] = "push_parent_local", [0x19] = "addr_parent_local", [0x1A] = "push_parent_var", [0x1B] = "addr_parent_var",
            [0x1C] = "push_objA_var", [0x1D] = "addr_objA_var", [0x1E] = "push_objB_var", [0x1F] = "addr_objB_var",
            [0x20] = "push_objC_var", [0x21] = "addr_objC_var", [0x22] = "push_refE0_var", [0x23] = "addr_refE0_var",
            [0x24] = "push_refDC_var", [0x25] = "addr_refDC_var", [0x26] = "push_objD_var", [0x27] = "addr_objD_var",
            [0x28] = "push_objE_var", [0x29] = "addr_objE_var", [0x2A] = "flag9c_20", [0x2B] = "jmp_yield",
            [0x2E] = "flag9c_10000000", [0x2F] = "flaga0_10000", [0x30] = "flaga0_4000_needA", [0x31] = "flaga0_2",
            [0x32] = "flag9c_80000000", [0x33] = "flaga0_100", [0x34] = "flaga0_200000",
            [0x37] = "pop_objA_var", [0x38] = "pop_objB_var", [0x39] = "pop_objC_var", [0x3A] = "pop_refDC_var",
            [0x3B] = "pop_objE_var", [0x3C] = "pop_refE0_var", [0x3D] = "pop_objD_var", [0x3E] = "pop_parent_local",
            [0x3F] = "pop_parent_var", [0x40] = "pop_var", [0x41] = "pop_local", [0x42] = "pop_pcrel", [0x43] = "pop_global",
            [0x44] = "push_imm",
        };

        public static readonly Dictionary<int, string> ExtNames = new Dictionary<int, string>
        {
            [0x45] = "push_word", [0x46] = "neg", [0x47] = "inc", [0x48] = "dec", [0x49] = "add", [0x4A] = "sub",
            [0x4B] = "mul", [0x4C] = "div", [0x4E] = "eq", [0x4F] = "lt", [0x50] = "shl", [0x51] = "shr", [0x53] = "gt",
            [0x70] = "restore_pos", [0x7D] = "set_anim", [0x8A] = "wait_frames", [0x8D] = "end", [0x93] = "spawn_93",
            [0x94] = "spawn_94", [0xA4] = "flags_or", [0xA5] = "flags_andnot", [0xA7] = "play_sfx_3d", [0xAC] = "sin",
            [0xAD] = "cos", [0xAE] = "not", [0xB1] = "push_dataptr", [0xB2] = "ret", [0xB3] = "end2", [0xB5] = "land",
            [0xB6] = "or", [0xB7] = "and", [0xBA] = "ne", [0xBB] = "ge", [0xBD] = "rand", [0xBE] = "lose_life",
            [0xC0] = "move_collide", [0xCF] = "entry", [0xD2] = "push_word2", [0xD4] = "abs", [0xD6] = "min", [0xD7] = "max",
            [0xD9] = "spawn", [0xDB] = "move_forward", [0xE2] = "marker", [0x157] = "lerp", [0x15B] = "approach",
            [0x16C] = "rand_signed", [0x174] = "get_flag", [0x175] = "set_byte", [0x176] = "set_flag", [0x177] = "sqrt",
            [0x190] = "queue_event", [0x1B0] = "store_indirect", [0x1BB] = "player_in_zone", [0x1C3] = "add_into",
            [0x1DB] = "or_into", [0x1E5] = "send_event", [0x1E8] = "spawn_1E8", [0x204] = "spawn_204",
        };

        /// <summary>Inline operand words after the opcode word, read from the handlers (spawn family: helper HP1 !0x3E230 / HP2 !0x4359C reads 5).</summary>
        public static readonly Dictionary<int, int> ExtInline = new Dictionary<int, int>
        {
            [0x45] = 1, [0xA4] = 1, [0xA5] = 1, [0xB0] = 1, [0xB1] = 1, [0xCF] = 2, [0xD2] = 1, [0xD5] = 1, [0xE8] = 1,
            [0xF2] = 1, [0x107] = 1, [0x10B] = 1, [0x137] = 1, [0x13A] = 1, [0x14B] = 1, [0x150] = 1, [0x15E] = 1,
            [0x1B3] = 1, [0x1C2] = 1, [0x1EE] = 1, [0x1EF] = 1, [0x206] = 1,
            [0x93] = 5, [0x94] = 5, [0xD9] = 5, [0x1E8] = 5, [0x204] = 5,
        };

        public static string Name(int op)
        {
            string n;
            if (op < ExtFirst ? BaseNames.TryGetValue(op, out n) : ExtNames.TryGetValue(op, out n)) return n;
            return "op_" + op.ToString("X3");
        }

        public static int InlineWords(int op) => op >= ExtFirst && ExtInline.TryGetValue(op, out int k) ? k : 0;
    }
}
