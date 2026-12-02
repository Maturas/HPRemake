using System;
using Unreal.Formats.Audio.Mpeg;
using Unreal.Formats.Core;

namespace Unreal.Formats.Audio
{
    /// <summary>What the payload bytes are (sniffed from the bytes, not trusted from the FName).</summary>
    public enum SoundCodec { Unknown = 0, RiffWave, MpegLayer2, MpegOther, EaXa, Bink, Ogg }

    /// <summary>
    /// A Sound export (UE1 USound with the KnowWonder extensions).
    /// <para>HP1 (v61..v76), Engine.dll!0x80060 USound::Serialize:</para>
    /// tagged properties, FName Format ('mp2' 4860 / 'WAV' 174 in HP1), TLazyArray&lt;BYTE&gt; payload
    /// ([INT skip = absolute end offset, v&gt;=63] compact count, bytes), then a version-gated trailer:
    /// v&gt;=70: IsLooping (USound+0x54 = FSoundData+0x2c), bIsMP2 (+0x6c), StartPos (+0x44), Length (+0x48);
    /// v&gt;=71: +0x70 (always 1 in HP1, forced to 1 at load; meaning **uncertain**);
    /// v&gt;=73: UncompressedLength (+0x4c = FSoundData+0x24, PCM bytes);
    /// v&gt;=74: IsStereo (+0x50 = FSoundData+0x28). v&lt;70 packages (HP1 Ambient/Critters.uax v69) have no
    /// trailer; USound::SetupVarsForVersion70 (Engine.dll!0x7f9a0) derives the fields at load.
    /// <para>HP2 (v79, KnowWonder), tools/hp2/sounds.py: FName Format ('XA' or 'wav'), INT flags, FLOAT duration,
    /// INT samples, INT bits, INT channels, INT rate, lazy array, and if flags &amp; 0x80 a lazy lip-sync byte array
    /// (50 values per second). Gated on v&gt;=77 (**uncertain** for v77/v78: no such packages in HP1/HP2).</para>
    /// <para>v&gt;=80 (HP3, UE2): FName, lazy array, unparsed KW trailer (<see cref="TrailerOffset"/>).</para>
    /// </summary>
    public sealed class Sound
    {
        public Package Package { get; }
        public ExportEntry Export { get; }
        public string Name => Export.Name;
        /// <summary>Dotted path inside the package, e.g. "Spells.s_wand_wave".</summary>
        public string Path => Export.Path;
        /// <summary>The Format FName as stored ("mp2", "WAV", "XA", "wav", "bik").</summary>
        public string Format { get; private set; }
        public PropertyList Properties { get; private set; }

        /// <summary>Absolute offset of the payload (TLazyArray&lt;BYTE&gt; contents) in <see cref="Package"/>.Data.</summary>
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

        // ---- HP1 KnowWonder trailer (null fields = absent for this version) ----
        /// <summary>Trailer INTs as stored (k0..k6 in tools/hp1/sounds.py); empty when absent.</summary>
        public int[] Trailer { get; private set; } = Array.Empty<int>();
        /// <summary>Absolute offset just after the payload (start of the trailer).</summary>
        public int TrailerOffset { get; private set; }
        public int? StoredLooping => Trailer.Length > 0 ? Trailer[0] : (int?)null;
        public int? StoredIsMp2 => Trailer.Length > 1 ? Trailer[1] : (int?)null;
        public int? StoredStartPos => Trailer.Length > 2 ? Trailer[2] : (int?)null;
        public int? StoredLength => Trailer.Length > 3 ? Trailer[3] : (int?)null;
        /// <summary>FSoundData+0x24 UncompressedLength in bytes of 16-bit PCM (v&gt;=73).</summary>
        public int? StoredUncompressedLength => Trailer.Length > 5 ? Trailer[5] : (int?)null;
        public int? StoredStereo => Trailer.Length > 6 ? Trailer[6] : (int?)null;

