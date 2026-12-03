using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Script;

namespace HPRemake.Simulation
{
    /// <summary>
    /// M3 presentation views of the HP1 simulation (<see cref="IPresentationSource"/>, <see cref="ILevelFlow"/>). Reads
    /// simulation objects only (never writes during play; <see cref="ApplyTravel"/> runs between levels). Fields that the
    /// ported classes may or may not have yet are read by name (UnrealScript names, case-insensitive), so this adapter
    /// keeps working while HP.Sim / HP.Game.HP1 grow.
    /// </summary>
    public sealed partial class HPSimulation : IPresentationSource, ILevelFlow, ICutSceneSkip
    {
        /// <summary>The script class registry of the loaded game (travel property flags); null for hand-built hosts.</summary>
        public ClassRegistry Registry { get; internal set; }

        // ============================================================================================ field access

        static readonly Dictionary<(Type, string), FieldInfo> _fields = new Dictionary<(Type, string), FieldInfo>();

        /// <summary>Instance field by UnrealScript name along the C# class chain (cached; null if absent).</summary>
        public static FieldInfo Field(Type t, string name)
        {
            lock (_fields)
            {
                if (_fields.TryGetValue((t, name), out var f)) return f;
                f = FieldOf(t, name);
                _fields[(t, name)] = f;
                return f;
            }
        }

        public static object Get(object o, string name) => o == null ? null : Field(o.GetType(), name)?.GetValue(o);

        static string PathOf(object v) => v is ObjRef r ? r.Path : v as string;

        static byte ByteOf(object v, byte def) => v switch { byte b => b, int i => (byte)i, Enum e => System.Convert.ToByte(e), _ => def };

        // ============================================================================================ tour / debug

        /// <summary>
        /// The reference launcher's 'teleport X Y Z Yaw back up' (tools/reflauncher): ULevel::FarMoveActor of the pawn,
        /// Rotation = ViewRotation = DesiredRotation = (0, Yaw, 0), Velocity = Acceleration = 0, and the player's camera
        /// placed <paramref name="camBack"/> behind and <paramref name="camUp"/> above with Rotation (0, Yaw, 0); a negative
        /// <paramref name="camBack"/> (a recording's teleport without camera arguments) leaves the camera alone, as the launcher
        /// does (M4.11: moving it anyway made the Quidditch/broom camera look elsewhere than the original after the teleports
        /// of q_quid1_win, q_slytha, b_flykeys). Debug/tour only (not a game path).
        /// </summary>
        public bool Teleport(int slot, float x, float y, float z, int yaw, float camBack = 200f, float camUp = 60f)
        {
            var p = Host.PawnOf(slot);
            if (p == null) return false;
            var loc = new Vector(x, y, z);
            if (!World.FarMoveActor(p, loc, false, false) && !World.FarMoveActor(p, loc, false, true)) return false;
            var r = new Rotator(0, yaw, 0);
            p.Rotation = r; p.ViewRotation = r; p.DesiredRotation = r;
            p.Velocity = Vector.Zero; p.Acceleration = Vector.Zero;
            var cam = CameraOf(p);
            if (cam != null && cam != p && camBack >= 0f)
            {
                var back = Coords.FromRotation(r).XAxis * -camBack;
                World.FarMoveActor(cam, p.Location + back + new Vector(0f, 0f, camUp), false, true);
                cam.Rotation = r;
            }
            return true;
        }

        /// <summary>Tour/debug: fires an event as the player's pawn would (Actor.TriggerEvent from player 1's pawn).</summary>
        public bool DebugTriggerEvent(string eventName, int slot = 0)
        {
            var p = Host.PawnOf(slot);
            if (p == null || string.IsNullOrEmpty(eventName)) return false;
            p.TriggerEvent(new Name(eventName), p, p);
            return true;
        }

