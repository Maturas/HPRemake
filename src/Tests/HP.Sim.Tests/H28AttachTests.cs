using System.Globalization;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.8 step 0: actors attached to a bone (Engine.Actor.AttachToOwner → PHYS_Trailer with AnimBone, HP2's
/// AActor::physTrailer follows USkeletalMesh::GetBoneCoords each tick; HP.Sim physTrailerKwV79). Goldens h2_7.
/// </summary>
public class H28AttachTests
{
    readonly ITestOutputHelper _o;
    public H28AttachTests(ITestOutputHelper o) { _o = o; }

    /// <summary>Rows of a golden trace (frame, actor, class, location, rotation, physics, anim, frame) for some actors.</summary>
    internal sealed record Row(int f, string actor, string cls, Vector loc, Rotator rot, string phys, string anim, float frame, string owner);

    internal static List<Row> Trace(string sub, string name, Func<string, bool> actor, int from, int to)
    {
        var path = Path.Combine(TestData.Work("ref"), "hp2", "traces", sub, name + ".csv");
        Skip.IfNot(File.Exists(path), "golden not present");
        var r = new List<Row>();
        using var rd = new StreamReader(path);
        var head = Split(rd.ReadLine());
        int I(string c) => head.IndexOf(c);
        int iA = I("actor"), iC = I("@Class"), iX = I("Location.X"), iP = I("Rotation.Pitch"), iPh = I("Physics"), iS = I("AnimSequence"), iF = I("AnimFrame"), iO = I("Owner");
        string line;
        while ((line = rd.ReadLine()) != null)
        {
            int c = line.IndexOf(',');
            int f = int.Parse(line.AsSpan(0, c));
            if (f < from) continue;
            if (f > to) break;
            var p = Split(line);
            if (!actor(p[iA])) continue;
            float F(int i) => float.Parse(p[i], CultureInfo.InvariantCulture);
            r.Add(new Row(f, p[iA], p[iC], new Vector(F(iX), F(iX + 1), F(iX + 2)), new Rotator((int)F(iP), (int)F(iP + 1), (int)F(iP + 2)),
                p[iPh], p[iS], F(iF), iO >= 0 ? p[iO] : ""));
        }
        return r;
    }

    static List<string> Split(string line)
    {
        var r = new List<string>();
        var sb = new System.Text.StringBuilder();
        bool q = false;
        foreach (char ch in line)
        {
            if (ch == '"') { q = !q; continue; }
            if (ch == ',' && !q) { r.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(ch);
        }
        r.Add(sb.ToString());
        return r;
    }

    /// <summary>The offset of <paramref name="p"/> from <paramref name="o"/> in the owner's yaw frame.</summary>
    static Vector Local(Vector p, Vector o, int yaw)
    {
        var d = p - o;
        double a = -yaw * Math.PI / 32768.0;
        return new Vector((float)(d.X * Math.Cos(a) - d.Y * Math.Sin(a)), (float)(d.X * Math.Sin(a) + d.Y * Math.Cos(a)), d.Z);
    }

    /// <summary>
    /// Golden ch3_bowtruckle: Bowtruckle0's twig rides 'bip01 R Hand' from the throw's start (3502, the Attack anim) to the
    /// release 0.5 s in (3531): the twig's offset from the Bowtruckle (in its yaw frame) per Attack frame, and the twig's
    /// rotation relative to the Bowtruckle's yaw, compared with ours at the same anim frame.
    /// </summary>
    [SkippableFact]
    public void BowtruckleTwigRidesTheHand()
    {
        var gold = Trace("h2_7", "ch3_bowtruckle", a => a == "Bowtruckle0" || a == "BowTruckleTwig0", 3500, 3540);
        var goldPairs = new List<(float frame, Vector local, Rotator rot)>();
        foreach (var t in gold.Where(x => x.actor == "BowTruckleTwig0" && x.phys == "PHYS_Trailer"))
        {
            var b = gold.First(x => x.f == t.f && x.actor == "Bowtruckle0");
            goldPairs.Add((b.frame, Local(t.loc, b.loc, b.rot.Yaw), new Rotator(t.rot.Pitch, t.rot.Yaw - b.rot.Yaw, t.rot.Roll)));
        }
        var sc = LauncherScript.Load("ch3_bowtruckle");
        var ours = new List<(float frame, Vector local, Rotator rot)>();
        BowTruckleTwig twig = null;
        H24TransitionTests.Leg("Ch3Diffindo", H27DiffindoTests.Ch3Travel, 40, 3700, null, null, (run, f) =>
        {
            var b = run.World.AllActors<Bowtruckle>().First(x => x.ObjectName.ToString() == "Bowtruckle0");
            if (twig == null && f > 3400) twig = run.World.AllActors<BowTruckleTwig>().FirstOrDefault(x => x.Owner == b);
            if (twig != null && !twig.bDeleteMe && twig.Physics == EPhysics.PHYS_Trailer && twig.Owner == b)
                ours.Add((b.AnimFrame, Local(twig.Location, b.Location, b.Rotation.Yaw), new Rotator(twig.Rotation.Pitch, twig.Rotation.Yaw - b.Rotation.Yaw, twig.Rotation.Roll)));
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        Assert.NotEmpty(ours);
        int n = 0; float worst = 0f, release = 0f; int worstRot = 0;
        foreach (var g in goldPairs)
        {
            var m = ours.Where(x => Math.Abs(x.frame - g.frame) < 0.002f).ToList();
            if (m.Count == 0) { _o.WriteLine($"frame {g.frame:0.0000}: gold {g.local} (no ours)"); continue; }
            var a = m[0];
            float d = VSize(a.local - g.local);
            worst = Math.Max(worst, d);
            if (g.frame > 0.2f) release = Math.Max(release, d);
            if (g.frame > 0.2f || g.frame < 0.001f)
                worstRot = Math.Max(worstRot, Math.Max(Math.Abs(a.rot.Pitch - g.rot.Pitch), Math.Max(Math.Abs(Wrap(a.rot.Yaw - g.rot.Yaw)), Math.Abs(Wrap(a.rot.Roll - g.rot.Roll)))));
            n++;
            _o.WriteLine($"frame {g.frame:0.0000}: gold {g.local} rot {g.rot} | ours {a.local} rot {a.rot} | d {d:0.000}");
        }
        _o.WriteLine($"matched {n}/{goldPairs.Count}, worst {worst:0.000} uu, release {release:0.000} uu, worst rotation {worstRot}");
        Assert.True(n >= goldPairs.Count - 2);
        // The hold's middle lags in the original: the skeletal crossfade from the Idle pose into Attack (KW tween blending,
        // not modelled: IBoneCoordsData samples the target sequence only). The pose agrees at the start and from 0.17 on.
        Assert.True(worst < 7f, $"worst {worst}");
        Assert.True(release < 0.2f, $"release {release}");
        Assert.True(worstRot < 1200, $"rotation {worstRot}");
    }

    /// <summary>
    /// Golden ch3_tentacula (Tentacula1, two limbs; Harry teleported 100 uu east of the bulb at 3500, back at 3720): the
    /// ownerless limbs attack at once (statePatrol 3500, the Attack anim), the bulb attaches its limbs to Attach_00/04
    /// (AnimBone 31/35), their spell boxes to Bone_Tent04 (4) and head boxes to Head (15) in its patrol (3505), turns
    /// limb 0 to Harry; the head box riding limb 0's Head bone touches Harry (20 × 1.2 = 24 a hit); the limbs come off
    /// when Harry leaves AttachRaduis. Compared: the limbs' and the bulb's states, the attachments, Harry's health, and
    /// the head box's location while it rides the bone.
    /// </summary>
    [SkippableFact]
    public void TentaculaLimbsAttachAndHitHarry()
    {
        var watch = new HashSet<string> { "TentaculaLimb0", "TentaculaLimb1", "Tentacula1", "TentaculaSpell0", "TentaculaSpell1", "GenericColObj0", "GenericColObj1" };
        var gold = H23WillowTests.Events("h2_8", "ch3_tentacula")
            .Where(e => e.f >= 3490 && e.f < 3900 && ((watch.Contains(e.actor) && (e.key == "@State" || e.key == "AnimBone" || e.key == "bHasGoodLimbs")) || e.cls == "StatusItemHealth"))
            .Select(e => $"{e.f:00000} {(e.cls == "StatusItemHealth" ? "Health" : e.actor)}.{e.key} = {e.v}").ToHashSet();
        var goldHead = Trace("h2_8", "ch3_tentacula", a => a == "GenericColObj0", 3500, 3720).ToDictionary(r => r.f, r => r.loc);
        var sc = LauncherScript.Load("ch3_tentacula");
        var ours = new HashSet<string>();
        var last = new Dictionary<string, string>();
        var headDiff = new List<(int f, float d)>();
        H24TransitionTests.Leg("Ch3Diffindo", H27DiffindoTests.Ch3Travel, 40, 3899, null, null, (run, f) =>
        {
            void Note(string k, string v) { if (last.TryGetValue(k, out var o) && o == v) return; bool first = !last.ContainsKey(k); last[k] = v; if (!first && f >= 3490) ours.Add($"{f:00000} {k} = {v}"); }
            var t = run.World.AllActors<Tentacula>().First(x => x.ObjectName.ToString() == "Tentacula1");
            Note("Tentacula1.@State", t.GetStateName().ToString());
            Note("Tentacula1.bHasGoodLimbs", t.bHasGoodLimbs ? "True" : "False");
            for (int i = 0; i < 2; i++)
            {
                var l = t.limbs[i];
                Note($"TentaculaLimb{i}.@State", l.GetStateName().ToString());
                Note($"TentaculaLimb{i}.AnimBone", l.AnimBone.ToString());
                if (l.spellBox != null) Note($"TentaculaSpell{i}.AnimBone", l.spellBox.AnimBone.ToString());
                Note($"GenericColObj{i}.AnimBone", l.headBox.AnimBone.ToString());
            }
            Note("Health.nCount", ((harry)run.Host.PawnOf(0)).GetHealthCount().ToString());
            if (goldHead.TryGetValue(f, out var gh) && t.limbs[0].headBox.AnimBone != 0) headDiff.Add((f, VSize(t.limbs[0].headBox.Location - gh)));
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        foreach (var m in gold.Except(ours).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("missing " + m);
        foreach (var m in ours.Except(gold).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {gold.Count}, matched {gold.Intersect(ours).Count()}, extra {ours.Except(gold).Count()}");
        foreach (var (f, d) in headDiff.Where(x => x.f % 10 == 0)) _o.WriteLine($"head {f}: {d:0.000} uu");
        _o.WriteLine($"head box worst {headDiff.Select(x => x.d).DefaultIfEmpty(0).Max():0.000} uu over {headDiff.Count} frames");
        // Exact: the attachments, the detach, the bulb, limb 1. Limb 0's attack cycle and the hits: the same sequence,
        // each hit 1–7 frames early — the head reaches Harry sooner here because the KW skeletal crossfade from the Idle
        // pose into Attack is not modelled (the head box lags the target pose in the original; see the head box
        // distances above, ≤ 1.1 uu outside the attacks, ~20 uu early in each attack).
        static bool Cycle(string x) => x.Contains("TentaculaLimb0.@State") || x.Contains("Health.");
        Assert.Equal(gold.Where(x => !Cycle(x)).OrderBy(x => x, StringComparer.Ordinal), ours.Where(x => !Cycle(x)).OrderBy(x => x, StringComparer.Ordinal));
        var gc = gold.Where(Cycle).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var oc = ours.Where(Cycle).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(gc.Select(x => x.Substring(6)), oc.Select(x => x.Substring(6)));
        for (int i = 0; i < gc.Count; i++)
            Assert.InRange(int.Parse(gc[i].Substring(0, 5)) - int.Parse(oc[i].Substring(0, 5)), 0, 7);
        Assert.True(headDiff.Where(x => x.f >= 3530 && x.f < 3565).All(x => x.d < 1.5f), "head box while idle");
    }

    /// <summary>Diagnostic (env H28_DIAG=1): replays a launcher script (env H28_SCRIPT, default ch3_xt) on Ch3Diffindo
    /// and prints Tentacula1's limbs, boxes, Harry's health and the cursor.</summary>
    [SkippableFact]
    public void ExploreTentacula()
    {
        Skip.If(Environment.GetEnvironmentVariable("H28_DIAG") == null, "diagnostic");
        string name = Environment.GetEnvironmentVariable("H28_SCRIPT") ?? "ch3_xt";
        int to = int.Parse(Environment.GetEnvironmentVariable("H28_TO") ?? "4600");
        string tent = Environment.GetEnvironmentVariable("H28_TENT") ?? "Tentacula1";
        var sc = LauncherScript.Load(name);
        var last = new Dictionary<string, string>();
        H24TransitionTests.Leg("Ch3Diffindo", H27DiffindoTests.Ch3Travel, 40, to, null, null, (run, f) =>
        {
            if (f < 3480) return;
            var h = (harry)run.Host.PawnOf(0);
            var t = run.World.AllActors<Tentacula>().FirstOrDefault(x => x.ObjectName.ToString() == tent);
            if (t == null) return;
            var parts = new List<string> { $"{t.GetStateName()} good={t.bHasGoodLimbs} col={t.bCollideActors} yaw={t.Rotation.Yaw & 0xffff}/{t.DesiredRotation.Yaw & 0xffff}" };
            for (int i = 0; i < t.NumLimbs; i++)
            {
                var l = t.limbs[i];
                if (l == null) continue;
                parts.Add($"L{i} {l.GetStateName()} {l.AnimSequence} it={l.MinIdleTime}/{l.MaxIdleTime}/{l.idleTime} lat={l.LatentAction} bone={l.AnimBone} {l.Physics} hb={(l.headBox == null ? "-" : l.headBox.AnimBone + "/" + l.headBox.bCollideActors)} sb={(l.spellBox == null || l.spellBox.bDeleteMe ? "-" : l.spellBox.AnimBone.ToString())}");
            }
            var sc2 = h.SpellCursor;
            parts.Add($"hp={h.GetHealthCount()} {h.GetStateName()} cur={sc2?.aCurrentTarget?.ObjectName} poss={sc2?.aPossibleTarget?.ObjectName}");
            string s = string.Join(" | ", parts);
            if (!last.TryGetValue("s", out var o) || o != s || f % 60 == 0 || (f >= 3495 && f <= 3508))
            {
                _o.WriteLine($"{f} {s}");
                if (f % 60 == 0 || o == null)
                    for (int i = 0; i < t.NumLimbs; i++)
                        if (t.limbs[i]?.headBox != null)
                            _o.WriteLine($"     L{i} at {t.limbs[i].Location} head {t.limbs[i].headBox.Location} harry {h.Location}");
            }
            last["s"] = s;
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        foreach (var kv in Unported.Calls().Where(k => k.Key.Contains("Tentacula") || k.Key.Contains("GenericColObj")).Take(20)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
    }

    [SkippableFact]
    public void ProbeRoots()
    {
        Skip.If(Environment.GetEnvironmentVariable("H28_DIAG") == null, "diagnostic");
        H24TransitionTests.Leg("Ch3Diffindo", H27DiffindoTests.Ch3Travel, 40, 42, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            var rd = (IRootMotionData)h.XLevel.Anims;
            if (f != 42) return;
            var bd = (IBoneCoordsData)h.XLevel.Anims;
            foreach (var s in new[] { "fidget_1", "fidget_2", "Pickup" })
                foreach (var fr in new[] { 0f, 0.0029f, 0.006f, 0.1f, 0.5f })
                {
                    bd.TryGetBoneCoordsLocal(h.Mesh, s, fr, default, 0f, default, 71, 1f, out var o, out _, out _, out _);
                    bd.TryGetBoneCoordsLocal(h.Mesh, s, fr, "throwhold", 0.25f, h.HarryAnimChannel?.RootBoneName ?? "bip01 Spine1", 71, 1f, out var o2, out _, out _, out _);
                    _o.WriteLine($"{s} {fr} bone71 {o} overlay {o2} root={h.HarryAnimChannel?.RootBoneName}");
                }
        });
    }

    static int Wrap(int d) { d &= 0xffff; return d > 32767 ? d - 65536 : d; }

    static float VSize(Vector v) => (float)Math.Sqrt((double)v.X * v.X + (double)v.Y * v.Y + (double)v.Z * v.Z);
}
