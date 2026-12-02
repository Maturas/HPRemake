using HP.Sim;

namespace HP.Sim.Tests;

/// <summary>
/// H3.8: HP3's own audio device rules (HP.Sim.Ue2AudioDevice — UALAudioSubsystem of HP3's ALAudio.dll and the Engine
/// side feeding it). Each case pins a rule read from the decompile (addresses in the class remarks).
/// </summary>
public class Ue2AudioTests
{
    static Ue2AudioDevice.Listener At(float x = 0, float y = 0, float z = 0) => new Ue2AudioDevice.Listener
    {
        Location = new Vector(x, y, z), ViewTarget = new Vector(x, y, z), Forward = new Vector(1, 0, 0), Right = new Vector(0, 1, 0),
    };

    [Fact]
    public void Globals_are_the_Core_dll_values()
    {
        Assert.Equal(100f, Ue2AudioDevice.MaxRadiusMultiplier);
        Assert.Equal(80f, Ue2AudioDevice.DefaultRadius);
    }

    [Fact]
    public void SoundPriority_matches_ALAudio()
    {
        var l = At();
        // volume factor 0.85 + 0.15·v, distance factor 1 − d/(r·100) clamped to 0.01..1, flag bonuses.
        Assert.Equal(1f, Ue2AudioDevice.SoundPriority(l, new Vector(0, 0, 0), 1f, 100f, 0), 5);
        Assert.Equal(0.85f + 0.15f * 0.5f, Ue2AudioDevice.SoundPriority(l, new Vector(0, 0, 0), 0.5f, 100f, 0), 5);
        Assert.Equal(0.5f, Ue2AudioDevice.SoundPriority(l, new Vector(5000, 0, 0), 1f, 100f, 0), 5);
        Assert.Equal(0.01f, Ue2AudioDevice.SoundPriority(l, new Vector(50000, 0, 0), 1f, 100f, 0), 5);
        Assert.Equal(0f, Ue2AudioDevice.SoundPriority(l, new Vector(0, 0, 0), 0f, 100f, 0), 5);
        Assert.Equal(1f, Ue2AudioDevice.SoundPriority(l, new Vector(50000, 0, 0), 1f, 0f, 0), 5);   // radius 0 → factor 1
        Assert.Equal(2f, Ue2AudioDevice.SoundPriority(l, Vector.Zero, 1f, 100f, 0x10), 5);         // no 3D +1
        Assert.Equal(3f, Ue2AudioDevice.SoundPriority(l, Vector.Zero, 1f, 100f, 0x8), 5);          // music +2
        Assert.Equal(2f, Ue2AudioDevice.SoundPriority(l, Vector.Zero, 1f, 100f, 0x4), 5);          // stream +1
        Assert.Equal(1f, Ue2AudioDevice.SoundPriority(l, Vector.Zero, 1f, 100f, 0x22), 5);         // ambient: no bonus
    }

    [Fact]
    public void Distance_model_is_inverse_distance_clamped_with_the_radius_as_reference()
    {
        Assert.Equal(1f, Ue2AudioDevice.InverseDistanceClamped(50f, 100f, 1f));
        Assert.Equal(1f, Ue2AudioDevice.InverseDistanceClamped(100f, 100f, 1f));
        Assert.Equal(0.5f, Ue2AudioDevice.InverseDistanceClamped(200f, 100f, 1f), 5);
        Assert.Equal(0.1f, Ue2AudioDevice.InverseDistanceClamped(1000f, 100f, 1f), 5);
        var d = new Ue2AudioDevice();
        var l = At();
        int ch = d.PlaySound(1, Ue2AudioDevice.SoundId(1, 1, false), "a", new Vector(400, 0, 0), 0.8f, 100f, 1f, 0, 0, 0, l, 0);
        Assert.Equal(100f, d.Sources[ch].Reference);
        Assert.Equal(0.8f * 100f / 400f, d.Sources[ch].Gain, 5);   // ref/(ref + 1·(400−100))
        Assert.True(d.Sources[ch].Pan > 0.99f || d.Sources[ch].Pan == 0f);
        // Flag 0x10 (no 3D): on the listener, full gain.
        int c2 = d.PlaySound(2, Ue2AudioDevice.SoundId(2, 1, false), "b", new Vector(4000, 0, 0), 0.8f, 100f, 1f, Ue2AudioDevice.FlagNo3D, 0, 0, l, 0);
        Assert.Equal(0.8f, d.Sources[c2].Gain, 5);
    }

