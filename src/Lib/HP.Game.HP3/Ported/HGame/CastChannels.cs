using System;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.HGame
{
    /// <summary>
    /// H3.9 T8 (owner feedback FB1119 T8, "Harry doesn't ready his wand at all; after casting the wand VFX gets stuck"):
    /// HGame.HPCharacter's two cast channels as the original plays them (work/hp3/src/HGame/HPCharacter.uc):
    /// castChannel 14 from castBone 'Body_rClav' (the wand arm, always) and castChannel2 12 from castBone2 'body_root'
    /// (the whole body, blended in only while standing: StateCasting/StateCast.Tick). StateCasting loops castHoldAnim
    /// ('castaim', the wand readied) on both; castSpell plays castReleaseAnim ('Cast1') on both; the release's
    /// finalizeSpell notify casts; AnimEnd of a cast channel (global) or leaving StateCast freezes both channels where they
    /// are and blends them to alpha 0 over castUnblendTime (blendOutCast), uncovering channel 0 (idle/walk) again.
    /// Channel 0 keeps the movement animation the whole time (before: the cast replaced it, H3.7's approximation).
    /// The engine side (USkeletalMeshInstance channels): AnimBlendParams(channel, alpha, …, bone) sets the alpha at once;
    /// AnimBlendToAlpha(channel, alpha, time) moves it there over time (each call restarts the interval from the current
    /// alpha, so the per-tick calls of StateCasting approach the target); PlayAnim/LoopAnim (frame 0, rate =
    /// Rate·SeqRate/NumFrames, UE1 frame convention 0..1 − 1/NumFrames); FreezeAnimAt(time) (rate 0); GetAnimTime;
    /// notifies of the sequence fire on the channel; AnimEnd(channel) once at the end of a non-looping animation.
    /// **Not the original (labelled):** PlayAnim's tween time into a channel is not modelled (the alpha blend is); the
    /// notifies of the release fire on both channels (finalizeSpell is guarded by bJustCast); the presentation draws each
    /// channel as a UE2 blend stage (per-bone slerp from the channel's bone down, stage order 12 then 14).
    /// </summary>
    public partial class HPCharacter
    {
        // Channel slots: 0 = castChannel (14), 1 = castChannel2 (12). Plain fields (snapshot).
        public Name CastChSeq0, CastChSeq1;
        public float CastChFrame0, CastChFrame1, CastChRate0, CastChRate1, CastChLast0, CastChLast1;
        public float CastChAlpha0, CastChAlpha1, CastChTarget0, CastChTarget1, CastChInterval0, CastChInterval1;
        public bool CastChLoop0, CastChLoop1, CastChEnded0, CastChEnded1;

        struct CastCh
        {
            public Name Seq;
            public float Frame, Rate, Last, Alpha, Target, Interval;
            public bool Loop, Ended;
        }

        int CastSlot(int channel) => channel == castChannel ? 0 : channel == castChannel2 ? 1 : -1;

        CastCh LoadCh(int slot) => slot == 0
            ? new CastCh { Seq = CastChSeq0, Frame = CastChFrame0, Rate = CastChRate0, Last = CastChLast0, Alpha = CastChAlpha0, Target = CastChTarget0, Interval = CastChInterval0, Loop = CastChLoop0, Ended = CastChEnded0 }
            : new CastCh { Seq = CastChSeq1, Frame = CastChFrame1, Rate = CastChRate1, Last = CastChLast1, Alpha = CastChAlpha1, Target = CastChTarget1, Interval = CastChInterval1, Loop = CastChLoop1, Ended = CastChEnded1 };

        void StoreCh(int slot, in CastCh c)
        {
            if (slot == 0) { CastChSeq0 = c.Seq; CastChFrame0 = c.Frame; CastChRate0 = c.Rate; CastChLast0 = c.Last; CastChAlpha0 = c.Alpha; CastChTarget0 = c.Target; CastChInterval0 = c.Interval; CastChLoop0 = c.Loop; CastChEnded0 = c.Ended; }
            else { CastChSeq1 = c.Seq; CastChFrame1 = c.Frame; CastChRate1 = c.Rate; CastChLast1 = c.Last; CastChAlpha1 = c.Alpha; CastChTarget1 = c.Target; CastChInterval1 = c.Interval; CastChLoop1 = c.Loop; CastChEnded1 = c.Ended; }
        }

        /// <summary>AnimBlendParams(channel, Alpha, …) on a cast channel: the alpha at once (the bone is the class's castBone/castBone2).</summary>
        public void CastAnimBlendParams(int channel, float alpha)
        {
            int s = CastSlot(channel);
            if (s < 0) return;
            var c = LoadCh(s);
            c.Alpha = c.Target = Math.Clamp(alpha, 0f, 1f);
            c.Interval = 0f;
            StoreCh(s, c);
        }

        /// <summary>AnimBlendToAlpha(channel, Alpha, Time) on a cast channel.</summary>
        public void CastAnimBlendToAlpha(int channel, float alpha, float time)
        {
            int s = CastSlot(channel);
            if (s < 0) return;
            var c = LoadCh(s);
            c.Target = Math.Clamp(alpha, 0f, 1f);
            if (time <= 0f) { c.Alpha = c.Target; c.Interval = 0f; }
            else c.Interval = time;
            StoreCh(s, c);
        }

        /// <summary>PlayAnim / LoopAnim(Sequence, Rate, TweenTime, channel) on a cast channel.</summary>
        public void CastPlayAnim(int channel, Name sequence, float rate, bool loop)
        {
            int s = CastSlot(channel);
            if (s < 0 || sequence.IsNone || XLevel?.Anims == null || !XLevel.Anims.TryGetSequence(Mesh, sequence, out var info) || info.NumFrames <= 0) return;
            var c = LoadCh(s);
            c.Seq = sequence;
            c.Frame = 0f;
            c.Rate = rate * info.Rate / info.NumFrames;
            c.Last = 1f - 1f / info.NumFrames;
            c.Loop = loop;
            c.Ended = false;
            StoreCh(s, c);
        }

        /// <summary>FreezeAnimAt(Time, channel): the channel stops at that frame.</summary>
        public void CastFreezeAnimAt(float time, int channel)
        {
            int s = CastSlot(channel);
            if (s < 0) return;
            var c = LoadCh(s);
            c.Frame = time;
            c.Rate = 0f;
            StoreCh(s, c);
        }

        /// <summary>GetAnimTime(channel) of a cast channel (frame 0..1).</summary>
        public float CastGetAnimTime(int channel) { int s = CastSlot(channel); return s < 0 ? 0f : LoadCh(s).Frame; }

        /// <summary>GetAnimSequence(channel) of a cast channel.</summary>
        public Name CastGetAnimSequence(int channel) { int s = CastSlot(channel); return s < 0 ? Name.None : LoadCh(s).Seq; }

        /// <summary>A cast channel for the presentation: bone, sequence, frame (0..1), alpha.</summary>
        public bool CastChannelPose(int slot, out Name bone, out Name sequence, out float frame, out float alpha)
        {
            var c = LoadCh(slot);
            bone = slot == 0 ? castBone : castBone2;
            sequence = c.Seq;
            frame = c.Frame;
            alpha = c.Alpha;
            return !c.Seq.IsNone && c.Alpha > 0f;
        }

        /// <summary>H3.10: the cast channels as blend stages for the simulation's bone evaluation (HP.Sim
        /// Actor.Ue2GetBoneCoords), the same channels and order the presentation draws (Hp3Simulation.ReadCastChannels).</summary>
        public override void Ue2DrawnBlendStages(System.Collections.Generic.List<Ue2BlendStage> into)
        {
            for (int slot = 0; slot < 2; slot++)
                if (CastChannelPose(slot, out var bone, out var seq, out var frame, out var alpha))
                    into.Add(new Ue2BlendStage { Bone = bone, Sequence = seq, Frame = frame, Alpha = alpha, Stage = CastChannelNumber(slot) });
            base.Ue2DrawnBlendStages(into);   // HPPawn: the knock-back channel 22 (HeroDamage.cs)
        }

        /// <summary>The UE2 channel numbers of the two slots (presentation stage order).</summary>
        public int CastChannelNumber(int slot) => slot == 0 ? castChannel : castChannel2;

        /// <summary>HGame.HPCharacter.SetupCastingAnimation (end of PostBeginPlay): both cast channels at alpha 0 on their bones.</summary>
        public virtual void SetupCastingAnimation()
        {
            CastAnimBlendParams(castChannel2, 0f);
            CastAnimBlendParams(castChannel, 0f);
        }

        /// <summary>HGame.HPCharacter.playCastAim: castHoldAnim looped on both cast channels.</summary>
        public virtual void playCastAim()
        {
            CastPlayAnim(castChannel, castHoldAnim, castHoldAnimRate, true);
            CastPlayAnim(castChannel2, castHoldAnim, castHoldAnimRate, true);
        }

        /// <summary>Advances both cast channels (USkeletalMeshInstance::UpdateAnimation for channels 12 and 14, in that
        /// order): the blend alpha, the frame, the sequence's notifies, AnimEnd(channel) once at the end.</summary>
        public override void Ue2TickExtraChannels(float dt)
        {
            base.Ue2TickExtraChannels(dt);
            foreach (int slot in new[] { 1, 0 })
            {
                var c = LoadCh(slot);
                if (c.Interval > 0f)
                {
                    float f = Math.Min(dt / c.Interval, 1f);
                    c.Alpha += (c.Target - c.Alpha) * f;
                    c.Interval -= dt;
                    if (c.Interval <= 0f) { c.Alpha = c.Target; c.Interval = 0f; }
                }
                bool ended = false;
                if (!c.Seq.IsNone && !c.Ended && c.Rate > 0f)
                {
                    float old = c.Frame, now = old + c.Rate * dt;
                    StoreCh(slot, c);
                    if (XLevel?.Anims != null && XLevel.Anims.TryGetSequence(Mesh, c.Seq, out var info) && info.Notifys != null)
                        foreach (var n in info.Notifys)
                            if (n.Time > old && n.Time <= now) { AnimNotify(n.Function); if (bDeleteMe) return; }
                    c = LoadCh(slot);   // a notify may have changed the channel
                    if (c.Rate > 0f && !c.Ended && c.Frame == old)
                    {
                        if (now >= c.Last)
                        {
                            if (c.Loop) c.Frame = c.Last > 0f ? now - (float)Math.Floor(now / c.Last) * c.Last : 0f;
                            else { c.Frame = c.Last; c.Ended = true; ended = true; }
                        }
                        else c.Frame = now;
                    }
                }
                StoreCh(slot, c);
                if (ended) { CastChannelAnimEnd(CastChannelNumber(slot)); if (bDeleteMe) return; }
            }
        }

        /// <summary>
        /// AnimEnd(Channel) for a cast channel: StateCast's (castChannel2 → GotoState(''); its EndState blends the channels
        /// out), StateCasting's (Super: KWPawn/Pawn do nothing for channels above 1), else HPCharacter's global one
        /// (blendOutCast(castUnblendTime)). **Not the original (labelled):** other states' AnimEnd overrides are taken as
        /// the global one for the cast channels.
        /// </summary>
        public virtual void CastChannelAnimEnd(int channel)
        {
            if (IsInState("StateCast")) { if (channel == castChannel2) GotoState(Name.None); return; }
            if (IsInState("StateCasting")) return;
            if (channel == castChannel || channel == castChannel2) blendOutCast(castUnblendTime);
        }
    }
}
