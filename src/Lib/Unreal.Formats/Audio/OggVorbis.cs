using System;
using System.IO;

namespace Unreal.Formats.Audio
{
    /// <summary>
    /// An Ogg Vorbis decoder (HP2 streams its music as loose Music\*.ogg files through vorbisfile.dll; HP3 likewise).
    /// Unreal.Formats stays dependency-free: the decoder is supplied by the host. HP.Convert registers one built on the
    /// owner-approved NVorbis 0.10.5 library (src/Lib/ThirdParty/NVorbis, H2.1; owner decision HD3: a library, not an
    /// own decoder).
    /// </summary>
    public interface IOggDecoder
    {
        /// <summary>Decodes a whole Ogg Vorbis stream to 16-bit PCM.</summary>
        PcmAudio Decode(Stream ogg);
    }

    /// <summary>Ogg Vorbis entry point: format sniffing plus the registered <see cref="IOggDecoder"/>.</summary>
    public static class OggVorbis
    {
        /// <summary>The decoder the host registered (null = none: <see cref="Decode(byte[])"/> throws).</summary>
        public static IOggDecoder Decoder { get; set; }

        /// <summary>An Ogg page starts with "OggS".</summary>
        public static bool IsOgg(byte[] data, int offset = 0) =>
            data != null && data.Length - offset >= 4 &&
            data[offset] == (byte)'O' && data[offset + 1] == (byte)'g' && data[offset + 2] == (byte)'g' && data[offset + 3] == (byte)'S';

        public static PcmAudio Decode(byte[] data) => Decode(data, 0, data?.Length ?? 0);

        public static PcmAudio Decode(byte[] data, int offset, int length)
        {
            if (!IsOgg(data, offset)) throw new Core.UFormatException("not an Ogg stream (no OggS capture pattern)");
            var d = Decoder ?? throw new NotSupportedException("no Ogg Vorbis decoder registered (OggVorbis.Decoder)");
            using var ms = new MemoryStream(data, offset, length, false);
            return d.Decode(ms);
        }

        /// <summary>Float sample (nominally [-1, 1]) to 16-bit: ×32767, rounded to nearest, clamped.</summary>
        public static short ToPcm16(float f)
        {
            float v = f * 32767f;
            if (v >= 32767f) return 32767;
            if (v <= -32768f) return -32768;
            return (short)Math.Round(v, MidpointRounding.AwayFromZero);
        }

    }
}
