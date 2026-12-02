using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Unreal.Formats.Audio
{
    /// <summary>One loop of a RIFF 'smpl' chunk. Start and End are sample frames; End is inclusive as stored.</summary>
    public struct WaveLoop
    {
        public int CuePointId;
        public int Type;
        public int Start;
        public int End;
        public int Fraction;
        public int PlayCount;
    }

    /// <summary>
    /// RIFF/WAVE reader (fmt, data, smpl, cue) and 16-bit PCM writer.
    /// HP1: 174 Sound payloads with FName 'WAV' + 4 loose files, all PCM (tag 1) 8/16-bit, 27 with a 'smpl' loop
    /// (docs/analysis/HP1.md §3; work/hp1/sounds_census.txt).
    /// </summary>
    public sealed class WaveFile
    {
        public int FormatTag;
        public int Channels;
        public int SampleRate;
        public int BitsPerSample;
        public int BlockAlign;
        /// <summary>Absolute offset of the 'data' chunk body in the buffer passed to <see cref="Parse"/>.</summary>
        public int DataOffset = -1;
        /// <summary>Declared 'data' chunk size (may exceed the bytes present; see <see cref="DataAvailable"/>).</summary>
        public int DataLength;
        public int DataAvailable;
        public List<WaveLoop> Loops = new List<WaveLoop>();
        public int CuePoints;
        public List<string> Chunks = new List<string>();

        public bool IsPcm => FormatTag == 1 && (BitsPerSample == 8 || BitsPerSample == 16);
        /// <summary>Sample frames in the data chunk.</summary>
        public int Frames => BlockAlign > 0 ? DataAvailable / BlockAlign : 0;
        /// <summary>Data length / byte rate; this is how Engine.dll FSoundData::GetPeriod (0x7ec40) times a WAV.</summary>
        public double Seconds => SampleRate > 0 && Channels > 0 && BitsPerSample > 0
            ? DataLength * 8.0 / ((double)SampleRate * Channels * BitsPerSample) : 0;

        public static bool IsRiffWave(byte[] d, int offset, int length) =>
            length >= 12 && d[offset] == 'R' && d[offset + 1] == 'I' && d[offset + 2] == 'F' && d[offset + 3] == 'F' &&
            d[offset + 8] == 'W' && d[offset + 9] == 'A' && d[offset + 10] == 'V' && d[offset + 11] == 'E';

        public static WaveFile Parse(byte[] d) => Parse(d, 0, d.Length);

        public static WaveFile Parse(byte[] d, int offset, int length)
        {
            if (!IsRiffWave(d, offset, length)) throw new FormatException("not a RIFF/WAVE file");
            var w = new WaveFile();
            int end = offset + length, p = offset + 12;
            while (p + 8 <= end)
            {
                string id = Encoding.ASCII.GetString(d, p, 4);
                int size = BitConverter.ToInt32(d, p + 4);
                int body = p + 8;
                w.Chunks.Add(id);
                if (size < 0) break;
                int avail = Math.Min(size, end - body);
                switch (id)
                {
                    case "fmt ":
                        if (avail >= 16)
                        {
                            w.FormatTag = BitConverter.ToUInt16(d, body);
                            w.Channels = BitConverter.ToUInt16(d, body + 2);
                            w.SampleRate = BitConverter.ToInt32(d, body + 4);
                            w.BlockAlign = BitConverter.ToUInt16(d, body + 12);
                            w.BitsPerSample = BitConverter.ToUInt16(d, body + 14);
                        }
                        break;
                    case "data":
                        if (w.DataOffset < 0)
                        {
                            w.DataOffset = body;
                            w.DataLength = size;
                            w.DataAvailable = avail;
                        }
                        break;
                    case "smpl":
                        // smpl: 9 DWORDs header (loop count at +28), then 24-byte loop records from +36.
                        if (avail >= 36)
                        {
                            int n = BitConverter.ToInt32(d, body + 28);
                            for (int i = 0; i < n && 36 + 24 * i + 24 <= avail; i++)
                            {
                                int o = body + 36 + 24 * i;
                                w.Loops.Add(new WaveLoop
                                {
                                    CuePointId = BitConverter.ToInt32(d, o),
                                    Type = BitConverter.ToInt32(d, o + 4),
                                    Start = BitConverter.ToInt32(d, o + 8),
                                    End = BitConverter.ToInt32(d, o + 12),
                                    Fraction = BitConverter.ToInt32(d, o + 16),
                                    PlayCount = BitConverter.ToInt32(d, o + 20),
                                });
                            }
                        }
                        break;
                    case "cue ":
                        if (avail >= 4) w.CuePoints = BitConverter.ToInt32(d, body);
                        break;
                }
                p = body + size + (size & 1);
            }
            if (w.DataOffset < 0) throw new FormatException("RIFF/WAVE without a data chunk");
            return w;
        }

        /// <summary>
        /// PCM payload to 16-bit samples (8-bit unsigned: (b - 128) * 256). The first smpl loop becomes the loop
        /// region (End made exclusive). Throws for non-PCM formats.
        /// </summary>
        public PcmAudio Decode(byte[] d)
        {
            if (!IsPcm) throw new NotSupportedException($"WAVE format tag {FormatTag}, {BitsPerSample} bit");
            int frames = Frames;
            var s = new short[frames * Channels];
            if (BitsPerSample == 16)
                for (int i = 0; i < s.Length; i++) s[i] = (short)(d[DataOffset + 2 * i] | (d[DataOffset + 2 * i + 1] << 8));
            else
                for (int i = 0; i < s.Length; i++) s[i] = (short)((d[DataOffset + i] - 128) << 8);
            var pcm = new PcmAudio(SampleRate, Channels, s);
            if (Loops.Count > 0)
            {
                pcm.LoopStart = Math.Max(0, Loops[0].Start);
                pcm.LoopEnd = Math.Min(frames, Loops[0].End + 1);
            }
            return pcm;
        }

        /// <summary>
        /// Writes a canonical 16-bit PCM RIFF/WAVE ('fmt ', 'data', plus a 'smpl' chunk with one forward loop
        /// when <paramref name="pcm"/> has a loop region).
        /// </summary>
        public static void Write(Stream s, PcmAudio pcm)
        {
            int dataBytes = pcm.Samples.Length * 2;
            bool loop = pcm.HasLoop;
            int smplBytes = loop ? 36 + 24 : 0;
            using var w = new BinaryWriter(s, Encoding.ASCII, true);
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write(4 + 8 + 16 + 8 + dataBytes + (loop ? 8 + smplBytes : 0));
            w.Write(Encoding.ASCII.GetBytes("WAVE"));
            w.Write(Encoding.ASCII.GetBytes("fmt "));
            w.Write(16);
            w.Write((short)1);
            w.Write((short)pcm.Channels);
            w.Write(pcm.SampleRate);
            w.Write(pcm.SampleRate * pcm.Channels * 2);
            w.Write((short)(pcm.Channels * 2));
            w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write(dataBytes);
            var buf = new byte[dataBytes];
            Buffer.BlockCopy(pcm.Samples, 0, buf, 0, dataBytes); // little-endian hosts (x86/x64/ARM)
            if (!BitConverter.IsLittleEndian)
                for (int i = 0; i < buf.Length; i += 2) { byte t = buf[i]; buf[i] = buf[i + 1]; buf[i + 1] = t; }
            w.Write(buf);
            if (loop)
            {
                w.Write(Encoding.ASCII.GetBytes("smpl"));
                w.Write(smplBytes);
                w.Write(0);                                   // manufacturer
                w.Write(0);                                   // product
                w.Write((int)(1000000000L / pcm.SampleRate)); // sample period (ns)
                w.Write(60);                                  // MIDI unity note
                w.Write(0);                                   // pitch fraction
                w.Write(0);                                   // SMPTE format
                w.Write(0);                                   // SMPTE offset
                w.Write(1);                                   // loop count
                w.Write(0);                                   // sampler data
                w.Write(0);                                   // cue point id
                w.Write(0);                                   // type: forward
                w.Write(pcm.LoopStart);
                w.Write(pcm.LoopEnd - 1);                     // inclusive
                w.Write(0);
                w.Write(0);                                   // play count: infinite
            }
        }

        public static byte[] ToBytes(PcmAudio pcm)
        {
            using var ms = new MemoryStream();
            Write(ms, pcm);
            return ms.ToArray();
        }
    }
}
