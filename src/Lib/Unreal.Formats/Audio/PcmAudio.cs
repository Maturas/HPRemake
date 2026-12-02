using System;

namespace Unreal.Formats.Audio
{
    /// <summary>
    /// Decoded audio: interleaved signed 16-bit samples, the common output of every decoder in this folder.
    /// Engine-free; a Unity AudioClip is built from <see cref="ToFloat"/>, <see cref="Frames"/>, <see cref="Channels"/>
    /// and <see cref="SampleRate"/>.
    /// </summary>
    public sealed class PcmAudio
    {
        public int SampleRate { get; }
        public int Channels { get; }
        /// <summary>Interleaved samples (frame-major: L0 R0 L1 R1 ...).</summary>
        public short[] Samples { get; }
        /// <summary>Loop start in sample frames, or -1 when the source carries no loop region.</summary>
        public int LoopStart { get; set; } = -1;
        /// <summary>Loop end in sample frames, exclusive; -1 when there is no loop region.</summary>
        public int LoopEnd { get; set; } = -1;

        public PcmAudio(int sampleRate, int channels, short[] samples)
        {
            if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
            SampleRate = sampleRate;
            Channels = channels;
            Samples = samples ?? throw new ArgumentNullException(nameof(samples));
        }

        /// <summary>Sample frames (samples per channel).</summary>
        public int Frames => Samples.Length / Channels;
        public double Duration => SampleRate > 0 ? (double)Frames / SampleRate : 0;
        public bool HasLoop => LoopStart >= 0 && LoopEnd > LoopStart;

        /// <summary>Interleaved float samples in [-1, 1) (s / 32768), the layout of Unity's AudioClip.SetData.</summary>
        public float[] ToFloat()
        {
            var f = new float[Samples.Length];
            for (int i = 0; i < f.Length; i++) f[i] = Samples[i] / 32768f;
            return f;
        }

        /// <summary>One channel as floats.</summary>
        public float[] ChannelToFloat(int channel)
        {
            var f = new float[Frames];
            for (int i = 0, j = channel; i < f.Length; i++, j += Channels) f[i] = Samples[j] / 32768f;
            return f;
        }
    }
}
