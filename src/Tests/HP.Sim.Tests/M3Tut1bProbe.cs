using System.Text;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Manual probe (HP_PROBE=1, HP_PROBE_OUT=dir): dumps a Lev_Tut1b replay tick by tick.</summary>
public class M3Tut1bProbe
{
    readonly ITestOutputHelper _o;
    public M3Tut1bProbe(ITestOutputHelper o) { _o = o; }

    /// <summary>Tut1McGonagall4 in the first ticks of Lev_Tut1.</summary>
    [SkippableFact]
    public void McGonagall()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = HarryReplay.LoadTut1(out var h, out _);
        var m = w.FindActor("Tut1McGonagall4");
        var sb = new StringBuilder();
        var reg = w.Model.PointRegion(w.Level, m.Location);
        sb.AppendLine($"load {m.Location} zone={m.Region.ZoneNumber} pointzone={reg.ZoneNumber} {m.GetStateName()} {m.Physics}");
        for (int k = 1; k <= 25 && !m.bDeleteMe; k++)
        {
            w.SetInput(0, InputFrame.Empty); w.Tick(1f / 60f);
            sb.AppendLine($"{k} {m.Location} zone={m.Region.ZoneNumber} {m.GetStateName()} {m.Physics} del={m.bDeleteMe}");
        }
        var dir = Environment.GetEnvironmentVariable("HP_PROBE_OUT") ?? Path.GetTempPath();
        File.WriteAllText(Path.Combine(dir, "mcg.txt"), sb.ToString());
    }

    /// <summary>class replay: music events around the teleport and the boost.</summary>
    [SkippableFact]
    public void ClassMusic()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var p = new M3Player("class");
        var sb = new StringBuilder();
        while (p.Step() && p.Tick < 3910)
        {
            if (p.Tick >= 3459 && p.Tick <= 3462) sb.AppendLine($"{p.Tick} harry song={p.Harry.Song} sect={p.Harry.SongSection} pmv={p.Harry.PercentMusicVolume}");
            if (p.Tick < 3535) { foreach (var e in p.World.Events) if (e.Kind == SimEventKind.PlayMusic || e.Kind == SimEventKind.MusicVolume) sb.AppendLine($"{p.Tick} {e.Kind} {e.Source?.ObjectName} {e.Asset} A={e.A}"); continue; }
            foreach (var e in p.World.Events)
                if (e.Kind == SimEventKind.PlayMusic || e.Kind == SimEventKind.MusicVolume)
                    sb.AppendLine($"{p.Tick} {e.Kind} {e.Source?.ObjectName} {e.Asset} A={e.A}");
            if (p.Tick == 3541 || p.Tick % 50 == 0 || p.Tick == 3536 || p.Tick == 3539 || p.Tick == 3540)
            {
                sb.AppendLine($"{p.Tick} harry {p.Harry.Location} song={p.Harry.Song} pmv={p.Harry.PercentMusicVolume} cur={p.Harry.currentMusicEvent}");
                foreach (var me in p.World.AllActors<MusicEvent>()) if (me.P != null) sb.AppendLine($"   {me.ObjectName} {me.GetStateName()} P={me.P} boost={me.bDoBoost}");
            }
        }
        var dir = Environment.GetEnvironmentVariable("HP_PROBE_OUT") ?? Path.GetTempPath();
        File.WriteAllText(Path.Combine(dir, "class_music.txt"), sb.ToString());
    }

    /// <summary>Runs one Lev_Tut1 cut scene after the intro (as StoryTests.EveryLevTut1CutSceneRunsToTheEnd) with a log.</summary>
    [SkippableFact]
    public void CutScene()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var name = Environment.GetEnvironmentVariable("HP_PROBE_CUT") ?? "CutScene51";
        var w = HarryReplay.LoadTut1(out var h, out var cam);
        var intro = (HP.Game.HP1.HPBase.CutScene)w.FindActor("CutScene4");
        void Step() { w.SetInput(0, InputFrame.Empty); w.Tick(1f / 60f); }
        for (int t = 0; t < 3470 || (intro.bPlaying && t < 9000); t++) Step();
        for (int t = 0; t < 60; t++) Step();
        var cs = (HP.Game.HP1.HPBase.CutScene)w.FindActor(name);
        var sb = new StringBuilder();
        if (cs.bTouchStarts)
        {
            float d = cs.CollisionRadius + h.CollisionRadius + 5f;
            foreach (var off in new[] { new Vector(d, 0f, 0f), new Vector(-d, 0f, 0f), new Vector(0f, d, 0f), new Vector(0f, -d, 0f) })
            {
                if (w.Model.PointRegion(w.Level, cs.Location + off).ZoneNumber == 0) continue;
                w.FarMoveActor(h, cs.Location + off, false, true);
                h.MoveSmooth(-off);
                break;
            }
        }
        for (int t = 0; t < 3 && !cs.bPlaying; t++) Step();
        sb.AppendLine($"before: {h.Location} zone={h.Region.ZoneNumber} {h.Region.Zone} phys={h.Physics} del={h.bDeleteMe}");
        if (!cs.bPlaying) { var spot = cs.Location;
                if (w.Model.PointRegion(w.Level, spot).ZoneNumber == 0)
                    foreach (var off in new[] { new Vector(150f, 0f, 0f), new Vector(-150f, 0f, 0f), new Vector(0f, 150f, 0f), new Vector(0f, -150f, 0f) })
                        if (w.Model.PointRegion(w.Level, cs.Location + off).ZoneNumber != 0) { spot = cs.Location + off; break; }
                if (w.Model.PointRegion(w.Level, spot).ZoneNumber != 0) w.FarMoveActor(h, spot, false, true); sb.AppendLine($"moved: {h.Location} zone={h.Region.ZoneNumber}"); cs.StartPlaying(); sb.AppendLine($"started: {h.Location} zone={h.Region.ZoneNumber} {h.GetStateName()} phys={h.Physics}"); }
        string last = "";
        {
            var q = new Vector(-702.72656f, -1840.424f, -66f);
            var r0 = HP.Sim.Collision.CheckResult.NoHit;
            bool free0 = w.Model.PointCheck(ref r0, null, q, Vector.Zero, 0);
            var r1 = HP.Sim.Collision.CheckResult.NoHit;
            bool free1 = w.Model.PointCheck(ref r1, null, q, h.GetCylinderExtent(), 0);
            var reg = w.Model.PointRegion(w.Level, q);
            var down = h.Trace(out var hl, out _, q - new Vector(0, 0, 400), q, false);
            sb.AppendLine($"spot {q}: point free={free0} harry-box free={free1} zone={reg.ZoneNumber} leaf={reg.iLeaf} numzones={w.Model.NumZones} floor={down} at {hl}");
        }
        for (int k = 0; k < 1500 && cs.bPlaying; k++)
        {
            Step();
            string s = $"{h.GetStateName()} {h.Physics} zone={h.Region.ZoneNumber}";
            if (s != last || k % 60 == 0) { sb.AppendLine($"{k} {s} L={h.Location} V={h.Velocity} dest={h.Destination}"); last = s; }
            for (int i = 0; i < 7; i++) if (cs.Cast[i].bWaiting && k % 300 == 0) { var ca = cs.Cast[i].actorName; sb.AppendLine($"   cast{i} {cs.Cast[i].actorName} waits {cs.Cast[i].strWaitingFor} line {cs.Cast[i].nCurAction} actor {ca?.GetType().Name} {ca?.GetStateName()} {ca?.Location} del={ca?.bDeleteMe} zone={ca?.Region.ZoneNumber}"); }
        }
        for (int i = 0; i < 7; i++) { var ca = cs.Cast[i].actorName; sb.AppendLine($"end cast{i} {ca} fin={cs.Cast[i].bFinished} wait={cs.Cast[i].bWaiting} '{cs.Cast[i].strWaitingFor}' line {cs.Cast[i].nCurAction} {ca?.GetStateName()} {ca?.Location} del={ca?.bDeleteMe} zone={ca?.Region.ZoneNumber}"); }
        for (int i = 0; i < 40; i++) { var l = cs.Cast1Script[i]; if (!string.IsNullOrEmpty(l)) sb.AppendLine($"  c1[{i}] {l}"); }
        var dir = Environment.GetEnvironmentVariable("HP_PROBE_OUT") ?? Path.GetTempPath();
        File.WriteAllText(Path.Combine(dir, "cut_" + name + ".txt"), sb.ToString());
    }

    /// <summary>Lists a package's imports whose path contains HP_PROBE_PAT (compiled object paths of sound literals).</summary>
    [SkippableFact]
    public void Imports()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var pkgName = Environment.GetEnvironmentVariable("HP_PROBE_PKG") ?? "HProps";
        var pat = Environment.GetEnvironmentVariable("HP_PROBE_PAT") ?? "wizardcard";
        var pkg = Unreal.Formats.Tests.TestData.RequireHP1().Packages.Get(pkgName);
        var sb = new StringBuilder();
        for (int i = 0; i < pkg.Imports.Count; i++)
        {
            var path = pkg.ObjectPath(-(i + 1));
            if (path.IndexOf(pat, StringComparison.OrdinalIgnoreCase) >= 0) sb.AppendLine($"{pkg.ClassNameOf(-(i + 1))} {path}");
        }
        var dir = Environment.GetEnvironmentVariable("HP_PROBE_OUT") ?? Path.GetTempPath();
        File.WriteAllText(Path.Combine(dir, "imports_" + pkgName + ".txt"), sb.ToString());
    }

    [SkippableTheory]
    [InlineData("tut1b_barrel", "flipbarrel1")]
    [InlineData("tut1b_vase", "FlipendoVaseMing3")]
    [InlineData("knight", "Knight0")]
    public void Dump(string name, string prop)
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        Skip.IfNot(M3Events.Exists(name), "not recorded");
        HP.Game.HP1.Unported.Reset();
        var p = new M3Player(name);
        var sb = new StringBuilder();
        var known = new HashSet<Actor>(p.World.Actors);
        string lastH = "", lastP = "";
        while (p.Step())
        {
            int k = p.Tick;
            foreach (var a in p.World.Actors) if (known.Add(a)) sb.AppendLine($"{k} spawn {a.ObjectName} {a.GetType().Name} {a.Location}");
            foreach (var a in known.ToList()) if (a.bDeleteMe || !p.World.Actors.Contains(a)) { known.Remove(a); sb.AppendLine($"{k} destroy {a.ObjectName}"); }
            foreach (var e in p.World.Events)
                if (e.Kind == SimEventKind.PlaySound || e.Kind == SimEventKind.StopSound || e.Kind == SimEventKind.Custom)
                    sb.AppendLine($"{k} {e.Kind} {e.Source?.ObjectName} {e.Asset} slot={e.Slot} vol={e.A} rad={e.C}");
            var h = p.Harry;
            string hs = $"{h.GetStateName()} {h.Physics}";
            if (hs != lastH) { sb.AppendLine($"{k} harry {hs} {h.Location} yaw={h.Rotation.Yaw}"); lastH = hs; }
            if (h.IsInState("playeraiming") || (k >= 760 && k <= 770) || (k >= 1195 && k <= 1200))
                sb.AppendLine($"{k} harryview R={h.Rotation} VR={h.ViewRotation} eye={h.EyeHeight} bob={h.WalkBob} V={h.Velocity} anim={h.AnimSequence}");
            var pr = p.World.FindActor(prop);
            if (pr != null)
            {
                string ps = $"{pr.GetStateName()} {pr.Physics} {pr.AnimSequence}";
                if (ps != lastP || (k % 20 == 0)) { sb.AppendLine($"{k} prop {ps} {pr.Location} V={pr.Velocity} R={pr.Rotation}"); lastP = ps; }
            }
            var sp = p.World.FindActor("spellFlip0");
            if (sp != null && !sp.bDeleteMe && name == "tut1b_vase" && k == 1240)
                foreach (var a in p.World.Actors)
                    if (a != sp && a.bCollideActors && (a.Location - sp.Location).Size() < 150f)
                        sb.AppendLine($"   near {a.ObjectName} {a.GetType().Name} {a.Location} R={a.CollisionRadius} H={a.CollisionHeight} W={a.CollisionWidth} ct={a.CollideType} proj={a.bProjTarget} bA={a.bBlockActors} bP={a.bBlockPlayers} brush={a.Brush} rot={a.Rotation}");
            if (sp != null && !sp.bDeleteMe) sb.AppendLine($"{k} spell {sp.Location} V={sp.Velocity} R={sp.CollisionRadius} H={sp.CollisionHeight} tgt={(sp as HP.Game.HP1.HPBase.baseSpell)?.Target}");
            if (k >= 1240 && k < 1440 && name == "tut1b_vase")
            {
                var b = p.World.FindActor("GreenJellyBean0");
                if (b != null) sb.AppendLine($"{k} bean {b.GetStateName()} {b.Physics} {b.Location} V={b.Velocity}");
            }
        }
        sb.AppendLine("numBeans=" + p.Harry.numBeans);
        foreach (var kv in HP.Game.HP1.Unported.Calls()) sb.AppendLine($"unported {kv.Key} x{kv.Value}");
        var dir = Environment.GetEnvironmentVariable("HP_PROBE_OUT") ?? Path.GetTempPath();
        File.WriteAllText(Path.Combine(dir, name + "_sim.txt"), sb.ToString());
        _o.WriteLine(sb.ToString().Length.ToString());
    }
}
