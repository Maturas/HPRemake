namespace Psx.Formats.Audio
{
    /// <summary>
    /// P1.3: plays decoded SPU PCM the way the voice walks it: from the start to the end block, then (looping voices)
    /// on from the repeat address (<see cref="SpuAdpcm.DecodeVoice"/> loopStart) for ever. A non-looping voice yields
    /// silence after its end. The host pulls samples at the sample's own rate (pitch is the host's resampling).
    /// </summary>
    public sealed class SpuVoiceReader
    {
        readonly short[] _pcm;
        readonly int _loopStart;
        readonly bool _loops;
        int _pos;

        public SpuVoiceReader(short[] pcm, bool loops, int loopStart, int channels = 1)
        {
            _pcm = pcm;
            _loops = loops && pcm.Length > 0;
            loopStart *= channels;   // FB1119 P5: interleaved stereo: the repeat point is a frame, the read position a sample
            _loopStart = loopStart >= 0 && loopStart < pcm.Length ? loopStart : 0;
        }

        /// <summary>Sample index of the next sample.</summary>
        public int Position => _pos;
        public bool Finished => !_loops && _pos >= _pcm.Length;

        public void Restart() => _pos = 0;

        /// <summary>Fills <paramref name="dst"/> with the next samples as floats (-1..1).</summary>
        public void Read(float[] dst)
        {
            for (int i = 0; i < dst.Length; i++)
            {
                if (_pos >= _pcm.Length)
                {
                    if (!_loops) { dst[i] = 0; continue; }
                    _pos = _loopStart;
                }
                dst[i] = _pcm[_pos++] / 32768f;
            }
        }
    }
}