        /// <summary>
        /// Tour/debug: the reference launcher's console "set &lt;class&gt; &lt;property&gt; &lt;value&gt;" (UObject::StaticExec →
        /// GlobalSetProperty) for the player pawns: every pawn whose script class is or extends &lt;class&gt; gets the value
        /// (the class default is not changed here). Other commands are ignored. Returns the number of pawns set.
        /// </summary>
        public int DebugExec(string command)
        {
            var p = command?.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (p != null && p.Length >= 3 && p[0].Equals("call", StringComparison.OrdinalIgnoreCase)) return DebugCall(p[1], p[2]) ? 1 : 0;
            if (p == null || p.Length < 4 || !p[0].Equals("set", StringComparison.OrdinalIgnoreCase)) return 0;
            int n = 0;
            // M4.5: every live actor of the class (the launcher's "set BossQuirrel Health 10"), players first as before.
            var targets = new List<Actor>();
            for (int slot = 0; slot < MaxPlayers; slot++) { var pawn = Host.PawnOf(slot); if (pawn != null) targets.Add(pawn); }
            foreach (var a in World.Actors) if (a != null && !a.bDeleteMe && !(a is PlayerPawn pp0 && pp0.PlayerIndex >= 0) && IsA(a.GetType(), p[1])) targets.Add(a);
            foreach (var a in targets)
            {
                if (!IsA(a.GetType(), p[1])) continue;
                var f = Field(a.GetType(), p[2]);
                if (f == null) continue;
                string v = string.Join(" ", p, 3, p.Length - 3);
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                object val = f.FieldType == typeof(int) ? int.Parse(v, ci) : f.FieldType == typeof(float) ? float.Parse(v, ci)
                           : f.FieldType == typeof(byte) ? byte.Parse(v, ci) : f.FieldType == typeof(bool) ? (object)(v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase))
                           : f.FieldType == typeof(string) ? v : null;
                if (val == null) continue;
                f.SetValue(a, val);
                n++;
            }
            return n;
        }

        /// <summary>
        /// Tour/debug: the reference launcher's "call &lt;actor&gt; &lt;function&gt;" (M4.5 traces: s_sausage's
        /// HandleIncendioSpell, q_win's HandleHitByColumn): touch/trigger/untrigger/bump, or the port's public method of
        /// that name with at most two object parameters (player 1's pawn passed for each), as HP.Sim.Tests M41Replay.
        /// </summary>
        public bool DebugCall(string objectName, string function)
        {
            var harry = Host.PawnOf(0);
            bool any = false;
            foreach (var a in World.Actors.ToList())
            {
                if (a == null || a.bDeleteMe || a.ObjectName.IsNone || !string.Equals(a.ObjectName.Text, objectName, StringComparison.OrdinalIgnoreCase)) continue;
                switch (function.ToLowerInvariant())
                {
                    case "touch": a.Touch(harry); any = true; continue;
                    case "untouch": a.UnTouch(harry); any = true; continue;
                    case "trigger": a.Trigger(harry, harry); any = true; continue;
                    case "untrigger": a.UnTrigger(harry, harry); any = true; continue;
                    case "bump": a.Bump(harry); any = true; continue;
                }
                var m = a.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Where(mi => mi.Name.Equals(function, StringComparison.OrdinalIgnoreCase) && mi.GetParameters().Length <= 2
                                 && mi.GetParameters().All(pi => harry != null && pi.ParameterType.IsAssignableFrom(harry.GetType())))
                    .OrderBy(mi => mi.GetParameters().Length).FirstOrDefault();
                if (m == null) continue; // unsupported call (no such public method): ignored, as the launcher logs and goes on
                m.Invoke(a, m.GetParameters().Select(_ => (object)harry).ToArray());
                any = true;
            }
            return any;
        }

