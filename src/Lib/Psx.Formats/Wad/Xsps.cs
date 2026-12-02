using System.Collections.Generic;

namespace Psx.Formats.Wad
{
    /// <summary>20-byte SPU sample record (field names ours).</summary>
    public struct SampleRecord
    {
        public uint Rate; public ushort Pitch, Volume; public uint Flags; public ushort Adsr1, Adsr2; public uint Size;
        internal static SampleRecord Read(byte[] d, int p) => new SampleRecord
        {
            Rate = Bin.U32(d, p), Pitch = Bin.U16(d, p + 4), Volume = Bin.U16(d, p + 6), Flags = Bin.U32(d, p + 8),
            Adsr1 = Bin.U16(d, p + 12), Adsr2 = Bin.U16(d, p + 14), Size = Bin.U32(d, p + 16),
        };
    }

    /// <summary>A switchable sample bank that lives in the stream area.</summary>
    public sealed class SampleBank
    {
        public int Bit; public int StreamOffset; public int Size;
        public List<SampleRecord> Records = new List<SampleRecord>();
    }

    /// <summary>One streamed ADPCM entry (speech, music, ambience), relative to <see cref="Xsps.StreamBase"/> in the stream area.</summary>
    public struct StreamRecord
    {
        public int Offset; public int Pitch; public int Kind; public int Size;
        /// <summary>Sample rate from the SPU pitch (4096 = 44.1 kHz).</summary>
        public int Rate => (int)System.Math.Round(Pitch * 44100.0 / 4096);
    }

    /// <summary>
    /// 'XSPS' sound chunk. Port of tools/ps1/wad.py `xsps` (loader EURO1.GAM!0x17754, 'XSPS' branch).
    /// Bank A records + data are resident; bank B optional (flags &amp; 1); switchable banks (flags &amp; 8);
    /// stream table (flags &amp; 4) into the post-' DNE' stream area.
    /// </summary>
    public sealed class Xsps
    {
        public readonly uint Flags;
        public readonly List<SampleRecord> A = new List<SampleRecord>(), B = new List<SampleRecord>();
        public readonly List<SampleBank> Banks = new List<SampleBank>();
        public readonly List<StreamRecord> Streams = new List<StreamRecord>();
        public readonly int StreamBase, BankSounds;
        /// <summary>P1.2: switchable-bank map (!0x4C97C: byte [bank + sound * 16] = record index in that bank), or -1; mask of present bank bits.</summary>
        public readonly int SwitchMap = -1;
        public readonly uint SwitchMask;
        public readonly int ADataOffset, ADataSize, BDataOffset = -1, BDataSize;
        public readonly int End;

        public Xsps(byte[] d, int off)
        {
            Flags = Bin.U32(d, off);
            int nA = Bin.S32(d, off + 4);
            for (int i = 0; i < nA; i++) A.Add(SampleRecord.Read(d, off + 8 + i * 20));
            int q = off + 8 + nA * 20;
            if ((Flags & 1) != 0)
            {
                int nb = Bin.S32(d, q), recB = q + 4;
                q = recB + nb;
                int nB = (Flags & 0x10) != 0 ? nb / 20 : nb;
                for (int i = 0; i < nB; i++) B.Add(SampleRecord.Read(d, recB + i * 20));
                if ((Flags & 2) != 0) q += 4;
            }
            if ((Flags & 8) != 0)
            {
                int n = Bin.S32(d, q);
                if (n != 0)
                {
                    int sz = Bin.S32(d, q + 4); uint mask = Bin.U32(d, q + 8);
                    BankSounds = n;
                    int p = q + 4 + 0xC;
                    SwitchMask = mask;
                    int totalRecs = 0;
                    for (int bit = 1; bit < 16; bit++)
                    {
                        if ((mask & (1u << bit)) == 0) continue;
                        int eoff = Bin.S32(d, p), cnt = Bin.S32(d, p + 4), soff = Bin.S32(d, p + 8), ssize = Bin.S32(d, p + 12);
                        p += 16;
                        int eo = q + 4 + eoff + n * 16 + 0xC;
                        var bank = new SampleBank { Bit = bit, StreamOffset = soff, Size = ssize };
                        for (int i = 0; i < cnt; i++) bank.Records.Add(SampleRecord.Read(d, eo + i * 20));
                        Banks.Add(bank);
                        totalRecs += cnt;
                    }
                    SwitchMap = q + 4 + 12 + n * 16 + totalRecs * 20;
                    q = q + sz + 8;
                }
                else q += 4;
            }
            if ((Flags & 4) != 0)
            {
                int n = Bin.S32(d, q);
                if (n != 0)
                {
                    StreamBase = Bin.S32(d, q + 4);
                    for (int i = 0; i < n; i++)
                    {
                        int r = q + 8 + i * 16;
                        uint pk = Bin.U32(d, r + 4);
                        Streams.Add(new StreamRecord { Offset = Bin.S32(d, r), Pitch = (int)(pk & 0xFFFF), Kind = (int)(pk >> 16), Size = Bin.S32(d, r + 12) });
                    }
                    q += n * 16 + 8;
                }
            }
            ADataSize = Bin.S32(d, q); ADataOffset = q + 4; q += 4 + ADataSize;
            if ((Flags & 1) != 0) { BDataSize = Bin.S32(d, q); BDataOffset = q + 4; q += 4 + BDataSize; }
            End = q;
        }
    }
}