        // ---- HP2 header fields ----
        public int Hp2Flags { get; private set; }
        public float Hp2Duration { get; private set; }
        public int Hp2Samples { get; private set; }
        public int Hp2Bits { get; private set; }
        public int Hp2Channels { get; private set; }
        public int Hp2Rate { get; private set; }
        /// <summary>HP2 lip-sync mouth values (50 per second), null when absent.</summary>
        public byte[] LipSync { get; private set; }

        // ---- format details from the payload ----
        public WaveFile Wave { get; private set; }
        public MpegStreamInfo Mpeg { get; private set; }

        Sound(Package pkg, ExportEntry e) { Package = pkg; Export = e; }

        public static Sound Read(Package pkg, ExportEntry e)
        {
            var s = new Sound(pkg, e);
            s.Properties = ObjectReader.ReadObject(pkg, e, out var r);
            s.Format = pkg.NameAt(r.Index());
            if (pkg.Version >= 77 && pkg.Version < 80) s.ReadHp2(r);
            else s.ReadUe1(r);
            s.Sniff();
            return s;
        }

        void ReadUe1(UReader r)
        {
            ReadLazyBytes(r, out int off, out int len);
            PayloadOffset = off;
            PayloadLength = len;
            TrailerOffset = r.Position;
            if (Package.Version >= 80) { ReadUe2Trailer(r); return; }
            // Engine.dll!0x80060 USound::Serialize, version gates 0x45 < v, 0x46 < v, 0x48 < v, 0x49 < v.
            int v = Package.Version;
            int n = v >= 74 ? 7 : v >= 73 ? 6 : v >= 71 ? 5 : v >= 70 ? 4 : 0;
            var t = new int[n];
            for (int i = 0; i < n; i++)
                t[i] = r.I32();
            Trailer = t;
            if (!r.AtEnd) throw new UFormatException($"Sound {Path}: {r.Remaining} unread bytes after the trailer");
        }

        // ---- HP3 (UE2, KnowWonder) trailer, Engine.dll USound::Serialize (HP3 !0x103eb9b0) ----
        /// <summary>
        /// v &gt; 0x7f: INT at USound+0x68, the kind of the attached lip-sync object (0 none, 1 and 2: two object
        /// types serialised next; their layout is **uncertain**). v == 0x7f: one INT (0). -1 when absent.
        /// </summary>
        public int Hp3LipSyncKind { get; private set; } = -1;
        /// <summary>The attached lip-sync object's bytes (between the kind INT and the length INT), null when none.</summary>
        public byte[] Hp3LipSyncData { get; private set; }
        /// <summary>
        /// v &gt; 0x80: INT at USound+0x70, the decoded PCM byte length the engine pads / truncates to
        /// (USound::Decompress !0x103ea9b0) and divides into the duration (FSoundData::GetPeriod !0x103e9bf0);
        /// -1 = none (duration from the Bink frame count). Null when absent.
        /// </summary>
        public int? Hp3DecodedLength { get; private set; }
        /// <summary>The Bink container of a Bink sound (null otherwise).</summary>
        public BinkFile Bink { get; private set; }

        void ReadUe2Trailer(UReader r)
        {
            int v = Package.Version;
            if (v == 0x7f) { Hp3LipSyncKind = r.I32(); }
            else if (v > 0x7f)
            {
                Hp3LipSyncKind = r.I32();
                int lenBytes = v > 0x80 ? 4 : 0;
                int objLen = r.Remaining - lenBytes;
                if (objLen < 0) throw new UFormatException($"Sound {Path}: short UE2 trailer");
                if (Hp3LipSyncKind != 0)
                {
                    Hp3LipSyncData = new byte[objLen];
                    Buffer.BlockCopy(Package.Data, r.Position, Hp3LipSyncData, 0, objLen);
                }
                else if (objLen != 0) throw new UFormatException($"Sound {Path}: {objLen} bytes without a lip-sync object");
                r.Skip(objLen);
                if (lenBytes != 0) Hp3DecodedLength = r.I32();
            }
            if (!r.AtEnd) throw new UFormatException($"Sound {Path}: {r.Remaining} unread bytes after the UE2 trailer");
        }

