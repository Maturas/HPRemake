using System;
using Unreal.Formats.Core;

namespace Unreal.Formats.Audio
{
    /// <summary>
    /// HP3's viseme lip-sync data (USound kind 2, the <c>FLipGenLipSync</c> object; vtable !0x1066ad8c in HP3 Engine.dll).
    /// <para>Serialize (!0x103eb750): INT +0x1c, INT +0x20 <see cref="Rate"/> (frames per second, 30 in every line),
    /// INT +0x24 <see cref="First"/> (the first frame, negative: the lead-in before the voice), INT +0x28
    /// <see cref="Last"/>, then TArray&lt;FLOAT&gt; +0x2c: <see cref="CurvesPerFrame"/> = 26 values for every frame
    /// First..Last. The text import (!0x103e8b80) reads +0x1c from the source's second line and "%d\t%d\t%d" (rate,
    /// first, last) from its ninth, then one line of floats per frame (the first token, the frame number, skipped).</para>
    /// <para>Curve value (!0x103e8e50): frame = Clamp(ftol(Rate · t), 0, Last); index = (frame − First) · 26 + curve, cut
    /// to Num − 1. Channel value (!0x103ea1d0): the curves listed for the channel (table !0x10732738, 9 entries of 0x30
    /// bytes: stage, anim name, weight, count, curve indices) that are &gt; 0.001, each · weight, averaged over those
    /// counted (0 when none).</para>
    /// <para>Driving (FLipGenLipSync, presentation): Init (!0x103e9f90, from UALAudioSubsystem::PlaySound) on the sound's
    /// actor if it has a skeletal mesh instance and its Pawn.MouthBone ('Body__Mouth') exists: for each of the 9 stages
    /// SetBlendParams(stage, 1.0, 0.5, 0, MouthBone, local), PlayAnim(stage, name, rate 0), frame 0.5, SetBlendAlpha 0.
    /// Update (!0x103eb5f0, every audio tick): when ≥ 0.033 s passed since the last update, for each channel
    /// UpdateBlendAlpha(stage, value · 0.8, 0.2) — <see cref="StepAlpha"/>. Stop (!0x103e7d70, from StopSound):
    /// BlendToAlpha(stage, 0, 0.2 s).</para>
    /// </summary>
    public sealed class Hp3LipSync
    {
        public const int CurvesPerFrame = 26;
        public const int Channels = 9;
        /// <summary>KWPawn.LIPSYNC_ANIMCHANNEL_MIN: stage of channel 0 (25..33).</summary>
        public const int FirstStage = 25;
        /// <summary>FLipGenLipSync::Update throttle (!0x103eb5f0): 0.033 s (float 0.032999999821186066).</summary>
        public const double UpdateInterval = 0.032999999821186066;
        public const float AlphaScale = 0.8f, AlphaStep = 0.2f, StopBlendTime = 0.2f;
        /// <summary>Pawn.MouthBone's default (Engine.Pawn defaultproperties).</summary>
        public const string DefaultMouthBone = "Body__Mouth";

        /// <summary>The 9 channels (table !0x10732738): anim name, weight, curves.</summary>
        public static readonly (string Anim, float Weight, int[] Curves)[] Table =
        {
            ("AI", 1.0f, new[] { 2 }),
            ("E", 0.6f, new[] { 0 }),
            ("O", 1.0f, new[] { 3 }),
            ("U", 1.0f, new[] { 4 }),
            ("CDGKNRSthYZ", 1.0f, new[] { 1, 6, 7, 9, 12, 14 }),
            ("L", 1.0f, new[] { 10 }),
            ("WQ", 1.0f, new[] { 5, 13 }),
            ("MBP", 1.0f, new[] { 11 }),
            ("FV", 1.0f, new[] { 8 }),
        };

        /// <summary>+0x1c (the source's second line; meaning not used by the engine at run time).</summary>
        public int Header { get; private set; }
        public int Rate { get; private set; }
        public int First { get; private set; }
        public int Last { get; private set; }
        public float[] Values { get; private set; }
        public int Frames => Last - First + 1;

        public static Hp3LipSync Parse(byte[] data)
        {
            if (data == null || data.Length < 17) return null;
            var r = new UReader(data);
            var l = new Hp3LipSync { Header = r.I32(), Rate = r.I32(), First = r.I32(), Last = r.I32() };
            int n = r.Index();
            if (n < 0 || n * 4 > r.Remaining) throw new UFormatException($"lip sync: {n} floats in {r.Remaining} bytes");
            var v = new float[n];
            for (int i = 0; i < n; i++) v[i] = r.F32();
            l.Values = v;
            if (!r.AtEnd) throw new UFormatException($"lip sync: {r.Remaining} unread bytes");
            return l;
        }