        static bool IsA(Type t, string scriptClass)
        {
            for (; t != null && t != typeof(object); t = t.BaseType) if (string.Equals(t.Name, scriptClass, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Tour/debug: a field of the first live actor of a script class (or extending it), as text; null when absent.</summary>
        public string DebugGet(string className, string field)
        {
            foreach (var a in World.Actors)
            {
                if (a == null || a.bDeleteMe || !IsA(a.GetType(), className)) continue;
                var f = Field(a.GetType(), field);
                if (f == null) return null;
                return System.Convert.ToString(f.GetValue(a), System.Globalization.CultureInfo.InvariantCulture);
            }
            return null;
        }

        /// <summary>Location of a named actor (tour framing), false if absent.</summary>
        public bool TryActorLocation(string name, out float x, out float y, out float z)
        {
            x = y = z = 0;
            foreach (var a in World.Actors)
                if (a != null && !a.bDeleteMe && !a.ObjectName.IsNone && string.Equals(a.ObjectName.Text, name, StringComparison.OrdinalIgnoreCase))
                { x = a.Location.X; y = a.Location.Y; z = a.Location.Z; return true; }
            return false;
        }

        /// <summary>Number of live actors of a script class (tour log: beans left, …).</summary>
        public int CountClass(string className)
        {
            int n = 0;
            foreach (var a in World.Actors) if (a != null && !a.bDeleteMe && string.Equals(a.ClassName, className, StringComparison.OrdinalIgnoreCase)) n++;
            return n;
        }

        Dictionary<string, Actor> _lightsByName;

        /// <summary>
        /// LightBrightness (0..255) of a live light actor by object name (TriggerLight presentation:
        /// FaithfulLighting.ApplyScriptLights), −1 when there is no such actor. The name map is built once per simulation
        /// from the actors with light (placed lights keep their names).
        /// </summary>
        public float LightBrightnessOf(string objectName)
        {
            if (_lightsByName == null)
            {
                _lightsByName = new Dictionary<string, Actor>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in World.Actors)
                    if (a != null && !a.ObjectName.IsNone && !_lightsByName.ContainsKey(a.ObjectName.Text)) _lightsByName[a.ObjectName.Text] = a;
            }
            if (!_lightsByName.TryGetValue(objectName, out var l) || l == null || l.bDeleteMe) return -1f;
            return l.LightBrightness;
        }

        /// <summary>The UnrealScript state of a player's pawn ("PlayerWalking", "SpellLearning"…), null without a pawn.</summary>
        public string PawnState(int slot)
        {
            var p = Host.PawnOf(slot);
            if (p == null) return null;
            var n = p.GetStateName();
            return n.IsNone ? "" : n.Text;
        }

        /// <summary>The UnrealScript state of a named actor ("SpellLearnTrigger0" → "Draw"), null when absent or deleted (tour).</summary>
        public string ActorStateName(string objectName)
        {
            foreach (var a in World.Actors)
                if (a != null && !a.bDeleteMe && !a.ObjectName.IsNone && string.Equals(a.ObjectName.Text, objectName, StringComparison.OrdinalIgnoreCase))
                {
                    var n = a.GetStateName();
                    return n.IsNone ? "" : n.Text;
                }
            return null;
        }

        /// <summary>
        /// Tour: starts a named actor as player 1's Harry would reach it (the M4 flow tests' exit rule): a touch-started
        /// cut scene is touched, anything else is triggered (Trigger(harry, harry)). False when absent.
        /// </summary>
        public bool DebugStartActor(string objectName, int slot = 0)
        {
            var p = Host.PawnOf(slot);
            if (p == null) return false;
            foreach (var a in World.Actors)
                if (a != null && !a.bDeleteMe && !a.ObjectName.IsNone && string.Equals(a.ObjectName.Text, objectName, StringComparison.OrdinalIgnoreCase))
                {
                    if (a is HP.Game.HP1.HPBase.CutScene cut && !cut.bTriggerStarts) a.Touch(p);
                    else a.Trigger(p, p);
                    return true;
                }
            return false;
        }

        /// <summary>Opacity (Actor.Opacity) of a player's pawn and its weapon (tour log), (−1, −1) without a pawn.</summary>
        public (float pawn, float weapon) PawnOpacity(int slot)
        {
            var p = Host.PawnOf(slot);
            if (p == null) return (-1f, -1f);
            return (p.Opacity, p.Weapon != null ? p.Weapon.Opacity : -1f);
        }

        /// <summary>Tour: destroys a named actor as a script's Destroy() would (a fallback lesson ends through SpellLearnTrigger.Destroyed).</summary>
        public bool DebugDestroyActor(string objectName)
        {
            foreach (var a in World.Actors)
                if (a != null && !a.bDeleteMe && !a.ObjectName.IsNone && string.Equals(a.ObjectName.Text, objectName, StringComparison.OrdinalIgnoreCase))
                    return a.Destroy();
            return false;
        }

        /// <summary>A field of a player's pawn by script name (tour log: numBeans, LifePotions…), null if absent.</summary>
        public object PawnField(int slot, string name) => Get(Host.PawnOf(slot), name);

        // ============================================================================================ HUD

        /// <summary>The game data the simulation was loaded from (localisation for the HUD's Localize).</summary>
        public Unreal.Formats.Core.GameData Game { get; internal set; }

        readonly Dictionary<int, (HP.Game.HP1.Engine.Canvas canvas, HudBackend backend)> _hudCanvases = new Dictionary<int, (HP.Game.HP1.Engine.Canvas, HudBackend)>();
        readonly HashSet<string> _hudErrors = new HashSet<string>();

        /// <summary>
        /// Runs a player's HUD PostRender (Engine.PlayerPawn.myHUD → HPMenu.HPHud.PostRender, HP.Game.HP1) on a canvas
        /// of <paramref name="sizeX"/> × <paramref name="sizeY"/> and returns what it drew (null without a HUD). Called by
        /// presentation once per simulation tick (the original renders once per tick at the traces' fixed 1/60 s, so the
        /// frame-based border slide of baseHud.DrawCutSceneBoarder runs at its original rate). <paramref name="dialogText"/>
        /// false hides the dialogue line for this call only (baseHud.bDrawDialogText is restored afterwards).
        /// <paramref name="border"/> false (**not the original**, modern subtitles option): no cut-scene border this call.
        /// </summary>
        public CanvasFrame RenderHud(int slot, int sizeX, int sizeY, ICanvasContent content, bool dialogText, Action<string, float> sound, int viewSlot = -1, bool border = true)
        {
            var p = Host.PawnOf(slot);
            if (p == null) return null;
            if (!(Get(p, "myHUD") is HP.Game.HP1.Engine.HUD hud) || hud.bDeleteMe) return null;
            // Not the original (co-op): another view drawing this HUD (cut-scene follow view) gets its own canvas and its
            // own copy of the HUD's per-render state (baseHud.Render: border slide, countdown tick), so the owner's
            // drawing is not advanced twice per tick; it plays no HUD sounds.
            int key = viewSlot >= 0 && viewSlot != slot ? 100 + viewSlot * 10 + slot : slot;
            var fRender = key != slot ? Field(hud.GetType(), "Render") : null;
            object ownRender = fRender?.GetValue(hud);
            if (fRender != null)
            {
                if (!_followRender.TryGetValue(key, out var st) || st == null || st.GetType() != fRender.FieldType)
                    _followRender[key] = st = Activator.CreateInstance(fRender.FieldType);
                fRender.SetValue(hud, st);
                sound = null;
            }
            // Not the original (modern option, owner 2026-11-13): modern subtitles hide the border (HudRenderState.HideBorder).
            var rs = (hud as HP.Game.HP1.HPBase.baseHud)?.Render;
            if (rs != null) rs.HideBorder = !border;
            try { return RenderHudOn(key, hud, sizeX, sizeY, content, dialogText, sound); }
            finally { if (rs != null) rs.HideBorder = false; if (fRender != null) fRender.SetValue(hud, ownRender); }
        }

        readonly Dictionary<int, object> _followRender = new Dictionary<int, object>();

        CanvasFrame RenderHudOn(int key, HP.Game.HP1.Engine.HUD hud, int sizeX, int sizeY, ICanvasContent content, bool dialogText, Action<string, float> sound)
        {
            int slot = key;
            if (!_hudCanvases.TryGetValue(slot, out var h))
            {
                var backend = new HudBackend { Game = Game };
                h = (new HP.Game.HP1.Engine.Canvas(backend, sizeX, sizeY), backend);
                _hudCanvases[slot] = h;
            }
            h.backend.Content = content;
            h.backend.PlaySound = sound;
            h.backend.Frame.Clear();
            h.backend.Frame.SizeX = sizeX;
            h.backend.Frame.SizeY = sizeY;
            h.canvas.SetFrameSize(sizeX, sizeY);
            var fDialog = dialogText ? null : Field(hud.GetType(), "bDrawDialogText");
            object old = fDialog?.GetValue(hud);
            try
            {
                if (fDialog != null) fDialog.SetValue(hud, false);
                hud.PostRender(h.canvas);
            }
            catch (Exception ex)
            {
                // Presentation must not stop the game: report each distinct failure once.
                string k = ex.GetType().Name + ex.Message;
                if (_hudErrors.Add(k)) HudError?.Invoke($"HUD PostRender: {ex}");
            }
            finally { if (fDialog != null) fDialog.SetValue(hud, old); }
            return h.backend.Frame;
        }

        /// <summary>Raised once per distinct HUD exception (the presentation logs it).</summary>
        public event Action<string> HudError;

        // ============================================================================================ audio

        public void ReadAmbientSounds(List<AmbientSoundState> into)
        {
            // PERF round 3: index loop (IL2CPP's List enumerator: a GC write barrier per element)
            var actors = World.Actors;
            for (int ai = 0; ai < actors.Count; ai++)
            {
                var a = actors[ai];
                if (a == null || a.bDeleteMe || a.AmbientSound.IsNone) continue;
                into.Add(new AmbientSoundState
                {
                    ActorId = a.ActorId, Sound = a.AmbientSound.Path,
                    X = a.Location.X, Y = a.Location.Y, Z = a.Location.Z,
                    SoundRadius = a.SoundRadius, SoundVolume = a.SoundVolume, SoundPitch = a.SoundPitch,
                });
            }
        }

        public bool TryReadMusic(int slot, out MusicState music)
        {
            music = default;
            var p = Host.PawnOf(slot);
            if (p == null) return false;
            var song = Field(p.GetType(), "Song");
            if (song == null) return false; // HP.Sim's PlayerPawn has no music state yet
            music.Song = PathOf(song.GetValue(p));
            music.SongSection = ByteOf(Get(p, "SongSection"), 0);
            music.Transition = (MusicTransition)ByteOf(Get(p, "Transition"), 0);
            music.PercentMusicVolume = ByteOf(Get(p, "PercentMusicVolume"), 100);
            music.DontLoop = Get(p, "bDontLoopSong") is bool b && b;
            return true;
        }

        public bool TryReadViewFlash(int slot, out float r, out float g, out float b, out float w)
        {
            r = g = b = 0; w = 1;
            var p = Host.PawnOf(slot);
            var plane = Get(p, "FlashFog");
            if (plane == null) return false;
            var t = plane.GetType();
            float C(string n) => Field(t, n)?.GetValue(plane) is float f ? f : 0f;
            r = C("X"); g = C("Y"); b = C("Z"); w = C("W");
            return true;
        }

        /// <summary>
        /// The subtitle a player's HUD shows now (HPBase.baseHud.curIconMessage while valid: the same text and timing
        /// DrawIconMessages uses), null when none. Read by the modern subtitles option (not the original).
        /// </summary>
        public string ReadSubtitle(int slot) =>
            Get(Host.PawnOf(slot), "myHUD") is HP.Game.HP1.HPBase.baseHud h && h.curIconMessage.valid && !string.IsNullOrEmpty(h.curIconMessage.Message)
                ? h.curIconMessage.Message : null;

        /// <summary>
        /// Not the original (modern option "Speaker names", owner feedback 2026-11-14): the class of the actor that says
        /// the last delivered dialogue line and that line's ID (HPBase.baseNarrator.PresentationTalker: a cut scene's
        /// TALK&lt;n&gt; cast member or the baseChar of a bump/emote line), the latest over all narrators; false when none.
        /// </summary>
        public bool ReadTalker(out string talkerClass, out string dialogId)
        {
            talkerClass = null;
            dialogId = null;
            HP.Game.HP1.HPBase.baseNarrator best = null;
            foreach (var a in World.Actors)
                if (a is HP.Game.HP1.HPBase.baseNarrator n && !n.bDeleteMe && n.PresentationTalkerLine != null &&
                    (best == null || n.PresentationTalkerSerial > best.PresentationTalkerSerial)) best = n;
            if (best == null) return false;
            dialogId = best.PresentationTalkerLine;
            var t = best.PresentationTalker;
            talkerClass = t != null && !t.bDeleteMe ? t.GetType().Name : null;
            return true;
        }

        public bool InCutScene(int slot) => Get(Get(Host.PawnOf(slot), "myHUD"), "bCutSceneMode") is bool b && b;

        // ============================================================================================ spectator (AD1)

        /// <summary>Tests/debug: forces the player-1-only flag (null = read the simulation).</summary>
        public bool? ForcePlayer1OnlySection;

        /// <summary>
        /// M4 AD1 player-1-only section: HP.Sim's World.InSoloSection (LevelInfo.SoloSection, set by the game layer for
        /// spell lessons; SoloSection.cs) — players 2/3 are hidden spectators in the simulation, presentation shows them
        /// player 1's view.
        /// </summary>
        public bool InPlayer1OnlySection() => ForcePlayer1OnlySection ?? World.InSoloSection;

        static int IntOf(object v) => v switch { int i => i, byte b => b, float f => (int)f, _ => 0 };

        /// <summary>
        /// GameSaveInfo fields as HPMenu.HPConsole.SaveSelectedSlot fills them: numBeans/numStars from baseHarry,
        /// numPoints = baseHarry.GetHousePoints… (read as numHousePointsGryffindor, **uncertain** which total the console
        /// stores until the HPConsole port), the level name.
        /// </summary>
        public SaveInfo ReadSaveInfo()
        {
            var p = Host.PawnOf(0);
            var info = new SaveInfo { CurrentLevel = Map };
            if (p == null) return info;
            info.NumBeans = IntOf(Get(p, "numBeans"));
            info.NumStars = IntOf(Get(p, "numStars"));
            info.NumPoints = IntOf(Get(p, "numHousePointsGryffindor"));
            return info;
        }

        // ============================================================================================ level flow

        string _travel, _save;

        public string PendingTravel
        {
            get
            {
                if (_travel != null) return _travel;
                // Engine.LevelInfo.NextURL, set by LevelInfo.ServerTravel (when HP.Sim implements it).
                var url = Get(World.Level, "NextURL") as string;
                return string.IsNullOrEmpty(url) ? null : url;
            }
        }

        public string PendingSave => _save;

        readonly Queue<(int idx, string evt)> _storyBooks = new Queue<(int, string)>();

        /// <summary>
        /// The next story-book interlude the game asked for (HarryPotter.TriggerGotoStoryBook → HPConsole.menuBook
        /// .DoStoryBookInterlude(StoryBookIdx, TriggerToSendWhenDone)); false when none. The host shows the page and calls
        /// <see cref="StoryBookDone"/> when it closes (the session calls it at once when no book can be shown).
        /// </summary>
        public bool TakeStoryBook(out int storyBookIdx, out string eventWhenDone)
        {
            storyBookIdx = 0; eventWhenDone = null;
            if (_storyBooks.Count == 0) return false;
            (storyBookIdx, eventWhenDone) = _storyBooks.Dequeue();
            return true;
        }

        readonly Queue<string> _leagueResults = new Queue<string>();

        /// <summary>
        /// A league match ended (Hub2.QuidditchReferee league mode → FEQuidMatchPage.FinishGame, already applied to the
        /// world's QuidLeague): "gryffScore:opponentScore". The host opens the book on the league page (OpenBook QUIDMATCH).
        /// </summary>
        public bool TakeLeagueResult(out string result)
        {
            result = null;
            if (_leagueResults.Count == 0) return false;
            result = _leagueResults.Dequeue();
            return true;
        }

        /// <summary>Tests: raises a story-book interlude as HarryPotter.TriggerGotoStoryBook does ("StoryBook" custom event).</summary>
        public void RequestStoryBookForTest(int storyBookIdx, string eventWhenDone) => _storyBooks.Enqueue((storyBookIdx, eventWhenDone ?? ""));

        /// <summary>FEStoryBookPage at the end of an interlude: the viewport player triggers the done event (Hp1LevelFlow.StoryBookDone).</summary>
        public void StoryBookDone(string eventWhenDone)
        {
            if (string.IsNullOrEmpty(eventWhenDone) || eventWhenDone == "None") return;
            HP.Game.HP1.Hp1LevelFlow.StoryBookDone(World, new Name(eventWhenDone));
        }
        bool _load;
        public bool PendingLoad => _load;
        public void AcknowledgeLoad() => _load = false;
        /// <summary>Tests/tour: raises a level change as the game's CHANGELEVEL would (ChangeLevel custom event).</summary>
        public void RequestTravelForTest(string url) => _travel = url;
        /// <summary>Tests/tour: raises the game's load request as a dead Harry does (Custom event LoadSelectedSlot).</summary>
        public void RequestLoadForTest() => _load = true;

        // ============================================================================================ cut-scene skip

        /// <summary>
        /// Player <paramref name="slot"/> has no control while player 1 watches a cut scene: player 1 itself, or a co-op
        /// Harry hidden by the cut scene (CoopCutScene) or spectating a player-1-only section, or in cut-scene mode itself.
        /// </summary>
        public bool WatchesCutScene(int slot)
        {
            if (!InCutScene(0)) return false;
            if (slot == 0 || InCutScene(slot) || Host.IsSpectating(slot)) return true;
            return Host.PawnOf(slot) is HP.Game.HP1.HPBase.baseHarry h && h.bCoopCutHidden;
        }

        /// <summary>
        /// Not the original (owner feedback F6, modern option): skips the current line of every playing cut scene with
        /// the original's own HPBase.CutScene.CutSkip (every cast member's wait to 0), which the shipped game never
        /// calls. Host only (the simulation is changed). Returns the number of cut scenes skipped.
        /// </summary>
        public int SkipCutSceneLines() => HP.Game.HP1.CutSceneSkip.SkipLines(World);

        /// <summary>
        /// Not the original (owner 2026-11-13 #6): player 1 is held by a cut scene whose sequence a long hold of the skip
        /// key runs to its end (HP.Game.HP1.CutSceneSkip.SequenceRunning; GameSession.Skip steps it).
        /// </summary>
        public bool CutSceneSequenceRunning => HP.Game.HP1.CutSceneSkip.SequenceRunning(World);
        public int SkipRunMaxTicks => HP.Game.HP1.CutSceneSkip.DefaultMaxTicks;
        public bool ForceFinishSequence() => false;
        public void AcknowledgeTravel() { _travel = null; if (Field(World.Level.GetType(), "NextURL") is FieldInfo f) f.SetValue(World.Level, ""); }
        public void AcknowledgeSave() => _save = null;

        /// <summary>
        /// Custom events the game layer raises for the front end (the original's HPConsole lives outside the level):
        /// "ChangeLevel &lt;url&gt;" (HPConsole.ChangeLevel ← CutScene CHANGELEVEL, TriggerChangeLevel) and "SaveGame"
        /// (HPConsole.SaveSelectedSlot ← savepoint.Touch). Also accepted: "ServerTravel &lt;url&gt;", "Travel &lt;url&gt;".
        /// </summary>
        void ScanCustomEvent(in SimEvent e)
        {
            if (e.Type != "Custom" && e.Type != "Message") return;
            var d = e.Data?.Trim();
            if (string.IsNullOrEmpty(d)) return;
            // "ChangeLevel:<url>" (HP.Game.HP1 CutScene CHANGELEVEL, StoryEngine.ChangeLevelEvent) or "Verb <arg>".
            int sp = d.IndexOfAny(new[] { ':', ' ' });
            string verb = sp > 0 ? d.Substring(0, sp) : d;
            string arg = sp > 0 ? d.Substring(sp + 1).Trim() : "";
            if (e.Type == "Custom" && (verb.Equals("ChangeLevel", StringComparison.OrdinalIgnoreCase) || verb.Equals("ServerTravel", StringComparison.OrdinalIgnoreCase)
                                       || verb.Equals("Travel", StringComparison.OrdinalIgnoreCase)) && arg.Length > 0)
                _travel = arg;
            else if (e.Type == "Custom" && verb.Equals("BroomSkip", StringComparison.OrdinalIgnoreCase) && arg.Length > 0)
            {
                // HP.Game.HP1 Hp1LevelFlow (AD4): "BroomSkip:<skipped>><target>" — the game already redirected the change.
                int gt = arg.LastIndexOf('>');
                _broomSkipped ??= new List<string>();
                _broomSkipped.Add(gt > 0 ? arg.Substring(0, gt) : arg);
            }
            else if (e.Type == "Custom" && verb.Equals(HP.Game.HP1.Hp1LevelFlow.StoryBookEvent, StringComparison.OrdinalIgnoreCase) && arg.Length > 0)
            {
                // HarryPotter.TriggerGotoStoryBook.ProcessTrigger: "StoryBook:<idx>:<done event>" (FEBook.DoStoryBookInterlude).
                int c = arg.IndexOf(':');
                if (int.TryParse(c > 0 ? arg.Substring(0, c) : arg, out int idx))
                    _storyBooks.Enqueue((idx, c > 0 ? arg.Substring(c + 1) : ""));
            }
            else if (e.Type == "Custom" && verb.Equals(HP.Game.HP1.Hub2.QuidditchReferee.LeagueFinishedEvent, StringComparison.OrdinalIgnoreCase))
                _leagueResults.Enqueue(arg); // Hub2.QuidditchReferee.FinishLeagueMatch → FEQuidMatchPage.FinishGame + OpenBook("QUIDMATCH")
            else if (e.Type == "Custom" && verb.Equals("LoadSelectedSlot", StringComparison.OrdinalIgnoreCase))
                _load = true; // HP.Game.HP1 Harry.Damage: a dead Harry → baseConsole.LoadSelectedSlot
            else if (e.Type == "Custom" && (verb.Equals("SaveGame", StringComparison.OrdinalIgnoreCase) || verb.Equals("SaveSelectedSlot", StringComparison.OrdinalIgnoreCase)))
                _save = arg.Length > 0 ? arg : "savepoint";
        }

        /// <summary>
        /// **Not the original (M4 AD4, temporary, one switch):** broom levels (Lev_Tut2, Lev2_RemChase, Lev2_Quid1,
        /// Lev3_Quid2, Lev5_FlyKeys) are skipped until chunks 4.8–4.10: a travel to one continues to the map its own exit
        /// leads to (work\convert\hp1\levels\transitions.csv: Lev_Tut2 → lev_tut3, Lev2_RemChase → Lev2_HogFront_3,
        /// Lev2_Quid1 → lev3_intro, Lev3_Quid2 → Lev4_Sneak, Lev5_FlyKeys → Lev5_chess). The simulation's play-order table
        /// (HP.Game.HP1 Hp1LevelFlow, from Dobby.int) owns this rule (<see cref="ResolveTravelFor"/>); this table (same content) is
        /// the fallback for simulations without it (stub, engine classes only).
        /// </summary>
        public static bool SkipBroomLevels = true;

        static readonly Dictionary<string, string> BroomSkip = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Lev_Tut2"] = "Lev_Tut3", ["Lev2_RemChase"] = "Lev2_HogFront_3", ["Lev2_Quid1"] = "Lev3_Intro",
            ["Lev3_Quid2"] = "Lev4_Sneak", ["Lev5_FlyKeys"] = "Lev5_Chess",
        };

        List<string> _broomSkipped;

        /// <summary>Broom levels the game skipped for the pending level change (null if none), not consumed.</summary>
        public IReadOnlyList<string> PendingBroomSkips => _broomSkipped;

        /// <summary>
        /// The map a travel to <paramref name="map"/> loads and the broom levels skipped on the way: the game's own skip
        /// (HP.Game.HP1 Hp1LevelFlow already redirected the request and announced it with "BroomSkip" events), else the
        /// world's Hp1LevelFlow (a direct Travel call), else the static table.
        /// </summary>
        public string ResolveTravelFor(string map, out List<string> skipped)
        {
            skipped = _broomSkipped;
            _broomSkipped = null;
            if (skipped != null) return map;
            var flow = HP.Game.HP1.Hp1LevelFlow.Of(World);
            if (flow != null)
            {
                if (!SkipBroomLevels) return map;
                var list = new List<string>();
                string r = MapOfUrl(flow.Resolve(map, list));
                skipped = list.Count > 0 ? list : null;
                return string.IsNullOrEmpty(r) ? map : r;
            }
            return ResolveTravel(map, out skipped);
        }

        /// <summary>The map a travel to <paramref name="map"/> really loads; <paramref name="skipped"/> = broom levels passed over (null if none).</summary>
        public static string ResolveTravel(string map, out List<string> skipped)
        {
            skipped = null;
            if (!SkipBroomLevels || string.IsNullOrEmpty(map)) return map;
            for (int guard = 0; guard < 8; guard++)
            {
                string next = BroomSkip.TryGetValue(map, out var n) ? n : null;
                if (string.IsNullOrEmpty(next)) break;
                string shown = map;
                foreach (var k in BroomSkip.Keys) if (string.Equals(k, map, StringComparison.OrdinalIgnoreCase)) shown = k; // "LEV_TUT2" → "Lev_Tut2"
                (skipped ??= new List<string>()).Add(shown);
                map = next;
            }
            return map;
        }

        /// <summary>Map name of a travel URL: "Lev_tut1b.unr?…" → "Lev_tut1b".</summary>
        public static string MapOfUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            string m = url;
            int q = m.IndexOfAny(new[] { '?', '#' });
            if (q >= 0) m = m.Substring(0, q);
            if (m.EndsWith(".unr", StringComparison.OrdinalIgnoreCase)) m = m.Substring(0, m.Length - 4);
            return m.Trim();
        }