        void ReadHp2(UReader r)
        {
            // tools/hp2/sounds.py read_sound (verified on all HP2 Sound exports, v79).
            Hp2Flags = r.I32();
            Hp2Duration = r.F32();
            Hp2Samples = r.I32();
            Hp2Bits = r.I32();
            Hp2Channels = r.I32();
            Hp2Rate = r.I32();
            ReadLazyBytes(r, out int off, out int len);
            PayloadOffset = off;
            PayloadLength = len;
            TrailerOffset = r.Position;
            if ((Hp2Flags & 0x80) != 0)
            {
                ReadLazyBytes(r, out int lo, out int ll);
                LipSync = new byte[ll];
                Buffer.BlockCopy(Package.Data, lo, LipSync, 0, ll);
            }
            if (!r.AtEnd) throw new UFormatException($"Sound {Path}: {r.Remaining} unread bytes");
        }

        /// <summary>TLazyArray&lt;BYTE&gt;: [INT skip (absolute end offset), v&gt;=63] compact count, bytes.</summary>
        void ReadLazyBytes(UReader r, out int offset, out int length)
        {
            int skip = Package.Version >= 63 ? r.I32() : -1;
            length = r.Index();
            if (length < 0) throw new UFormatException($"{Path}: negative lazy array size");
            offset = r.Position;
            r.Skip(length);
            if (skip >= 0 && skip != r.Position)
                throw new UFormatException($"{Path}: lazy array skip 0x{skip:X} != end 0x{r.Position:X}");
        }

        void Sniff()
        {
            var d = Package.Data;
            if (WaveFile.IsRiffWave(d, PayloadOffset, PayloadLength))
            {
                Codec = SoundCodec.RiffWave;
                Wave = WaveFile.Parse(d, PayloadOffset, PayloadLength);
                return;
            }
            if (string.Equals(Format, "XA", StringComparison.OrdinalIgnoreCase)) { Codec = SoundCodec.EaXa; return; }
            if (PayloadLength >= 4 && d[PayloadOffset] == 'B' && d[PayloadOffset + 1] == 'I' && d[PayloadOffset + 2] == 'K')
            {
                Codec = SoundCodec.Bink;
                Bink = BinkFile.Parse(d, PayloadOffset, PayloadLength);
                return;
            }
            if (PayloadLength >= 4 && d[PayloadOffset] == 'O' && d[PayloadOffset + 1] == 'g' && d[PayloadOffset + 2] == 'g')
            { Codec = SoundCodec.Ogg; return; }
            Mpeg = MpegStreamInfo.Scan(d, PayloadOffset, PayloadLength);
            if (Mpeg != null) Codec = Mpeg.First.Layer == 2 ? SoundCodec.MpegLayer2 : SoundCodec.MpegOther;
        }

        public int SampleRate => Codec == SoundCodec.RiffWave ? Wave.SampleRate
            : Mpeg != null ? Mpeg.First.SampleRate : Bink != null && Bink.Tracks.Length > 0 ? Bink.Tracks[0].SampleRate : Hp2Rate;
        public int Channels => Codec == SoundCodec.RiffWave ? Wave.Channels
            : Mpeg != null ? Mpeg.Channels : Codec == SoundCodec.EaXa ? Math.Max(1, Hp2Channels)
            : Bink != null && Bink.Tracks.Length > 0 ? Bink.Tracks[0].Channels : 0;

        /// <summary>
        /// The engine's looping flag. v&gt;=70: trailer IsLooping. v&lt;70: set by USound::SetupVarsForVersion70
        /// (Engine.dll!0x7f9a0) when the WAV has sample loops (FWaveModInfo; HP1: the 26 v69 WAVs with 'smpl').
        /// HP2: **uncertain** (no flag identified), false.
        /// </summary>
        public bool IsLooping
        {
            get
            {
                if (Package.Version >= 77) return false;
                if (Package.Version >= 70) return Trailer.Length > 0 && Trailer[0] != 0;
                return Wave != null && Wave.Loops.Count > 0;
            }
        }

