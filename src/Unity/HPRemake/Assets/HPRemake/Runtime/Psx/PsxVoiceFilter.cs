using Psx.Formats.Audio;
using UnityEngine;

namespace HPRemake.Psx
{
    /// <summary>
    /// P1.3 (p1next): the SPU side of one PS1 voice on its AudioSource (which plays the decoded mono PCM at volume 1,
    /// centred): the ADSR envelope (<see cref="SpuAdsr"/>, 44.1 kHz ticks scaled to the output rate) and the signed
    /// left / right volumes (<see cref="global::Psx.Vm.PsxSound.ChannelGains"/>: a negative side is the phase-inverted
    /// "behind the listener" channel of !0x4D0EC). Key off runs the release; <see cref="Finished"/> tells the owner to
    /// recycle the source. // Not the original: the SPU's 22 kHz-ish per-voice interpolation and mixing order are Unity's.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class PsxVoiceFilter : MonoBehaviour
    {
        SpuAdsr _env;
        volatile float _left, _right;
        double _ticksPerSample = 1, _acc;
        volatile bool _finished;
        public bool Finished => _finished;

        public void Begin(ushort adsr1, ushort adsr2, float left, float right)
        {
            _env = new SpuAdsr(adsr1, adsr2);
            _left = left; _right = right;
            _finished = false; _acc = 0;
            _ticksPerSample = 44100.0 / AudioSettings.outputSampleRate;
        }

        public void SetGains(float left, float right) { _left = left; _right = right; }

        public void KeyOff() => _env?.KeyOff();

        void OnAudioFilterRead(float[] data, int channels)
        {
            var env = _env;
            if (env == null) { System.Array.Clear(data, 0, data.Length); return; }
            float l = _left, r = _right;
            for (int i = 0; i < data.Length; i += channels)
            {
                _acc += _ticksPerSample;
                while (_acc >= 1) { env.Tick(); _acc -= 1; }
                float e = env.Level / 32767f;
                if (channels >= 2)
                {
                    data[i] *= e * l;
                    data[i + 1] *= e * r;
                    for (int c = 2; c < channels; c++) data[i + c] = 0;
                }
                else data[i] *= e * (Mathf.Abs(l) + Mathf.Abs(r)) * 0.5f;
            }
            if (env.State == SpuAdsr.Phase.Off) _finished = true;
        }
    }
}
