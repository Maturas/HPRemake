using System;
using Unreal.Formats.Audio.Mpeg;
using Unreal.Formats.Core;

namespace Unreal.Formats.Audio
{
    /// <summary>
    /// A Music export (UE1 UMusic with the KnowWonder trailer). HP1: 94 tracks (91 Music\*.umx, one of which holds
    /// 2, + 2 in Engine.u), all FName 'mp2' = raw MPEG audio Layer II (docs/analysis/HP1.md §3).
    /// Engine.dll!0x81340 UMusic::Serialize: tagged properties, FName Format, TLazyArray&lt;BYTE&gt;, then
    /// v&gt;=71 Length (FSoundData+0x20 = UMusic+0x48), v&gt;=72 StartPos (+0x44), v&gt;=74 IsStereo (+0x50),
    /// v&gt;=75 UncompressedLength (+0x4c, asserted non-zero at load: "Data.mUncompressedLength").
    /// No loop points are stored (looping is decided by MusicEvent / native streaming, **uncertain**).
    /// </summary>
    public sealed class Music
    {
        public Package Package { get; }
        public ExportEntry Export { get; }
        public string Name => Export.Name;
        public string Path => Export.Path;
        public string Format { get; private set; }
        public int PayloadOffset { get; private set; }
        public int PayloadLength { get; private set; }
        public ArraySegment<byte> Payload => new ArraySegment<byte>(Package.Data, PayloadOffset, PayloadLength);
        public byte[] GetPayload()
        {
            var b = new byte[PayloadLength];
            Buffer.BlockCopy(Package.Data, PayloadOffset, b, 0, PayloadLength);
            return b;
        }
        public SoundCodec Codec { get; private set; }
        public MpegStreamInfo Mpeg { get; private set; }

        public int[] Trailer { get; private set; } = Array.Empty<int>();
        public int? StoredLength => Trailer.Length > 0 ? Trailer[0] : (int?)null;
        public int? StoredStartPos => Trailer.Length > 1 ? Trailer[1] : (int?)null;
        public int? StoredStereo => Trailer.Length > 2 ? Trailer[2] : (int?)null;
        public int? StoredUncompressedLength => Trailer.Length > 3 ? Trailer[3] : (int?)null;

        Music(Package pkg, ExportEntry e) { Package = pkg; Export = e; }

        public static Music Read(Package pkg, ExportEntry e)
        {
            var m = new Music(pkg, e);
            ObjectReader.ReadObject(pkg, e, out var r);
            m.Format = pkg.NameAt(r.Index());
            int skip = pkg.Version >= 63 ? r.I32() : -1;
            int n = r.Index();
            m.PayloadOffset = r.Position;
            m.PayloadLength = n;
            r.Skip(n);
            if (skip >= 0 && skip != r.Position)
                throw new UFormatException($"Music {m.Path}: lazy array skip 0x{skip:X} != end 0x{r.Position:X}");
            if (pkg.Version < 80)
            {
                // Engine.dll!0x81340: gates 0x46 < v, 0x47 < v, 0x49 < v, 0x4a < v.
                int v = pkg.Version;
                int count = v >= 75 ? 4 : v >= 74 ? 3 : v >= 72 ? 2 : v >= 71 ? 1 : 0;
                var t = new int[count];
                for (int i = 0; i < count; i++) t[i] = r.I32();
                m.Trailer = t;
                if (!r.AtEnd) throw new UFormatException($"Music {m.Path}: {r.Remaining} unread bytes after the trailer");
            }
            m.Mpeg = MpegStreamInfo.Scan(pkg.Data, m.PayloadOffset, m.PayloadLength);
            m.Codec = m.Mpeg == null ? SoundCodec.Unknown : m.Mpeg.First.Layer == 2 ? SoundCodec.MpegLayer2 : SoundCodec.MpegOther;
            return m;
        }

        public int SampleRate => Mpeg?.First.SampleRate ?? 0;
        public int Channels => Mpeg?.Channels ?? 0;

        /// <summary>UncompressedLength / (rate * channels * 2) (same rule as FSoundData::GetPeriod, Engine.dll!0x7ec40); decoded length if absent.</summary>
        public double StoredDuration =>
            Mpeg == null ? 0 :
            StoredUncompressedLength is int u ? u / (2.0 * Mpeg.First.SampleRate * Mpeg.First.Channels) : Mpeg.Seconds;

        public PcmAudio Decode()
        {
            if (Codec != SoundCodec.MpegLayer2)
                throw new NotSupportedException($"Music {Path}: codec {Codec} (format '{Format}') is not decodable");
            return Layer2Decoder.Decode(Package.Data, PayloadOffset, PayloadLength);
        }

        public override string ToString() => $"Music {Package.Name}.{Path} ({Format}, {Codec})";
    }
}