    [Fact]
    public void Volume_and_pitch_are_clamped_and_radius_zero_is_the_default()
    {
        var d = new Ue2AudioDevice();
        int ch = d.PlaySound(1, Ue2AudioDevice.SoundId(1, 5, false), "line", Vector.Zero, 1.4f, 0f, 3f, 0, 0, 0, At(), 0);
        var s = d.Sources[ch];
        Assert.Equal(1f, s.Volume);
        Assert.Equal(1.4f, s.AskedVolume);
        Assert.Equal(2f, s.Pitch);
        Assert.Equal(80f, s.Radius);
        Assert.Equal(100f, s.Priority);   // SLOT_Talk
        int c2 = d.PlaySound(1, Ue2AudioDevice.SoundId(1, 1, false), "x", Vector.Zero, 0.5f, 10f, 0.1f, 0, 0, 0, At(), 0);
        Assert.Equal(0.5f, d.Sources[c2].Pitch);
    }

    [Fact]
    public void Slot_rules_replace_bail_steal_and_keep_speech()
    {
        var d = new Ue2AudioDevice(4);
        var l = At();
        int talk = d.PlaySound(7, Ue2AudioDevice.SoundId(7, 5, false), "line1", Vector.Zero, 1f, 100f, 1f, 0, 0, 0, l, 0);
        // The actor's next line on SLOT_Talk takes the same source.
        int talk2 = d.PlaySound(7, Ue2AudioDevice.SoundId(7, 5, false), "line2", Vector.Zero, 1f, 100f, 1f, 0, 0, 0, l, 0);
        Assert.Equal(talk, talk2);
        Assert.Equal("line2", d.Sources[talk].Sound);
        // bNoOverride on a busy slot: bail.
        Assert.Equal(-1, d.PlaySound(7, Ue2AudioDevice.SoundId(7, 5, true), "line3", Vector.Zero, 1f, 100f, 1f, 0, 0, 0, l, 0));
        // SLOT_None never replaces: three fill the remaining sources.
        for (int i = 0; i < 3; i++)
            Assert.True(d.PlaySound(9, Ue2AudioDevice.SoundId(9, 0, false), "fx" + i, new Vector(1000 * (i + 1), 0, 0), 1f, 100f, 1f, 0, 0, 0, l, 0) >= 0);
        // Full: a quieter, farther sound loses; a louder one steals the lowest priority (the farthest fx2), never the line.
        Assert.Equal(-1, d.PlaySound(9, Ue2AudioDevice.SoundId(9, 0, false), "far", new Vector(9000, 0, 0), 0.5f, 100f, 1f, 0, 0, 0, l, 0));
        int stolen = d.PlaySound(9, Ue2AudioDevice.SoundId(9, 0, false), "near", Vector.Zero, 1f, 100f, 1f, 0, 0, 0, l, 0);
        Assert.True(stolen >= 0);
        Assert.Contains(d.Sources, s => s.Sound == "line2");
        Assert.DoesNotContain(d.Sources, s => s.Sound == "fx2");
    }

    [Fact]
    public void A_volume_of_zero_takes_no_source()
    {
        var d = new Ue2AudioDevice(2);
        Assert.Equal(-1, d.PlaySound(1, Ue2AudioDevice.SoundId(1, 1, false), "mute", Vector.Zero, 0f, 100f, 1f, 0, 0, 0, At(), 0));
    }

    [Fact]
    public void Sounds_end_after_their_length_and_follow_their_actor()
    {
        var d = new Ue2AudioDevice(4);
        var pos = new Vector(100, 0, 0);
        d.ActorLocation = id => (true, pos);
        var l = At();
        int ch = d.PlaySound(3, Ue2AudioDevice.SoundId(3, 1, false), "step", pos, 1f, 100f, 1f, 0, 0, 0, l, 0, length: 0.5);
        d.Update(l, null, 0.0);
        pos = new Vector(300, 0, 0);
        d.Update(l, null, 0.3);
        Assert.Equal(300f, d.Sources[ch].X);
        Assert.Equal(1f / 3f, d.Sources[ch].Gain, 3);
        d.Update(l, null, 0.6);
        Assert.False(d.Sources[ch].Active);
        // A destroyed actor's (non-ambient) sound plays on where it was.
        int c2 = d.PlaySound(3, Ue2AudioDevice.SoundId(3, 1, false), "loop", pos, 1f, 100f, 1f, Ue2AudioDevice.FlagLoop, 0, 0, l, 0.6);
        d.NoteDestroy(3);
        Assert.True(d.Sources[c2].Active);
        Assert.Equal(0, d.Sources[c2].ActorId);
    }

