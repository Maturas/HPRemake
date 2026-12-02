using HP.Game.HP3;
using HP.Game.HP3.Automation;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H3.10 manual probes (HP_PROBE=1): the 0030 climb tutorial's falling luggage (FallBox1) and the actors it
/// moves, logged per tick -> work\hp3fix3\fallbox.txt.</summary>
public class Hp3Fix3Diag
{
    readonly ITestOutputHelper _o;
    public Hp3Fix3Diag(ITestOutputHelper o) { _o = o; }

    static string Describe(Actor a) =>
        $"{a.GetType().Name} {a.ObjectName} tag={a.Tag} ev={a.Event} loc={a.Location} rot={a.Rotation} phys={a.Physics} dt={a.DrawType} mesh={a.Mesh.Path} sm={a.StaticMesh.Path} hid={a.bHidden} state={a.GetStateName()} anim={a.AnimSequence}@{a.AnimFrame:0.00} base={a.Base?.ObjectName} bone={a.AttachmentBone}";

    [SkippableFact]
    public void WandBaseProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var run = new Hp3ExpressRunThrough(w);
        var sb = new System.Text.StringBuilder();
        string last = null;
        int t = 0;
        Actor lastBase = null; Vector lastHarry = default;
        while (run.Next() is DeviceInput inp && t < 60 * 200)
        {
            host.Step(host.Tick, new[] { inp });
            t++;
            {
                var hp = (HP.Game.HP3.HGame.HPCharacter)w.Level.PlayerHeroActor;
                var b = hp.Wand?.ThirdPersonActor?.Base;
                if (lastBase != null && b == null)
                    sb.AppendLine($"BASE LOST t{t} cut {KWCutScene.Playing(w)?.ScriptFileName} beat {run.Beat} harry {hp.Location} (was {lastHarry}) state {hp.GetStateName()} ctrl {hp.Controller?.GetType().Name} phys {hp.Physics} harry base {hp.Base?.ObjectName}");
                lastBase = b; lastHarry = hp.Location;
            }
            foreach (var h in w.AllActors<HP.Game.HP3.HGame.HPCharacter>())
            {
                var att = h.Wand?.ThirdPersonActor;
                string s = $"{h.ObjectName}#{h.ActorId} wand {h.Wand?.ObjectName} att {att?.ObjectName}#{att?.ActorId} base {att?.Base?.ObjectName} bone {att?.AttachmentBone} hid {att?.bHidden} phys {att?.Physics} loc {att?.Location} harry {h.Location}";
                if (t % 600 == 0 || (h.bIsPlayer && last != null && !s.Contains("base " + h.ObjectName) && last.Contains("base " + h.ObjectName)))
                    sb.AppendLine($"t{t} cut {KWCutScene.Playing(w)?.ScriptFileName} beat {run.Beat}: {s}");
                if (h == w.Level.PlayerHeroActor) last = s;
            }
        }
        var dir = TestData.Work("hp3fix3");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "wandbase.txt"), sb.ToString());
    }

    [SkippableFact]
    public void FallBoxProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var sb = new System.Text.StringBuilder();
        var box = w.AllActors<Actor>("FallBox1").ToList();
        foreach (var b in box)
        {
            sb.AppendLine("FallBox1: " + Describe(b));
            var fresh = (Actor)Activator.CreateInstance(b.GetType());
            foreach (var f in b.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                object v1 = f.GetValue(b), v0 = f.GetValue(fresh);
                if (!Equals(v1, v0) && !(v1 is System.Collections.ICollection)) sb.AppendLine($"  {f.Name} = {v1}");
            }
        }
        foreach (var a in w.Actors)
            if (a != null && box.Count > 0 && (a.Location - box[0].Location).Size() < 400f && a.DrawType != 0 && !(a is Brush))
                sb.AppendLine("near: " + Describe(a));
        var run = new Hp3ExpressRunThrough(w);
        var snap = new Dictionary<Actor, (Vector L, Rotator R, string A)>();
        foreach (var a in w.Actors) if (a != null) snap[a] = (a.Location, a.Rotation, a.AnimSequence.Text);
        int ticks = 0;
        bool seenClimb = false;
        while (run.Next() is DeviceInput inp && ticks < 60 * 400)
        {
            host.Step(host.Tick, new[] { inp });
            ticks++;
            var cut = KWCutScene.Playing(w)?.ScriptFileName;
            if (cut != null && cut.Contains("CLIMBTUT", StringComparison.OrdinalIgnoreCase)) seenClimb = true;
            if (seenClimb && ticks % 10 == 0) foreach (var b in box) sb.AppendLine($"t{ticks} box {Describe(b)} ctrl={(b as Pawn)?.Controller?.GetType().Name}");
            if (!seenClimb) { foreach (var a in w.Actors) if (a != null) snap[a] = (a.Location, a.Rotation, a.AnimSequence.Text); continue; }
            foreach (var a in w.Actors)
            {
                if (a == null || a is Controller || a is Pawn { bIsPlayer: true }) continue;
                if (!snap.TryGetValue(a, out var s)) { sb.AppendLine($"t{ticks} new {Describe(a)}"); snap[a] = (a.Location, a.Rotation, a.AnimSequence.Text); continue; }
                if ((a.Location - s.L).Size() > 0.5f || a.Rotation != s.R || a.AnimSequence.Text != s.A)
                {
                    if (a.DrawType != 0 && a.GetType().Name is not ("HPCam" or "BaseCamTarget" or "Harry" or "Ron" or "Hermione" or "Scabbers" or "FlyToDelegate"))
                        sb.AppendLine($"t{ticks} cut {cut} moved {Describe(a)}");
                    snap[a] = (a.Location, a.Rotation, a.AnimSequence.Text);
                }
            }
            if (cut != null && cut.Contains("JMPCLIMB", StringComparison.OrdinalIgnoreCase)) break;
        }
        var dir = TestData.Work("hp3fix3");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "fallbox.txt"), sb.ToString());
        _o.WriteLine(sb.Length > 20000 ? sb.ToString(0, 20000) : sb.ToString());
    }
}

