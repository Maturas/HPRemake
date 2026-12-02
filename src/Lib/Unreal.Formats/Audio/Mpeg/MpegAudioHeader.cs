using System;
using System.Collections.Generic;

namespace Unreal.Formats.Audio.Mpeg
{
    public enum MpegVersion { Mpeg1 = 1, Mpeg2 = 2, Mpeg25 = 25 }

    public enum MpegChannelMode { Stereo = 0, JointStereo = 1, DualChannel = 2, Mono = 3 }

    /// <summary>The 32-bit MPEG audio frame header (ISO 11172-3 2.4.1.3 / 2.4.2.3; ISO 13818-3 2.4.2.3).</summary>
    public readonly struct MpegAudioHeader
    {
        public readonly MpegVersion Version;
        /// <summary>1, 2 or 3.</summary>
        public readonly int Layer;
        /// <summary>protection_bit == 0: a 16-bit CRC follows the header.</summary>
        public readonly bool HasCrc;
        public readonly int BitrateIndex;
        /// <summary>kbit/s (0 = free format).</summary>
        public readonly int Kbps;
        public readonly int SampleRate;
        public readonly bool Padding;
        public readonly MpegChannelMode Mode;
        public readonly int ModeExtension;
        public readonly int Emphasis;
        /// <summary>Frame length in bytes including the header.</summary>
        public readonly int FrameLength;

        public int Channels => Mode == MpegChannelMode.Mono ? 1 : 2;
        /// <summary>MPEG-2 LSF or MPEG-2.5: Layer II uses ISO 13818-3 Table B.1.</summary>
        public bool LowSamplingFrequency => Version != MpegVersion.Mpeg1;
        /// <summary>Layer I: 384, Layer II: 1152 (both MPEG-1 and LSF), Layer III: 1152 / 576 (LSF).</summary>
        public int SamplesPerFrame => Layer == 1 ? 384 : Layer == 2 || Version == MpegVersion.Mpeg1 ? 1152 : 576;

        MpegAudioHeader(MpegVersion v, int layer, bool crc, int bri, int kbps, int rate, bool pad,
                        MpegChannelMode mode, int modeExt, int emphasis, int frameLength)
        {
            Version = v; Layer = layer; HasCrc = crc; BitrateIndex = bri; Kbps = kbps; SampleRate = rate;
            Padding = pad; Mode = mode; ModeExtension = modeExt; Emphasis = emphasis; FrameLength = frameLength;
        }

        /// <summary>Parses a header at <paramref name="pos"/>; false for anything that is not a valid Layer I/II/III header with a fixed bit rate.</summary>
        public static bool TryParse(byte[] d, int pos, int end, out MpegAudioHeader h)
        {
            h = default;
            if (pos < 0 || pos + 4 > end) return false;
            int b0 = d[pos], b1 = d[pos + 1], b2 = d[pos + 2], b3 = d[pos + 3];
            if (b0 != 0xFF || (b1 & 0xE0) != 0xE0) return false;
            int ver = (b1 >> 3) & 3, lay = (b1 >> 1) & 3;
            if (ver == 1 || lay == 0) return false;
            int bri = b2 >> 4, sri = (b2 >> 2) & 3;
            if (bri == 15 || sri == 3) return false;
            int layer = 4 - lay;
            var v = ver == 3 ? MpegVersion.Mpeg1 : ver == 2 ? MpegVersion.Mpeg2 : MpegVersion.Mpeg25;
            int rate = (v == MpegVersion.Mpeg1 ? Layer2Tables.RateMpeg1 : v == MpegVersion.Mpeg2 ? Layer2Tables.RateMpeg2 : Layer2Tables.RateMpeg25)[sri];
            int kbps = KbpsFor(v, layer, bri);
            if (kbps <= 0) return false; // free format is not supported
            bool pad = ((b2 >> 1) & 1) != 0;
            int len;
            if (layer == 1) len = (12 * kbps * 1000 / rate + (pad ? 1 : 0)) * 4;
            else if (layer == 3 && v != MpegVersion.Mpeg1) len = 72 * kbps * 1000 / rate + (pad ? 1 : 0);
            else len = 144 * kbps * 1000 / rate + (pad ? 1 : 0);
            h = new MpegAudioHeader(v, layer, (b1 & 1) == 0, bri, kbps, rate, pad, (MpegChannelMode)(b3 >> 6),
                                    (b3 >> 4) & 3, b3 & 3, len);
            return true;
        }

        static readonly int[] L1Mpeg1 = { 0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448 };
        static readonly int[] L3Mpeg1 = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
        static readonly int[] L1Lsf = { 0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256 };

        static int KbpsFor(MpegVersion v, int layer, int bri)
        {
            if (v == MpegVersion.Mpeg1)
                return layer == 1 ? L1Mpeg1[bri] : layer == 2 ? Layer2Tables.BitrateMpeg1[bri] : L3Mpeg1[bri];
            return layer == 1 ? L1Lsf[bri] : Layer2Tables.BitrateLsf[bri];
        }

        public override string ToString() =>
            $"{(Version == MpegVersion.Mpeg1 ? "MPEG-1" : Version == MpegVersion.Mpeg2 ? "MPEG-2" : "MPEG-2.5")} Layer {new[] { "", "I", "II", "III" }[Layer]} {SampleRate} Hz {Kbps} kbps {Mode}";
    }

    /// <summary>Summary of a raw MPEG audio elementary stream (whole frames from the start).</summary>
    public sealed class MpegStreamInfo
    {
        public MpegAudioHeader First;
        public int Frames;
        /// <summary>Bytes consumed by whole frames (relative to the stream start).</summary>
        public int End;
        /// <summary>Bytes after the last whole frame. HP1: always exactly 1 (a 0x00), docs/analysis/HP1.md §3.</summary>
        public int Trailing;
        public int Channels;
        public SortedSet<int> Bitrates = new SortedSet<int>();
        public SortedSet<MpegChannelMode> Modes = new SortedSet<MpegChannelMode>();
        public int SamplesPerChannel => Frames * First.SamplesPerFrame;
        public double Seconds => (double)SamplesPerChannel / First.SampleRate;

        /// <summary>Walks frames from <paramref name="offset"/> until the data stops being a frame sequence. Null if the first frame is invalid.</summary>
        public static MpegStreamInfo Scan(byte[] data, int offset, int length)
        {
            int end = offset + length, p = offset;
            MpegStreamInfo info = null;
            while (MpegAudioHeader.TryParse(data, p, end, out var h) && p + h.FrameLength <= end)
            {
                if (info == null) info = new MpegStreamInfo { First = h };
                else if (h.SampleRate != info.First.SampleRate || h.Layer != info.First.Layer) break;
                info.Frames++;
                info.Bitrates.Add(h.Kbps);
                info.Modes.Add(h.Mode);
                p += h.FrameLength;
            }
            if (info == null) return null;
            info.End = p - offset;
            info.Trailing = end - p;
            info.Channels = info.Modes.Count == 1 && info.Modes.Contains(MpegChannelMode.Mono) ? 1 : 2;
            return info;
        }
    }
}
