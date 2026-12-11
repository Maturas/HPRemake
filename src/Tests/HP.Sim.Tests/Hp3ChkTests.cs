using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.Engine;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit;
using Xunit.Abstractions;
using SoundGroup = HP.Game.HP3.Core.Object.SoundGroup;

namespace HP.Sim.Tests;

/// <summary>
/// H3.CHK (extra checks and refinements of HP3, docs/milestones/H3.CHK.md): presentation gaps the earlier tests did not
/// catch — the AnimNotify objects of Actor.AnimNotifys (AActor::SetAnimNotifys / AddNotifyObj: sounds on animations) and
/// the pitch of Actor.PlayFX's sounds.
/// </summary>
public class Hp3ChkTests
{
    readonly ITestOutputHelper _o;
    public Hp3ChkTests(ITestOutputHelper o) { _o = o; }

    static List<SimEvent> SoundsOf(World w, Actor source) =>
        w.Events.Where(e => e.Kind == SimEventKind.PlaySound && e.Source == source).ToList();

    /// <summary>
    /// The heroes' class defaults carry eight AnimNotify_KWSound objects (HGame.harry.AnimNotify_KWSound0–7: the climbing
    /// scrapes on climb96end and climb64). SetAnimNotifys puts them on Harry's animation at frame / (NumFrames − 1), and
    /// playing climb64 plays them (one random climbing sound per notify time) from Harry. Before H3.CHK Actor.AnimNotifys
    /// was not modelled: the sequence had no such notify and the climb was silent.
    /// </summary>
    [SkippableFact]
    public void Chk1_HeroClimbAnimationsCarryAndPlayTheirAnimNotifySounds()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Adv1Express", null);
        var hero = r.Hero;
        Assert.NotNull(hero);
        Assert.True(r.w.Anims.TryGetSequence(hero.Mesh, "climb64", out var seq), "Harry's mesh should have climb64");
        var objs = seq.Notifys.Where(n => n.Obj is AnimNotify_KWSound).ToList();
        _o.WriteLine($"climb64 {seq.NumFrames} frames: " + string.Join(", ", objs.Select(n => $"{n.Time:0.0000} {((AnimNotify_KWSound)n.Obj).RandSounds.Count} sounds")));
        Assert.Equal(new[] { 5f / (seq.NumFrames - 1), 15f / (seq.NumFrames - 1) }, objs.Select(n => n.Time).Distinct().OrderBy(t => t).ToArray());
        Assert.All(objs, n => Assert.Contains(((AnimNotify_KWSound)n.Obj).RandSounds, g => g.Sound.Path.Contains("ron_climb")));
        Assert.True(r.w.Anims.TryGetSequence(hero.Mesh, "climb96end", out var seq96));
        Assert.Equal(5, seq96.Notifys.Count(n => n.Obj is AnimNotify_KWSound));

