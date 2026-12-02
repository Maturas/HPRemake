using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.3 step 4: HP3 spellcasting on HP3_Adv1Express (docs/milestones/H3.3.md part 4) — the player aims with the camera,
/// holds fire (SpellCursor StateFiring → the cursor touches a spell target → StateLockedOn), releases (HPCharacter
/// castSpell → the 'Cast1' notify → WeaponWand.castSpell → the spell flies) and the spell hits the AlohomoraTrigger
/// (ProcessTrigger → PadlockADispatch). Skips without HP3\.
/// </summary>
public class Hp3SpellTests
{
    readonly ITestOutputHelper _o;
    public Hp3SpellTests(ITestOutputHelper o) { _o = o; }

    internal static void RunIntro(World w, SimHost host)
    {
        for (int i = 0; i < 60; i++) host.Step(host.Tick, null);
        for (int i = 0; i < 60 * 150 && KWCutScene.Playing(w) != null; i++) host.Step(host.Tick, null);
    }

    /// <summary>Steps until no cut scene plays (max seconds).</summary>
    internal static void WaitCut(World w, SimHost host, float maxSeconds = 120f)
    {
        for (int i = 0; i < 60 * maxSeconds && KWCutScene.Playing(w) != null; i++) host.Step(host.Tick, null);
    }

    /// <summary>
    /// One aim-and-cast: steer the camera toward <paramref name="target"/> with turn/look input while fire is held,
    /// release when the cursor has locked on (or after <paramref name="maxHold"/> s). Returns the lock-on target.
    /// </summary>
    internal static Actor AimAndCast(World w, SimHost host, Actor target, ITestOutputHelper o = null, float maxHold = 4f)
    {
        var hc = Hp3Game.GetHeroController(w);
        Actor locked = null;
        int t;
        for (t = 0; t < 60 * maxHold; t++)
        {
            var cam = hc.rCameraRot();
            var dir = target.Location - hc.vCameraStart();
            var want = dir.Rotation();
            int dy = (short)(want.Yaw - cam.Yaw), dp = (short)(want.Pitch - cam.Pitch);
            var inp = new DeviceInput
            {
                aTurn = Math.Clamp(dy / 3000f, -1f, 1f),
                aLookUp = Math.Clamp(dp / 3000f, -1f, 1f),
                Buttons = t >= 20 ? DeviceButtons.Fire : DeviceButtons.None,
            };
            host.Step(host.Tick, new[] { inp });
            if (o != null && t % 30 == 0) o.WriteLine($"   t{t}: cam {hc.vCameraStart()} rot {cam} want {want} turn {inp.aTurn:0.00} look {inp.aLookUp:0.00} ctrl rot {hc.Rotation} cursor {hc.Cursor?.Location} {hc.Cursor?.GetStateName()} collide {hc.Cursor?.bCollideActors}");
            if (hc.Cursor is SpellCursor sc && sc.aCurrentTarget != null) { locked = sc.aCurrentTarget; break; }
        }
        o?.WriteLine($"  aim: {t} ticks, cursor state {hc.Cursor?.GetStateName()} at {hc.Cursor?.Location} possible {(hc.Cursor as SpellCursor)?.aPossibleTarget?.ObjectName} locked {locked?.ObjectName}; pawn state {hc.Pawn?.GetStateName()}");
        for (int i = 0; i < 6; i++) host.Step(host.Tick, new[] { new DeviceInput { Buttons = locked != null ? DeviceButtons.None : DeviceButtons.Fire } });
        return locked;
    }

