using System;
using System.Collections.Generic;
using System.IO;
using NVorbis;
using Unreal.Formats.Audio;

namespace HP.Convert
{
    /// <summary>
    /// <see cref="IOggDecoder"/> on NVorbis 0.10.5 (src/Lib/ThirdParty/NVorbis, owner decision HD3): reads every
    /// interleaved float sample of the stream and stores it as 16-bit PCM (<see cref="OggVorbis.ToPcm16"/>).
    /// <para>
    /// Workaround: NVorbis 0.10.5 never returns from ReadSamples at the end of a stream whose last page both continues a
    /// packet and ends the stream (header type 5) — 3 HP2 files: sm_ctr_GhostChamber_LP, sm_qud_draco, sm_qud_dracor.
    /// For such a stream the last page's granule position is raised by 8192 (CRC recomputed) so NVorbis does no end
    /// trimming, and the decoded PCM is then cut to the original last granule position — the Vorbis end-trim rule
    /// (vorbisfile, which the original plays them with, returns that many frames). The audio packets are untouched.
    /// </para>
    /// </summary>
    public sealed class NVorbisOggDecoder : IOggDecoder
    {
        public PcmAudio Decode(Stream ogg)
        {
            var ms = new MemoryStream();
            ogg.CopyTo(ms);
            var data = ms.ToArray();
            long trimTo = -1;
            int last = LastPage(data);
            if (last >= 0 && (data[last + 5] & 5) == 5)
            {
                trimTo = BitConverter.ToInt64(data, last + 6);
                BitConverter.GetBytes(trimTo + 8192).CopyTo(data, last + 6);
                SetCrc(data, last);
            }
            using var r = new VorbisReader(new MemoryStream(data, false), true);
            int ch = r.Channels;
            var buf = new float[4096 * ch];
            var all = new List<short>(1 << 20);
            long limit = 30L * 60 * r.SampleRate * ch; // guard: 30 minutes
            int n;
            while ((n = r.ReadSamples(buf, 0, buf.Length)) > 0)
            {
                for (int i = 0; i < n; i++) all.Add(OggVorbis.ToPcm16(buf[i]));
                if (all.Count > limit) throw new InvalidDataException($"Ogg decode ran past 30 minutes ({all.Count / ch} frames)");
            }
            if (trimTo >= 0 && all.Count > trimTo * ch) all.RemoveRange((int)(trimTo * ch), all.Count - (int)(trimTo * ch));
            return new PcmAudio(r.SampleRate, ch, all.ToArray());
        }

        /// <summary>Offset of the last Ogg page (pages walked from the start), −1 if none.</summary>
        public static int LastPage(byte[] d)
        {
            int last = -1;
            for (int i = 0; i + 27 <= d.Length;)
            {
                if (d[i] != 'O' || d[i + 1] != 'g' || d[i + 2] != 'g' || d[i + 3] != 'S') break;
                int ns = d[i + 26], body = 0;
                if (i + 27 + ns > d.Length) break;
                for (int k = 0; k < ns; k++) body += d[i + 27 + k];
                last = i;
                i += 27 + ns + body;
            }
            return last;
        }

        /// <summary>Recomputes the CRC of the page at <paramref name="page"/> (the last page: it runs to the end).</summary>
        static void SetCrc(byte[] d, int page)
        {
            d[page + 22] = d[page + 23] = d[page + 24] = d[page + 25] = 0;
            uint crc = Crc(d, page, d.Length - page);
            d[page + 22] = (byte)crc; d[page + 23] = (byte)(crc >> 8); d[page + 24] = (byte)(crc >> 16); d[page + 25] = (byte)(crc >> 24);
        }

        static readonly uint[] Table = MakeTable();
        static uint[] MakeTable()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint r = i << 24;
                for (int k = 0; k < 8; k++) r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04c11db7 : r << 1;
                t[i] = r;
            }
            return t;
        }

        /// <summary>Ogg page CRC-32 (polynomial 0x04c11db7, initial 0, not reflected).</summary>
        static uint Crc(byte[] d, int off, int len)
        {
            uint c = 0;
            for (int i = 0; i < len; i++) c = (c << 8) ^ Table[((c >> 24) ^ d[off + i]) & 0xff];
            return c;
        }
    }
}