    [Fact]
    public void Ambient_sounds_start_in_range_stop_out_of_range_and_follow_the_volume_rules()
    {
        var d = new Ue2AudioDevice(32);
        var a = new Ue2AudioDevice.Ambient { ActorId = 5, Sound = "rain", Location = new Vector(0, 0, 0), SoundRadius = 10f, SoundVolume = 200, SoundPitch = 32, LightScale = 1f };
        Ue2AudioDevice.Ambient? cur = a;
        d.ActorAmbient = id => cur;
        d.ActorLocation = id => (true, cur!.Value.Location);
        var list = new List<Ue2AudioDevice.Ambient> { a };
        d.Update(At(500), list, 0.0);                     // 500 ≤ 10·100: heard
        var s = d.Sources.Single(x => x.Active);
        Assert.Equal(5 * 16 + 8, s.Id);
        Assert.Equal(Ue2AudioDevice.AmbientFlags, s.Flags & 0x7f);
        Assert.True(s.Looping);
        Assert.Equal(0.5f, s.Pitch);                       // 32/64
        Assert.Equal(200f / 255f, s.Volume, 4);            // GetAmbientVolume (AmbientVolume 1) × SoundVolume 1
        Assert.Equal(10f / (10f + (500f - 10f)) * 200f / 255f, s.Gain, 4);
        d.Update(At(500), list, 0.1);
        Assert.Single(d.Sources.Where(x => x.Active));     // not started twice
        d.Update(At(1001), list, 0.2);                     // beyond 100 × radius: stops
        Assert.DoesNotContain(d.Sources, x => x.Active);
        // A lit ambient actor is scaled by LightBrightness/255; bFullVolume ignores AmbientVolume.
        d.AmbientVolume = 0.5f;
        cur = a with { LightScale = 0.25f, FullVolume = false };
        list[0] = cur.Value;
        d.Update(At(5), list, 0.3);
        d.Update(At(5), list, 0.35);
        s = d.Sources.Single(x => x.Active);
        Assert.Equal(200f / 255f * 0.5f, s.Volume, 4);
        Assert.Equal(200f / 255f * 0.5f * 0.25f, s.Gain, 4);
        // The actor changes its AmbientSound: stops.
        cur = a with { Sound = "wind" };
        d.Update(At(5), new List<Ue2AudioDevice.Ambient>(), 0.4);
        Assert.DoesNotContain(d.Sources, x => x.Active && x.Sound == "rain");
    }

    [Fact]
    public void The_viewers_own_ambient_sound_is_not_3D_and_candidates_go_by_priority()
    {
        var d = new Ue2AudioDevice(2);
        var own = new Ue2AudioDevice.Ambient { ActorId = 1, Sound = "own", Location = new Vector(50, 0, 0), SoundRadius = 1f, SoundVolume = 128, SoundPitch = 64, OwnedByViewer = true, LightScale = 1f };
        var near = new Ue2AudioDevice.Ambient { ActorId = 2, Sound = "near", Location = new Vector(10, 0, 0), SoundRadius = 100f, SoundVolume = 255, SoundPitch = 64, LightScale = 1f };
        var far = new Ue2AudioDevice.Ambient { ActorId = 3, Sound = "far", Location = new Vector(9000, 0, 0), SoundRadius = 100f, SoundVolume = 255, SoundPitch = 64, LightScale = 1f };
        d.ActorAmbient = id => id == 1 ? own : id == 2 ? near : far;
        d.Update(At(), new List<Ue2AudioDevice.Ambient> { far, own, near }, 0.0);
        var on = d.Sources.Where(x => x.Active).Select(x => x.Sound).ToList();
        Assert.Contains("own", on);                        // 0x32 → priority + 1
        Assert.Contains("near", on);
        Assert.DoesNotContain("far", on);
        Assert.Equal(Ue2AudioDevice.AmbientOwnFlags, d.Sources.First(x => x.Sound == "own").Flags & 0x7f);
    }