        /// <summary>CPF_Travel properties of a script class and its supers (Unreal.Formats registry).</summary>
        List<string> TravelProperties(string className)
        {
            var names = new List<string>();
            if (Registry == null || string.IsNullOrEmpty(className)) return names;
            lock (_contentLock)
            {
                var sc = Registry.FindClass(className);
                if (sc == null) return names;
                foreach (var c in sc.Chain())
                    foreach (var p in c.Properties)
                        if ((p.Flags & PropertyFlagBits.Travel) != 0 && !names.Contains(p.Name)) names.Add(p.Name);
            }
            return names;
        }

        /// <summary>
        /// UE1 keeps a travelling player's `travel` properties (ULevel::GetTravelInfo / GameInfo travel strings) and
        /// sets them on the pawn of the next level. Here: every CPF_Travel property of the pawn's script class that the
        /// C# class has as a field, copied by value (arrays and structs cloned shallowly; actor references are dropped —
        /// they do not survive a level change in UE1 either, except inventory, which HP1's Harry does not travel).
        /// </summary>
        public TravelData CaptureTravel(int slot)
        {
            var p = Host.PawnOf(slot);
            if (p == null) return null;
            var d = new TravelData { FromClass = p.ClassName };
            foreach (var n in TravelProperties(p.ClassName))
            {
                var f = Field(p.GetType(), n);
                if (f == null) continue;
                var v = f.GetValue(p);
                if (v is Actor) continue;
                d.Values[n] = CloneValue(v);
            }
            return d;
        }