        /// <summary>
        /// Duration as the game computes it without decoding (USound::GetDuration → FSoundData::GetPeriod,
        /// Engine.dll!0x7ec40): MP2: UncompressedLength * 8 / (rate * channels * 16) with rate/channels from the
        /// first frame header; WAV: data length * 8 / (rate * channels * bits). HP2: the stored FLOAT.
        /// Returns 0 where the game would (HP1 Menu_sfx s_menu_enter: all-zero trailer). For an MP2 sound without a
        /// trailer (none in HP1; the engine then decodes to measure, Engine.dll!0x7fb00) the decoded length is used.
        /// This is the value AActor.GetSoundDuration returns to script, so gameplay timing must use it.
        /// </summary>
        public double StoredDuration
        {
            get
            {
                if (Package.Version >= 77 && Package.Version < 80) return Hp2Duration;
                switch (Codec)
                {
                    case SoundCodec.RiffWave:
                        return Wave.Seconds;
                    case SoundCodec.MpegLayer2:
                    case SoundCodec.MpegOther:
                        if (StoredUncompressedLength is int u)
                            return u * 8.0 / ((double)Mpeg.First.SampleRate * Mpeg.First.Channels * 16);
                        return Mpeg.Seconds;
                    case SoundCodec.Bink:
                        // HP3 FSoundData::GetPeriod (!0x103e9bf0): USound+0x70 == -1 → TotalFrames · FrameRateDiv /
                        // FrameRate (float); else +0x70 / (channels · bits / 8 · rate) of track 0.
                        if (Hp3DecodedLength is int len && len != -1 && Bink.Tracks.Length > 0)
                        {
                            var t = Bink.Tracks[0];
                            return (float)len / ((float)t.Channels * ((t.Bits16 ? 16 : 8) / 8.0f) * t.SampleRate);
                        }
                        return Bink.FpsNum > 0 ? (float)((double)Bink.Frames * Bink.FpsDen / Bink.FpsNum) : 0;
                    default:
                        return 0;
                }
            }
        }

        /// <summary>
        /// Decodes the payload to 16-bit PCM. MP2: whole frames (1152 samples each, no delay trimming).
        /// WAV: the PCM data with the first smpl loop. XA: mono EA-XA trimmed to the stored sample count.
        /// For looping sounds without a smpl loop the whole clip is the loop region.
        /// </summary>
        public PcmAudio Decode()
        {
            PcmAudio pcm;
            switch (Codec)
            {
                case SoundCodec.RiffWave:
                    pcm = Wave.Decode(Package.Data);
                    break;
                case SoundCodec.MpegLayer2:
                    pcm = Layer2Decoder.Decode(Package.Data, PayloadOffset, PayloadLength);
                    break;
                case SoundCodec.EaXa:
                    if (Hp2Channels > 1) throw new NotSupportedException("multi-channel EA-XA");
                    pcm = new PcmAudio(Hp2Rate, 1, EaXaDecoder.Decode(Package.Data, PayloadOffset, PayloadLength, Hp2Samples));
                    break;
                case SoundCodec.Bink:
                    pcm = BinkAudioDecoder.Decode(Bink, 0, out _);
                    // HP3 USound::Decompress (!0x103ea9b0): a set +0x70 pads with zeros / truncates the PCM bytes.
                    if (Hp3DecodedLength is int target && target != -1 && target >= 0)
                    {
                        int want = target / 2;
                        want -= want % pcm.Channels;
                        if (want != pcm.Samples.Length)
                        {
                            var s = new short[want];
                            Array.Copy(pcm.Samples, s, Math.Min(want, pcm.Samples.Length));
                            pcm = new PcmAudio(pcm.SampleRate, pcm.Channels, s);
                        }
                    }
                    break;
                default:
                    throw new NotSupportedException($"Sound {Path}: codec {Codec} (format '{Format}') is not decodable");
            }
            if (IsLooping && !pcm.HasLoop)
            {
                pcm.LoopStart = 0;
                pcm.LoopEnd = pcm.Frames;
            }
            return pcm;
        }

        public override string ToString() => $"Sound {Package.Name}.{Path} ({Format}, {Codec})";
    }
}