    [Fact]
    public void Occlusion_scales_the_reference_by_the_zone_multiplier_and_glides_over_a_second()
    {
        var d = new Ue2AudioDevice();
        bool clear = true;
        d.IsAudibleAt = (src, lis, id, occ) => clear;
        d.ZoneOf = p => p.X > 0 ? 2 : 1;
        d.ZoneDist = Ue2AudioDevice.ComputeZoneDist(new ulong[] { 0b001, 0b110, 0b110 });   // zones 1 and 2 connected
        var l = At(-10);
        l.Zone = 1;
        d.ActorLocation = id => (true, new Vector(100, 0, 0));
        int ch = d.PlaySound(4, Ue2AudioDevice.SoundId(4, 1, false), "door", new Vector(100, 0, 0), 1f, 200f, 1f, Ue2AudioDevice.FlagLoop, 0, 0, l, 0);
        Assert.Equal(200f, d.Sources[ch].Reference);
        clear = false;
        d.Update(l, null, 0.0);
        float m = (float)Math.Pow(0.85, 1);   // ZoneDist[2][1] = 1
        Assert.Equal(m, d.RadiusMultiplier(2, 1), 5);
        Assert.Equal(200f, d.Sources[ch].Reference, 3);     // glide starts at the old value
        d.Update(l, null, 0.5);
        Assert.Equal((200f * m * 0.35f - 200f) * 0.5f + 200f, d.Sources[ch].Reference, 2);
        d.Update(l, null, 1.0);
        Assert.Equal(200f * m * 0.35f, d.Sources[ch].Reference, 3);
        Assert.Equal(200f * m, d.Sources[ch].EffectiveRadius, 3);
    }

    [Fact]
    public void ZoneDist_follows_LoadMap()
    {
        // A chain 0-1-2-3-4: Connectivity includes the zone itself and its neighbours.
        var conn = new ulong[] { 0b00011, 0b00111, 0b01110, 0b11100, 0b11000 };
        var z = Ue2AudioDevice.ComputeZoneDist(conn);
        Assert.Equal(0, z[2, 2]);
        Assert.Equal(1, z[0, 1]);
        Assert.Equal(2, z[0, 2]);   // reach squares each step: 2 hops at p = 2
        Assert.Equal(3, z[0, 3]);   // 3..4 hops at p = 3
        Assert.Equal(3, z[0, 4]);
        Assert.Equal(255, z[0, 5]);
        Assert.Equal(1f, new Ue2AudioDevice().RadiusMultiplier(0, 4));   // no table → 1
    }

    [Fact]
    public void Hearing_flags_and_range_follow_the_Engine()
    {
        Assert.Equal(0, Ue2AudioDevice.HearFlags(true, true, true, true));      // Attenuate → 3D
        Assert.Equal(0x10, Ue2AudioDevice.HearFlags(false, true, true, false));
        Assert.Equal(0x10, Ue2AudioDevice.HearFlags(false, true, false, true));
        Assert.Equal(0, Ue2AudioDevice.HearFlags(false, true, false, false));
        Assert.Equal(0, Ue2AudioDevice.HearFlags(false, false, true, true));     // no actor
        var d = new Ue2AudioDevice();
        var l = At();
        Assert.True(d.CheckHearSound(l, new Vector(29999, 0, 0), 1, 300f, true, false, 0));
        Assert.False(d.CheckHearSound(l, new Vector(30001, 0, 0), 1, 300f, true, false, 0));
        Assert.True(d.CheckHearSound(l, new Vector(90000, 0, 0), 1, 300f, false, false, 0));   // not Attenuate'd
        Assert.True(d.CheckHearSound(l, new Vector(7999, 0, 0), 1, 0f, true, false, 0));       // radius 0 → 80
    }

    [Fact]
    public void Fade_in_and_stop_rules()
    {
        var d = new Ue2AudioDevice();
        var l = At();
        int ch = d.PlaySound(0, 0, "song", Vector.Zero, 1f, 100f, 1f, Ue2AudioDevice.FlagMusic | Ue2AudioDevice.FlagNo3D, 2f, 0, l, 0);
        Assert.Equal(0f, d.Sources[ch].SourceGain);
        d.Update(l, null, 0.0);
        d.Update(l, null, 0.5);
        d.Update(l, null, 1.0);
        Assert.Equal(0.5f, d.Sources[ch].Gain, 2);   // elapsed / fade time (a step of a whole second adds nothing)
        int fx = d.PlaySound(3, Ue2AudioDevice.SoundId(3, 1, false), "fx", Vector.Zero, 1f, 100f, 1f, 0, 0, 0, l, 1.0);
        Assert.Equal(1, d.StopSound(0, null));          // "stopsounds": everything but music
        Assert.True(d.Sources[ch].Active);
        Assert.False(d.Sources[fx].Active);
    }
}