    /// <summary>0070ADV1RictaTut: the tutorial hands control to Hermione; she casts Rictusempra at the
    /// RictusempraTrigger (ProcessTrigger → its event TR1: the congratulation cut scene).</summary>
    [SkippableFact]
    public void Hp3Rictusempra_HitsTheTarget()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        RunIntro(w, host);
        var harry = w.Level.PlayerHeroActor;
        var t31 = w.Actors.First(a => a != null && a.ObjectName == "Trigger31");
        Assert.True(harry.SetLocation(t31.Location + new Vector(0, 0, 10)));
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Assert.Equal("0070ADV1RICTATUT", KWCutScene.Playing(w)?.ScriptFileName);
        WaitCut(w, host);
        var hc = Hp3Game.GetHeroController(w);
        var rt = (Trigger)w.Actors.First(a => a != null && a.ObjectName == "RictusempraTrigger0");
        _o.WriteLine($"player pawn {hc.Pawn?.ObjectName}; trigger active {rt.bInitiallyActive} vuln {rt.vulnerableToClass?.Name} at {rt.Location}");
        var locked = AimAndCast(w, host, rt, _o);
        Assert.Same(rt, locked);
        bool congrat = false;
        for (int i = 0; i < 60 * 4 && !congrat; i++)
        {
            host.Step(host.Tick, null);
            if (KWCutScene.Playing(w)?.ScriptFileName == "ADV1RICTACONGRAT") congrat = true;
        }
        foreach (var l in CutLog.Lines(w).TakeLast(8)) _o.WriteLine("  cut: " + l);
        Assert.True(congrat, "the Rictusempra hit started ADV1RictaCongrat (event TR1)");
    }

    [SkippableFact]
    public void Hp3Alohomora_OpensThePadlock()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        RunIntro(w, host);
        var harry = (HPHeroPawn)w.Level.PlayerHeroActor;
        var t2 = w.Actors.First(a => a != null && a.ObjectName == "Trigger2");
        Assert.True(harry.SetLocation(t2.Location + new Vector(0, 0, 10)));
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Assert.Equal("0020ADV1ALOTUT", KWCutScene.Playing(w)?.ScriptFileName);
        WaitCut(w, host);
        var hc = Hp3Game.GetHeroController(w);
        Assert.IsType<SpellCursor>(hc.Cursor);
        var alo = (Trigger)w.Actors.First(a => a != null && a.ObjectName == "AlohomoraTrigger0");
        _o.WriteLine($"alohomora trigger active {alo.bInitiallyActive} projTarget {alo.bProjTarget} collide {alo.bCollideActors} vuln {alo.vulnerableToClass?.Name} R {alo.CollisionRadius} at {alo.Location}; harry {harry.Location}");
        Assert.True(alo.bInitiallyActive, "0020 turns the AlohomoraTrigger on");
        var dispatch = w.Actors.First(a => a != null && a.ObjectName == "Dispatcher7");
        bool spellSeen = false, dispatched = false;
        string firstDispatcherState = dispatch.GetStateName().ToString();
        var locked = AimAndCast(w, host, alo, _o);
        Assert.Same(alo, locked);
        for (int i = 0; i < 60 * 4; i++)
        {
            host.Step(host.Tick, null);
            foreach (var s in w.AllActors<baseSpell>()) if (s.IsInState("StateFlying")) { if (!spellSeen) _o.WriteLine($"  spell {s.GetType().Name} flying at {s.Location} vel {s.Velocity}"); spellSeen = true; }
            if (dispatch.IsInState("Dispatch") || ((HP.Game.HP3.kwGame.Dispatcher)dispatch).outEventIndex > 0) dispatched = true;
        }
        foreach (var l in CutLog.Lines(w).TakeLast(15)) _o.WriteLine("  cut: " + l);
        foreach (var kv in Unported.Calls()) if (kv.Key.Contains("Spell") || kv.Key.Contains("Cursor") || kv.Key.Contains("Wand") || kv.Key.Contains("Cast")) _o.WriteLine($"  unported {kv.Key} x{kv.Value}");
        _o.WriteLine($"spell seen {spellSeen}, dispatcher {dispatch.GetStateName()} dispatched {dispatched}");
        Assert.True(spellSeen, "the alohomora spell flew");
        Assert.True(dispatched, "the spell triggered PadlockADispatch");
    }
}