        /// <summary>The frame used at <paramref name="seconds"/> since the sound started (!0x103e8e50).</summary>
        public int FrameAt(float seconds)
        {
            // fild Rate; fmul t; _ftol (truncation toward zero); Clamp(x, 0, Last) (!0x10344fc0).
            double x = (double)Rate * seconds;
            int f = x >= int.MaxValue ? int.MaxValue : x <= int.MinValue ? int.MinValue : (int)x;
            if (f < 0) return 0;
            if (f >= Last) return Last;
            return f;
        }

        /// <summary>Curve <paramref name="curve"/> (0..25) at <paramref name="seconds"/> (!0x103e8e50).</summary>
        public float Curve(float seconds, int curve)
        {
            if (Values == null || Values.Length == 0) return 0f;
            int i = (FrameAt(seconds) - First) * CurvesPerFrame + curve;
            if (i >= Values.Length) i = Values.Length - 1;
            if (i < 0) i = 0;
            return Values[i];
        }

        /// <summary>Channel <paramref name="channel"/> (0..8) at <paramref name="seconds"/> (!0x103ea1d0).</summary>
        public float Channel(int channel, float seconds)
        {
            var e = Table[channel];
            float sum = 0f;
            int n = 0;
            foreach (int c in e.Curves)
            {
                float v = Curve(seconds, c);
                if (v > 0.001) { sum += v * e.Weight; n++; }
            }
            return n == 0 ? 0f : sum / n;
        }

        /// <summary>USkeletalMeshInstance::UpdateBlendAlpha (!0x104e9130): moves by at most <paramref name="rate"/>.</summary>
        public static float StepAlpha(float alpha, float dest, float rate)
        {
            float d = Math.Abs(alpha - dest);
            if (d > rate) return alpha < dest ? alpha + rate : alpha - rate;
            return dest;
        }
    }

    /// <summary>
    /// The run-time state of one FLipGenLipSync on one actor (presentation): call <see cref="Update"/> with the seconds
    /// since the sound started while it plays, <see cref="Stop"/> once when it stops, then <see cref="Fade"/> with the
    /// seconds since the stop until <see cref="Done"/>. <see cref="Alpha"/> holds the 9 stages' blend alphas.
    /// </summary>
    public sealed class Hp3LipSyncPlayer
    {
        public readonly Hp3LipSync Data;
        public readonly float[] Alpha = new float[Hp3LipSync.Channels];
        double _last;
        float[] _fadeFrom;
        public Hp3LipSyncPlayer(Hp3LipSync data) { Data = data; }

        /// <summary>FLipGenLipSync::Update (!0x103eb5f0) at <paramref name="elapsed"/> seconds; true when the alphas changed step.</summary>
        public bool Update(double elapsed)
        {
            if (_fadeFrom != null) return false;
            if (!(elapsed - _last >= Hp3LipSync.UpdateInterval)) return false;
            _last = elapsed;
            for (int i = 0; i < Hp3LipSync.Channels; i++)
                Alpha[i] = Hp3LipSync.StepAlpha(Alpha[i], Data.Channel(i, (float)elapsed) * Hp3LipSync.AlphaScale, Hp3LipSync.AlphaStep);
            return true;
        }

        /// <summary>StopSound → BlendToAlpha(stage, 0, 0.2 s) (!0x103e7d70).</summary>
        public void Stop() { if (_fadeFrom == null) _fadeFrom = (float[])Alpha.Clone(); }
        public bool Stopped => _fadeFrom != null;

        /// <summary>The linear blend to 0 over 0.2 s, <paramref name="sinceStop"/> seconds after <see cref="Stop"/>.</summary>
        public void Fade(float sinceStop)
        {
            if (_fadeFrom == null) return;
            float k = Hp3LipSync.StopBlendTime <= 0 ? 0f : Math.Max(0f, 1f - sinceStop / Hp3LipSync.StopBlendTime);
            for (int i = 0; i < Alpha.Length; i++) Alpha[i] = _fadeFrom[i] * k;
        }

        public bool Done
        {
            get
            {
                if (_fadeFrom == null) return false;
                foreach (var a in Alpha) if (a > 0f) return false;
                return true;
            }
        }
    }
}