        // Play it: the two notify times are passed, each plays one of its climbing sounds from Harry.
        var heard = new List<string>();
        hero.PlayAnim("climb64", 1f, 0f);
        for (int i = 0; i < 60 * 3 && hero.AnimSequence == "climb64" && !hero.bAnimFinished; i++)
        {
            r.Step(null);
            heard.AddRange(SoundsOf(r.w, hero).Select(e => e.Asset).Where(a => a.Contains("climb")));
        }
        _o.WriteLine("heard: " + string.Join(", ", heard));
        Assert.Equal(2, heard.Count);
    }

    /// <summary>
    /// A placed actor's own AnimNotifys (map subobjects): HP3_Adv1Express's luggage props shake with
    /// expresscar_luggage01–03 (AnimNotify_KWSound0–4 on Luggage1Shake/Luggage2Shake/Luggage3Shake) — the objects are on
    /// those sequences of the props' mesh.
    /// </summary>
    [SkippableFact]
    public void Chk2_PlacedPropsAnimNotifyObjectsAreOnTheirSequences()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out _);
        var found = new List<string>();
        foreach (var a in w.Actors)
        {
            if (a == null || a.Mesh.IsNone) continue;
            foreach (var s in new[] { "Luggage1Shake", "Luggage2Shake", "Luggage3Shake" })
                if (w.Anims.TryGetSequence(a.Mesh, s, out var seq) && seq.Notifys != null)
                    foreach (var n in seq.Notifys)
                        if (n.Obj is AnimNotify_KWSound k)
                            found.AddRange(k.RandSounds.Select(g => $"{s}:{g.Sound.Path}"));
        }
        found = found.Distinct().OrderBy(x => x).ToList();
        _o.WriteLine(string.Join("\n", found));
        Assert.Contains("Luggage1Shake:SoundEffects.Objects.expresscar_luggage01", found);
        Assert.Contains("Luggage2Shake:SoundEffects.Objects.expresscar_luggage02", found);
        Assert.Contains("Luggage3Shake:SoundEffects.Objects.expresscar_luggage03", found);
    }

    /// <summary>
    /// The flying books (HGame.FlyingBook extends Poxie; the Express and the library fights) and the imps had no sounds:
    /// Poxie's/FlyingBook's Play*Sound were empty ("presentation") and Imp.PlayOuchSound/PlayDieSound unported. Now the
    /// book plays magic_book_appear on start-up, sparkleball_launch on its attack, the magic_book_flap loop once active and,
    /// when Depulso hits it, magic_book_death with the FlyingBookExplode burst and a bean pop; a destroyed imp plays its
    /// die sounds and an ouch.
    /// </summary>
    [SkippableFact]
    public void Chk4_FlyingBookAndImpSounds()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv3Library", out var host);
        host.Step(host.Tick, null);
        var book = w.Actors.OfType<HP.Game.HP3.HGame.FlyingBook>().First(b => !b.bDeleteMe);
        w.Events.Clear();
        book.PlayStartupSound();
        book.PlayAttackSound();
        var s = SoundsOf(w, book).Select(e => e.Asset).ToList();
        _o.WriteLine("book: " + string.Join(", ", s));
        Assert.Contains("SoundEffects.Creatures.magic_book_appear", s);
        Assert.Contains(s, a => a.StartsWith("SoundEffects.Magic.sparkleball_launch0"));
        book.StartAmbientSound();
        Assert.Equal("SoundEffects.Creatures.magic_book_flap", book.AmbientSound.Path);

        w.Events.Clear();
        int bursts = w.Actors.Count(a => a is HP.Game.HP3.HGame.FlyingBookExplode);
        book.Global_OnHandleSpell(null, book.Location, null);
        s = SoundsOf(w, book).Select(e => e.Asset).ToList();
        _o.WriteLine("book hit: " + string.Join(", ", s));
        Assert.Contains(s, a => a.StartsWith("SoundEffects.Creatures.magic_book_death0"));
        Assert.True(book.bDeleteMe);
        Assert.Equal(bursts + 1, w.Actors.Count(a => a is HP.Game.HP3.HGame.FlyingBookExplode && !a.bDeleteMe));

        var imp = w.Actors.OfType<HP.Game.HP3.HGame.Imp>().First(i => !i.bDeleteMe);
        w.Events.Clear();
        imp.Destroy();
        s = SoundsOf(w, imp).Select(e => e.Asset).ToList();
        _o.WriteLine("imp: " + string.Join(", ", s));
        Assert.True(s.Count >= 2, "an imp's death plays its die sounds and an ouch");
    }

    /// <summary>
    /// HPPawn.PlaySpellHit (PlayFX(SpellHitAnim, SpellHitSounds)) was empty: a salamander or fire crab hit by its spell
    /// made no explosion sound. Now the salamander plays one of its SpellHitSounds.
    /// </summary>
    [SkippableFact]
    public void Chk5_SpellHitPlaysTheSpellHitSounds()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch3Glacius", out var host);
        host.Step(host.Tick, null);
        var sal = w.Actors.OfType<HP.Game.HP3.HGame.Salamander>().First(s => !s.bDeleteMe);
        w.Events.Clear();
        sal.PlaySpellHit();
        var s = SoundsOf(w, sal).Select(e => e.Asset).ToList();
        _o.WriteLine(string.Join(", ", s));
        Assert.Single(s);
        Assert.Contains(sal.SpellHitSounds, g => g.Sound.Path == s[0]);
    }

    /// <summary>
    /// KWACTION_MoveTo / RunTo / WalkTo turn the pawn's movement animation on (bPhysicsAnimUpdate = true at init and every
    /// tick). The port left it off, so a cut-scene pawn whose class turns it off slid to its goal in a frozen pose — the
    /// black dog running after Pettigrew in HP3_WhompingWillow (player run: "BlackDog run@0.43" still for 11.6 s while it
    /// moved 5 482 UU). Here: every cut-scene pawn moving under a MoveTo/RunTo/WalkTo has the movement update on and its
    /// drawn pose never stands still for a second while it moves.
    /// </summary>
    [SkippableFact]
    public void Chk6_CutSceneRunToAnimatesTheRunner()
    {
        var w = Hp3CutSceneTests.Load("HP3_WhompingWillow", out var host);
        var last = new Dictionary<Pawn, (Name seq, float frame, int since, Vector at)>();
        var stills = new List<string>();
        var movers = new HashSet<string>();
        for (int t = 0; t < 60 * 120; t++)
        {
            host.Step(host.Tick, null);
            foreach (var p in w.Actors.OfType<Pawn>())
            {
                if (p.bDeleteMe || !(p.Controller is KWCutControllerII c) || !(c.CurrentAction is KWACTION_MoveTo) || p.Velocity.Size2D() < 50f) { last.Remove(p); continue; }
                movers.Add(p.ObjectName.Text);
                Assert.True(p.bPhysicsAnimUpdate, $"{p.ObjectName} runs with its movement animation off");
                p.Ue2DrawnBasePose(out var seq, out var frame);
                if (last.TryGetValue(p, out var l) && l.seq == seq && l.frame == frame)
                {
                    if (t - l.since >= 60 && (p.Location - l.at).Size() > 100f) { stills.Add($"{p.ObjectName} {seq}@{frame:0.00} t{t}"); last.Remove(p); }
                }
                else last[p] = (seq, frame, t, p.Location);
            }
        }
        _o.WriteLine("moved by a MoveTo: " + string.Join(", ", movers));
        foreach (var s in stills) _o.WriteLine("STILL " + s);
        Assert.Contains("BlackDog0", movers);
        Assert.Empty(stills);
    }

    /// <summary>
    /// The cut-scene command FadeActor (KWACTION_FadeActor) was unported and FadeActorDelegate's colour not modelled, so
    /// "FadeActor Actor=HPDecorationScabbers time=0" (8180BuckExecuted_02Temp) and the fades of 1080PortShort, 7010QuidDem
    /// and 9120DemEncBExit left their actors as they were. Now the command's arguments are parsed, the delegate eases the
    /// skin colour's alpha (Opacity = A / 255) to the end colour over the time and finishes.
    /// </summary>
    [SkippableFact]
    public void Chk7_FadeActorFadesTheTaggedActor()
    {
        var w = Hp3CutSceneTests.Load("HP3_BuckyExecuted", out var host);
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        var ctrl = w.Actors.OfType<KWCutController>().First(c => !c.bDeleteMe);
        var scabbers = w.Actors.First(a => a.Tag == "HPDecorationScabbers");
        Assert.Equal(1f, scabbers.Opacity);
        var act = new KWACTION_FadeActor();
        act.SerializeFrom("Actor=HPDecorationScabbers time=1 Linear");
        Assert.Equal(1f, act.FadeTime);
        Assert.Equal((byte)0, act.A);
        Assert.Equal("HPDecorationScabbers", act.ActorTag.Text);
        act.InitActionFor(ctrl);
        _o.WriteLine($"action's actor {act.ActorToFade?.ObjectName}");
        foreach (var f in w.Actors.OfType<FadeActorDelegate>())
            _o.WriteLine($"fader {f.ObjectName} del {f.bDeleteMe} state {f.GetStateName()} target {f.ActorToFade?.ObjectName} time {f.FadeTime} end {f.FadeEnd.A} start {f.FadeStart.A}");
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        _o.WriteLine($"after 0.5 s: {scabbers.Opacity:0.000}");
        Assert.InRange(scabbers.Opacity, 0.35f, 0.65f);
        for (int i = 0; i < 40; i++) host.Step(host.Tick, null);
        Assert.Equal(0f, scabbers.Opacity);
        Assert.DoesNotContain(w.Actors, a => a is FadeActorDelegate && !a.bDeleteMe);
        Assert.False(scabbers.bDeleteMe);   // bDestroy defaults to false
    }

    /// <summary>
    /// Actor.PlayFX's sound: the group's pitch (≤ 0 → TransientSoundPitch, 1.0 on UE2) × RandRange(0.8, 1.2) is passed
    /// as is (UE2's pitch is a float, 1 = normal). Before H3.CHK the port divided it by 64 (HP1's byte rule) and the device
    /// clamped it to 0.5: every creature PlayFX sound (salamanders, imps …) and now every AnimNotify_KWSound played an
    /// octave low.
    /// </summary>
    [SkippableFact]
    public void Chk3_PlayFXSoundsKeepTheirPitch()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        host.Step(host.Tick, null);
        var pawn = w.Actors.OfType<KWPawn>().First(p => p.Controller != null);
        var groups = new List<SoundGroup> { new SoundGroup { Sound = new ObjRef("SoundEffects.Creatures.salamander_hiss01") } };
        var pitches = new List<float>();
        w.Events.Clear();
        for (int i = 0; i < 20; i++) pawn.PlayFX(default, groups);
        pitches.AddRange(SoundsOf(w, pawn).Select(e => e.B));
        _o.WriteLine(string.Join(" ", pitches.Select(p => p.ToString("0.000"))));
        Assert.Equal(20, pitches.Count);
        Assert.All(pitches, p => Assert.InRange(p, 0.8f, 1.2f));
    }
}
