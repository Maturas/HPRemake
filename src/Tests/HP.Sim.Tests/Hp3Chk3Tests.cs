using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using Unreal.Formats.Tests;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.CHK round 3 (docs/milestones/H3.CHK.md, worker hp3checks3): more checks of HP3's presentation-side gaps.
/// </summary>
public class Hp3Chk3Tests
{
    readonly ITestOutputHelper _o;
    public Hp3Chk3Tests(ITestOutputHelper o) { _o = o; }

    static (World w, SimHost host) Load(string map, string state)
    {
        HP.Game.HP3.Unported.Reset();
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        if (state != null) w.Ue2GameStateOption = state;
        w.BeginPlay();
        var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        Assert.True(host.AddPlayer(0));
        return (w, host);
    }

    /// <summary>Every hand-ported method (src/Lib/HP.Game.HP3/Ported, i.e. any method that is not a generated stub) that
    /// calls a generated stub of Core.Object's static natives (Caps, Left, Mid, InStr, Min, …: "not ported", they return
    /// the default). Inside a class derived from HP3's Core.Object an unqualified Caps(…) binds to that stub, not to
    /// HP.Sim.UStr (C# looks up inherited members before `using static` imports) — H3.CHK pitfall 9.</summary>
    internal static List<string> CallersOfObjectStubs()
    {
        var asm = typeof(HP.Game.HP3.Core.Object).Assembly;
        var obj = typeof(HP.Game.HP3.Core.Object);
        var unportedCall = typeof(HP.Game.HP3.Unported).GetMethod("Call", new[] { typeof(string) });
        var stubs = new HashSet<System.Reflection.MethodBase>();
        foreach (var m in obj.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            if (CallTargets(m).Contains(unportedCall)) stubs.Add(m);
        var found = new List<string>();
        foreach (var t in asm.GetTypes())
            foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly).Cast<System.Reflection.MethodBase>()
                         .Concat(t.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)))
            {
                if (t == obj) continue;
                var targets = CallTargets(m);
                if (targets.Contains(unportedCall)) continue; // a generated stub itself
                foreach (var s in targets.Where(stubs.Contains).Distinct())
                    found.Add($"{t.FullName}.{m.Name} → Core.Object.{s.Name}");
            }
        return found;
    }

    static List<System.Reflection.MethodBase> CallTargets(System.Reflection.MethodBase m)
    {
        var res = new List<System.Reflection.MethodBase>();
        byte[] il;
        try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch { return res; }
        if (il == null) return res;
        for (int i = 0; i + 4 < il.Length; i++)
        {
            // call (0x28) / callvirt (0x6F) followed by a MethodDef/MemberRef token (0x06/0x0A in the top byte).
            if (il[i] != 0x28 && il[i] != 0x6F) continue;
            int tok = BitConverter.ToInt32(il, i + 1);
            int table = tok >> 24;
            if (table != 0x06 && table != 0x0A && table != 0x2B) continue;
            try
            {
                var gtArgs = m.DeclaringType != null && m.DeclaringType.IsGenericType ? m.DeclaringType.GetGenericArguments() : null;
                var gmArgs = m.IsGenericMethod ? m.GetGenericArguments() : null;
                var target = m.Module.ResolveMethod(tok, gtArgs, gmArgs);
                if (target != null) res.Add(target);
            }
            catch { }
        }
        return res;
    }

    /// <summary>
    /// Pitfall 9 made a check: no hand-ported method calls a generated Core.Object static stub. The one found:
    /// KWAction_ShowWeapon.SerializeFrom's Caps(args) returned null, so "ShowWeapon false" kept bShow true.
    /// </summary>
    [Fact]
    public void Chk3_1_NoPortedCodeCallsCoreObjectStubs()
    {
        var found = CallersOfObjectStubs();
        foreach (var s in found) _o.WriteLine(s);
        Assert.Empty(found);
    }

    /// <summary>
    /// Item 2 (Hermione's/Ron's wands drawn off the hand while seated in the library scene, H3.CHK pass 1): 7100ScabbersGone
    /// starts with "Hermione: showweapon false" and seats her ('sitting' loop, hands in her lap); 7110Library_Intro has
    /// "Ron: showweapon false" before 'searchforbook' and "showweapon" at its end. KWAction_ShowWeapon.SerializeFrom
    /// called the Core.Object.Caps stub (null), so bShow stayed true and the wand stayed in the drawn hand bone's place
    /// while the pose had the hands elsewhere. Now the attachment is hidden for those stretches and shown again by
    /// HPHeroPawn.PostCutUnPossess when the scene lets the pawn go.
    /// </summary>
    [SkippableFact]
    public void Chk3_2_ShowWeaponFalseHidesTheWandInTheLibraryScenes()
    {
        var (w, host) = Load("HP3_Adv3Library", "GSTATE070");
        int hermSeated = 0, hermSeatedHidden = 0, ronSearch = 0, ronSearchHidden = 0, after = 0, afterShown = 0;
        bool sawIntro = false;
        for (int t = 0; t < 60 * 100; t++)
        {
            host.Step(host.Tick, null);
            var scene = KWCutScene.Playing(w)?.ScriptFileName;
            if (scene != null && scene.Equals("7110Library_Intro", StringComparison.OrdinalIgnoreCase)) sawIntro = true;
            foreach (var c in w.Actors.OfType<HPHeroPawn>().Where(c => !c.bDeleteMe))
            {
                var tp = c.Wand?.ThirdPersonActor;
                if (tp == null) continue;
                if (c.Tag == "Hermione" && c.AnimSequence == "sitting") { hermSeated++; if (tp.bHidden) hermSeatedHidden++; }
                if (c.Tag == "Ron" && c.AnimSequence == "searchforbook") { ronSearch++; if (tp.bHidden) ronSearchHidden++; }
                if (sawIntro && scene == null) { after++; if (!tp.bHidden) afterShown++; }
            }
        }
        _o.WriteLine($"Hermione seated {hermSeated} ticks (wand hidden {hermSeatedHidden}); Ron searching {ronSearch} (hidden {ronSearchHidden}); after the intro {after} hero-ticks (wand shown {afterShown})");
        Assert.True(hermSeated > 60, "Hermione sits in 7100ScabbersGone");
        Assert.Equal(hermSeated, hermSeatedHidden);
        Assert.True(ronSearch > 30, "Ron searches for the book in 7110Library_Intro");
        Assert.Equal(ronSearch, ronSearchHidden);
        Assert.True(after > 60, "play goes on after 7110Library_Intro");
        Assert.Equal(after, afterShown);
    }

    /// <summary>
    /// Item 3: HGame.SecretManager (was unported: the HUD's secrets item always showed 0). HP3_Ch1CarpeRetractum (Level.ID
    /// "CR", linked with Ch1B's "CRB"): a SecretAreaMarker activated counts one secret for the level, HUD item 12
    /// (HudItemSecrets) shows it and fades in; a second activation does not count again. The persistent data travels:
    /// in HP3_Ch1CarpeRetractumB the count includes Ch1's (linked levels), and back in Ch1 the marker stays found.
    /// </summary>
    [SkippableFact]
    public void Chk3_3_SecretManagerCountsTheSecretsPerLevelAndTravels()
    {
        var (w, host) = Load("HP3_Ch1CarpeRetractum", null);
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Assert.Equal("CR", w.Level.ID, ignoreCase: true);
        var markers = w.Actors.OfType<SecretAreaMarker>().ToList();
        _o.WriteLine($"Ch1 markers: {string.Join(", ", markers.Select(m => m.ObjectName))}");
        Assert.NotEmpty(markers);
        Assert.Null(Hp3Game.SecretManagerOf(w, spawn: false));
        var hero = (Pawn)w.Level.PlayerHeroActor;
        var hud = Hp3Game.HudOf(Hp3Game.GetHeroController(w));
        var item = hud.Item(12) as HudItemSecrets;
        Assert.NotNull(item);
        markers[0].Activate(hero, hero);
        markers[0].Activate(hero, hero);
        var sm = Hp3Game.SecretManagerOf(w, spawn: false);
        Assert.NotNull(sm);
        Assert.Equal(1, sm.GetSecretCountForLevel());
        Assert.Equal(5, sm.GetTotalSecretsForLevel());   // CR 3 + CRB 2 (the class defaults)
        Assert.Equal(1, item.GetCount());
        string saved = sm.SaveFound();
        _o.WriteLine($"saved: {saved}");
        Assert.Contains(w.Level.ID + markers[0].ObjectName.Text, saved);

        var (wb, hostb) = Load("HP3_Ch1CarpeRetractumB", null);
        Assert.Equal("CRB", wb.Level.ID, ignoreCase: true);
        Hp3Game.SecretManagerOf(wb).RestoreFound(saved);
        Assert.Equal(1, Hp3Game.SecretManagerOf(wb).GetSecretCountForLevel());   // CRB's 0 + CR's 1
        var mb = wb.Actors.OfType<SecretAreaMarker>().First();
        var herob = (Pawn)wb.Level.PlayerHeroActor;
        mb.Activate(herob, herob);
        Assert.Equal(2, Hp3Game.SecretManagerOf(wb).GetSecretCountForLevel());
        string saved2 = Hp3Game.SecretManagerOf(wb).SaveFound();

        var (w2, host2) = Load("HP3_Ch1CarpeRetractum", null);
        Hp3Game.SecretManagerOf(w2).RestoreFound(saved2);
        var again = w2.Actors.OfType<SecretAreaMarker>().Single(m => m.ObjectName == markers[0].ObjectName);
        Assert.True(again.bFound, "the marker found before stays found (SecretAreaMarker.RestorePersistentData)");
        var hero2 = (Pawn)w2.Level.PlayerHeroActor;
        again.Activate(hero2, hero2);
        Assert.Equal(2, Hp3Game.SecretManagerOf(w2).GetSecretCountForLevel());   // not counted twice
    }

    /// <summary>
    /// Item 3: HGame.GenericStudentDespawner (was unported: the hub students who walk into one stayed). In HP3_InsideHub
    /// the background students' routes end in despawners; a student who touches one is destroyed once the hero's camera
    /// cannot see it (bWaitUntilOutOfView). Counts the students that vanish inside a despawner's cylinder, and checks
    /// that the camera could not see any of them on its last tick.
    /// </summary>
    [SkippableTheory]
    [InlineData("HP3_InsideHub", "GSTATE070")]
    public void Chk3_4_GenericStudentDespawnerRemovesStudentsOutOfView(string map, string state)
    {
        var (w, host) = Load(map, state);
        var despawners = w.Actors.OfType<GenericStudentDespawner>().ToList();
        _o.WriteLine($"{map}: {despawners.Count} despawners ({string.Join(", ", despawners.Select(d => d.ObjectName + (d.bWaitUntilOutOfView ? "" : " (at once)")))})");
        Skip.If(despawners.Count == 0, "no despawner in this map");
        var last = new Dictionary<Actor, (Vector loc, bool seen)>();
        int vanishedIn = 0, vanishedSeen = 0, pendingMax = 0;
        for (int t = 0; t < 60 * 120; t++)
        {
            host.Step(host.Tick, null);
            var cam = Hp3Game.GetHeroController(w)?.Camera;
            foreach (var kv in last.ToList())
            {
                if (!kv.Key.bDeleteMe) continue;
                last.Remove(kv.Key);
                var d = despawners.FirstOrDefault(x => (x.Location - kv.Value.loc).Size2D() < x.CollisionRadius + kv.Key.CollisionRadius + 8f
                                                       && Math.Abs(x.Location.Z - kv.Value.loc.Z) < x.CollisionHeight + kv.Key.CollisionHeight + 8f);
                if (d == null) continue;
                vanishedIn++;
                if (d.bWaitUntilOutOfView && kv.Value.seen) vanishedSeen++;
            }
            foreach (var s in w.Actors.OfType<HPGenericStudent>())
                if (!s.bDeleteMe) last[s] = (s.Location, cam != null && cam.CameraCanSeeYou(s.Location));
            pendingMax = Math.Max(pendingMax, despawners.Sum(d => d.ActorsPendingDeath.Count));
        }
        _o.WriteLine($"students vanished inside a despawner: {vanishedIn} (seen by the camera on their last tick: {vanishedSeen}); most pending at once {pendingMax}");
        Assert.True(vanishedIn > 0, "students walking into a despawner are removed");
        Assert.Equal(0, vanishedSeen);
    }

    /// <summary>
    /// Item 4: PlayFX sounds left out of the Avifor/Lapifor ports (possessed, land, jump …) now play — a group picked
    /// from the class's sound list with FxRandom, so the game's random stream is not drawn (World.Random unchanged).
    /// The HUD countdown's glow sound plays when it glows.
    /// </summary>
    [SkippableFact]
    public void Chk3_5_CreaturePlayFXSoundsPlayWithoutDrawingTheGameRandom()
    {
        var (w, host) = Load("HP3_Ch2Draconifors", null);
        for (int i = 0; i < 10; i++) host.Step(host.Tick, null);
        var hero = w.Level.PlayerHeroActor;
        T SpawnNear<T>() where T : Actor
        {
            foreach (var off in new[] { new Vector(0, 0, 60), new Vector(150, 0, 60), new Vector(-150, 0, 60), new Vector(0, 150, 60), new Vector(0, -150, 60), new Vector(300, 0, 100), new Vector(-300, 0, 100) })
                if (w.Level.Spawn<T>(null, default, hero.Location + off) is T a) return a;
            return null;
        }
        var avi = SpawnNear<AviforPawn>();
        var lap = SpawnNear<LapiforPawn>();
        Assert.NotNull(avi); Assert.NotNull(lap);
        Assert.NotEmpty(avi.PossessedSounds);
        Assert.NotEmpty(lap.LandSounds);
        uint state = w.Random.State; long draws = w.Random.Draws;
        int before = w.Events.Count;
        avi.PlayPossessedSound();
        lap.PlayFXSoundFx(lap.LandSounds, 112);
        var heard = w.Events.Skip(before).Where(e => e.Kind == SimEventKind.PlaySound).ToList();
        _o.WriteLine(string.Join(", ", heard.Select(e => $"{e.Source?.ObjectName}:{e.Asset}")));
        Assert.Contains(heard, e => e.Source == avi && avi.PossessedSounds.Any(g => g.Sound.Path == e.Asset));
        Assert.Contains(heard, e => e.Source == lap && lap.LandSounds.Any(g => g.Sound.Path == e.Asset));
        Assert.Equal(state, w.Random.State);
        Assert.Equal(draws, w.Random.Draws);
    }

    /// <summary>
    /// Item 4: HGame.SaveBook spawns its TempAttachType (SaveBookFX, the book's sparkles) trailing it at BeginPlay, and
    /// kills that emitter when it is destroyed (SaveBook.Destroyed; was unported — the books had no sparkles).
    /// </summary>
    [SkippableFact]
    public void Chk3_6_SaveBookCarriesItsSparklesAndKillsThemWhenDestroyed()
    {
        var (w, host) = Load("HP3_Adv1Express", null);
        host.Step(host.Tick, null);
        var book = w.Actors.OfType<SaveBook>().First();
        var fx = book.TempAttachedActor as HP.Game.HP3.Engine.Emitter;
        Assert.NotNull(fx);
        Assert.IsType<SaveBookFX>(fx);
        Assert.Equal(book, fx.Owner);
        Assert.Equal(EPhysics.PHYS_Trailer, fx.Physics);
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Assert.True((fx.Location - book.Location).Size() < 1f, $"the sparkles trail the book ({fx.Location} vs {book.Location})");
        book.Destroy();
        Assert.True(fx.bKilled, "SaveBook.Destroyed kills its emitter");
    }

    /// <summary>Dev: the HP3 maps' Emitter actors something can trigger (an actor's Event or a cut scene's "trigger"
    /// line naming the emitter's Tag) — where Engine.Emitter.Trigger matters.</summary>
    [SkippableFact]
    public void Probe_TriggeredEmitters()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "dev probe");
        var game = TestData.RequireHP3();
        string root = TestData.HP3Root;
        var cutLines = new List<string>();
        foreach (var f in System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "system", "Cutscenes"), "*.int"))
            foreach (var l in System.IO.File.ReadAllLines(f)) cutLines.Add(System.IO.Path.GetFileNameWithoutExtension(f) + ": " + l);
        foreach (var mapFile in System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "maps"), "*.unr"))
        {
            string map = System.IO.Path.GetFileNameWithoutExtension(mapFile);
            World w;
            try { w = Hp3Classes.LoadLevel(game, Hp3ScaffoldTests.Registry(), map); }
            catch (Exception ex) { _o.WriteLine($"{map}: load failed {ex.Message}"); continue; }
            var events = new HashSet<string>(w.Actors.Where(a => !a.Event.IsNone).Select(a => a.Event.Text), StringComparer.OrdinalIgnoreCase);
            foreach (var e in w.Actors.OfType<HP.Game.HP3.Engine.Emitter>())
            {
                if (e.Tag.IsNone || string.Equals(e.Tag.Text, e.GetType().Name, StringComparison.OrdinalIgnoreCase)) continue;
                bool byEvent = events.Contains(e.Tag.Text);
                var byCut = cutLines.Where(l => l.IndexOf("trigger " + e.Tag.Text, StringComparison.OrdinalIgnoreCase) >= 0).Take(2).ToList();
                if (byEvent || byCut.Count > 0)
                    _o.WriteLine($"{map}: {e.ObjectName} ({e.GetType().Name}) tag {e.Tag} toggle {e.TriggerToggleSpawning} event {byEvent} {string.Join(" | ", byCut)}");
            }
        }
    }

    /// <summary>Dev: 6180TransIntro — where McGonaCat0 is, whether the hero's camera has a line of sight to it (BSP),
    /// and its animation, every half second.</summary>
    [SkippableFact]
    public void Probe_CatSightLine()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "dev probe");
        var (w, host) = Load("HP3_InsideHub", "GSTATE060");
        bool fired = false;
        string last = null;
        for (int t = 0; t < 60 * 70; t++)
        {
            if (t == 600 && !fired) { fired = true; var hero = w.Level.PlayerHeroActor; hero.TriggerEvent(new Name("6180TransIntro"), hero, hero); }
            host.Step(host.Tick, null);
            var cat = w.Actors.FirstOrDefault(a => a.GetType().Name == "McGonaCat" && !a.bDeleteMe);
            var cam = Hp3Game.GetHeroController(w)?.Camera;
            if (cat == null || cam == null) continue;
            bool los = cat.FastTrace(cat.Location, cam.Location) || cat.FastTrace(cat.Location + new Vector(0, 0, cat.CollisionHeight * 0.8f), cam.Location);
            string s = $"cat at {cat.Location} hidden {cat.bHidden} anim {cat.AnimSequence} {cat.AnimFrame:0.00}; camera {cam.Location} los {los} dist {(cat.Location - cam.Location).Size():0}";
            if (t % 30 == 0 || s.Split(';')[1] != last?.Split(';')[1] && los.ToString() != (last?.Contains("los True") ?? false).ToString()) { if (s != last) _o.WriteLine($"t{t} {KWCutScene.Playing(w)?.ScriptFileName} {s}"); last = s; }
        }
    }

    [SkippableFact]
    public void Probe_ObjectStubCallers()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "dev probe");
        foreach (var s in CallersOfObjectStubs()) _o.WriteLine(s);
    }

    /// <summary>Dev inventory: every generated stub ("not ported": its body calls Unported.Call) that hand-ported code
    /// calls directly, with its callers.</summary>
    [SkippableFact]
    public void Probe_PortedCallsToStubs()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "dev probe");
        var asm = typeof(HP.Game.HP3.Core.Object).Assembly;
        var unportedCall = typeof(HP.Game.HP3.Unported).GetMethod("Call", new[] { typeof(string) });
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
        var methods = asm.GetTypes().SelectMany(t => t.GetMethods(all).Cast<System.Reflection.MethodBase>().Concat(t.GetConstructors(all))).ToList();
        var targets = methods.ToDictionary(m => m, CallTargets);
        var stubs = new HashSet<System.Reflection.MethodBase>(methods.Where(m => targets[m].Contains(unportedCall)));
        var byStub = new SortedDictionary<string, SortedSet<string>>();
        foreach (var m in methods)
        {
            if (stubs.Contains(m)) continue;
            foreach (var s in targets[m].Where(stubs.Contains))
            {
                string key = $"{s.DeclaringType?.Name}.{s.Name}";
                if (!byStub.TryGetValue(key, out var set)) byStub[key] = set = new SortedSet<string>();
                set.Add($"{m.DeclaringType?.Name}.{m.Name}");
            }
        }
        foreach (var kv in byStub) _o.WriteLine($"{kv.Key} <- {string.Join(", ", kv.Value)}");
    }

    [SkippableFact]
    public void Probe_LibraryWands()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "dev probe");
        var (w, host) = Load("HP3_Adv3Library", "GSTATE070");
        string last = null;
        for (int t = 0; t < 60 * 90; t++)
        {
            host.Step(host.Tick, null);
            var sb = new System.Text.StringBuilder();
            sb.Append(KWCutScene.Playing(w)?.ScriptFileName).Append(' ');
            foreach (var c in w.Actors.OfType<HPCharacter>().Where(c => !c.bDeleteMe && (c.Tag == "Hermione" || c.Tag == "Ron" || c.Tag == "Harry")))
            {
                var tp = c.Wand?.ThirdPersonActor;
                sb.Append($"{c.ObjectName}:{c.AnimSequence}/{(c.Controller == null ? "-" : c.Controller.GetType().Name)} wand={(c.Wand == null ? "none" : c.Wand.bHidden ? "W-hid" : "W-vis")} tp={(tp == null ? "none" : (tp.bHidden ? "hid" : "vis") + "@" + tp.AttachmentBone + " base=" + tp.Base?.ObjectName)}  ");
            }
            var s = sb.ToString();
            if (s != last) { _o.WriteLine($"t{t} {s}"); last = s; }
        }
    }
}
