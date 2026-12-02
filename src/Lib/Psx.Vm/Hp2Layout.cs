using System;

namespace Psx.Vm
{
    /// <summary>
    /// P1.2: HP2 PS1 on the HP1-shaped VM. The ported handlers keep their engine state at the HP1 EURO1.GAM addresses
    /// (internal to the VM: strat bytecode never addresses engine RAM directly, only globals (game GlobalBase), XSPD data
    /// (push_dataptr) and strat fields), so an HP2 VM loads HP2's EURO1.GAM at its link address and then:
    /// <list type="bullet">
    /// <item>clears the HP1 state ranges (!0x77600..!0x7D500, !0x82400..!0x83000), which hold unrelated HP2 code/data;</item>
    /// <item>copies the executable constant tables the handlers read to their HP1 addresses: sine (HP2 !0x718FC -&gt; HP1
    /// !0x6C940), ratan (!0x74CE8 -&gt; !0x6FE14), French punctuation list (HP1 !0x78978; HP2 address not paired yet,
    /// HP1's values written);</item>
    /// <item>keeps HP2's per-map flag table (!0x6FE0C: 4-byte {L, M, bytes, bits} records, read by !0x16B9C) for
    /// <see cref="EnterLevel"/>.</item>
    /// </list>
    /// Address pairs from tools/ps1/addrmap.py (decompiled handlers compared shape by shape; work\hp2_ps1\addrmap.tsv,
    /// 309 pairs; opdiff.tsv: 487 same-shape handlers, 34 changed, 10 new). Selected pairs (HP1 -&gt; HP2): strat list
    /// !0x78A34 -&gt; !0x7DCBC, objA !0x78A1C -&gt; !0x7DCA4, map header !0x78AE0 -&gt; !0x7E520, level triple !0x82421 -&gt;
    /// !0x844C5, dialogue box !0x7C0E8 -&gt; !0x7EBD0, level text !0x79184 -&gt; !0x7DFF0, data base !0x7B528 -&gt; !0x7E100,
    /// globals !0x7C8C8 -&gt; !0x7F7F0, mode request !0x78ADC -&gt; !0x7E164, flag bits !0x82695 -&gt; !0x84714, per-map flag
    /// bank !0x82818 -&gt; !0x84874, map bank index !0x77930 -&gt; !0x7CCBC.
    /// </summary>
    public static class Hp2Layout
    {
        public const uint FlagTable = 0x8006FE0C;

        public static void Apply(StratVm vm)
        {
            var r = vm.Ram;
            // per-map flag table (before the ratan copy overwrites the area)
            var tbl = new System.Collections.Generic.List<byte>();
            for (uint p = FlagTable; r.U8(p) != 0 && tbl.Count < 4 * 128; p += 4)
                for (uint k = 0; k < 4; k++) tbl.Add(r.U8(p + k));
            vm.Hp2FlagTable = tbl.ToArray();
            var sin = new byte[0x2000]; Array.Copy(r.Bytes, PsxRam.Index(0x800718FC), sin, 0, sin.Length);
            var atan = new byte[0x804]; Array.Copy(r.Bytes, PsxRam.Index(0x80074CE8), atan, 0, atan.Length);
            // P1.3 round 6: the wipe shape tables (arch 11 points HP2 !0x7D174 -> HP1 !0x781FC, bolt 8 x 4 points
            // !0x7D1A0 -> !0x78228; PsxWipe reads them at the HP1 addresses)
            var arch = new byte[11 * 4]; Array.Copy(r.Bytes, PsxRam.Index(0x8007D174), arch, 0, arch.Length);
            var bolt = new byte[32 * 4]; Array.Copy(r.Bytes, PsxRam.Index(0x8007D1A0), bolt, 0, bolt.Length);
            r.Clear(0x80077600, 0x7D500 - 0x77600);
            r.Load(0x800781FC, arch, 0, arch.Length);
            r.Load(0x80078228, bolt, 0, bolt.Length);
            r.Clear(0x80082400, 0x83000 - 0x82400);
            r.Load(0x8006C940, sin, 0, sin.Length);
            r.Load(0x8006FE14, atan, 0, atan.Length);
            byte[] punct = { 0x2E, 0x21, 0x3F, 0x3B, 0x3A };
            r.Load(0x80078978, punct, 0, punct.Length);
        }

        /// <summary>
        /// HP2 !0x16B9C (in-level modes): walk the byte table {L, M, bytes, bits}; the matching map gets the flag bank
        /// (0x38 bits per map) and the byte/bit cursors (from 0x40 / 0x100). Written to the HP1-address cells the flag
        /// ops use. Unlike HP1 there is no L5 -&gt; L1 alias and no L9 cup rule.
        /// </summary>
        public static void EnterLevel(StratVm v, int l, int m)
        {
            var r = v.Ram;
            const uint ByteDst = 0x80077928, BitDst = 0x8007792A, ByteSrc = 0x8007792C, BitSrc = 0x8007792E, MapBank = 0x80077930;
            short bytes = 0x40, bits = 0x100, bank = 0;
            r.W16(ByteSrc, 0); r.W16(BitSrc, 0);
            var t = v.Hp2FlagTable ?? Array.Empty<byte>();
            for (int i = 0; i + 3 < t.Length; i += 4)
            {
                if (t[i] == l && t[i + 1] == m) { r.W16(ByteSrc, bytes); r.W16(BitSrc, bits); r.W16(MapBank, bank); }
                bank += 0x38; bytes += t[i + 2]; bits += t[i + 3];
            }
            r.W16(ByteDst, (short)r.U16(ByteSrc));
            r.W16(BitDst, (short)r.U16(BitSrc));
        }
    }
}