        public void ApplyTravel(int slot, TravelData data)
        {
            var p = Host.PawnOf(slot);
            if (p == null || data == null) return;
            foreach (var kv in data.Values)
            {
                var f = Field(p.GetType(), kv.Key);
                if (f == null || f.IsInitOnly) continue;
                var v = CloneValue(kv.Value);
                if (v == null ? f.FieldType.IsValueType : !f.FieldType.IsInstanceOfType(v)) continue;
                f.SetValue(p, v);
            }
            // Engine.Actor.TravelPostAccept (UGameEngine travel: called after the travel properties are set).
            var m = p.GetType().GetMethod("TravelPostAccept", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase, null, Type.EmptyTypes, null);
            try { m?.Invoke(p, null); }
            catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; }
        }

        /// <summary>
        /// HPMenu.FESlotPage.SaveSelectedSlot, before every game save (savepoint, level start): the viewport player's
        /// LifePotions is raised to MaxLifePotions/2 when lower. **Stopgap in the adapter**: the original does this inside
        /// the save call the savepoint makes; once the game layer raises the save request it should apply it itself
        /// (requested), so headless simulations match.
        /// </summary>
        public void ApplySaveTopUp()
        {
            var p = Host.PawnOf(0);
            if (p == null) return;
            var fl = Field(p.GetType(), "LifePotions");
            var fm = Field(p.GetType(), "MaxLifePotions");
            if (fl == null || fm == null || fl.FieldType != typeof(float)) return;
            float max = fm.GetValue(p) is float m ? m : fm.GetValue(p) is int mi ? mi : 0f;
            float half = max / 2f;
            if ((float)fl.GetValue(p) < half) fl.SetValue(p, half);
        }

        static object CloneValue(object v)
        {
            if (v is Array a) return a.Clone();
            return v; // value types and strings are copied by assignment
        }
    }
}
