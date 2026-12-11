using System.Collections.Generic;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// Runs every player's HUD (HP.Game.HP1 HPHud.PostRender through the Engine.Canvas port) once per simulation tick
    /// and keeps the recorded <see cref="CanvasFrame"/> per player slot for <see cref="CanvasView"/> (GameUi).
    ///
    /// Host/offline: the local players' views, plus every slot an online client owns (drawn for the canvas size the
    /// client reported, <see cref="GameSession.RemoteViews"/>; its interface sounds are queued as
    /// <see cref="EventsMessage.HudSound"/> events for that client instead of playing here). Online client: the frames
    /// come from the host's presentation state (<see cref="ApplyRemote"/>); the HUD script never runs on a client.
    ///
    /// Canvas size: **Not the original** (widescreen/high resolution): the original HUD draws in real screen pixels at
    /// whatever resolution runs (Default.ini 640×480); here every view gets a logical canvas <see cref="CanvasHeight"/>
    /// = 480 high and 480 × the view's aspect wide, scaled to the view, so the HUD keeps its 640×480 proportions at any
    /// resolution and the script's SizeX-relative placement anchors right-hand items to the right edge. A 4:3 view gets
    /// exactly the original 640×480 canvas.
    /// </summary>
    public sealed class HudPresenter
    {
        public const int CanvasHeight = 480;
        /// <summary>Canvas width for a remote view whose size the client has not reported yet (4:3).</summary>
        public const int DefaultSizeX = 640;
        public CanvasContent Content;
        public SimAudio Audio;
        /// <summary>Dialogue text on (settings: Subtitles).</summary>
        public bool DialogText = true;
        // Not the original (modern option, owner 2026-11-13): modern subtitles.
        /// <summary>
        /// **Not the original (modern option "Modern subtitles", owner 2026-11-13):** this machine's views get no cut-scene
        /// border and no subtitle in the HUD canvas; GameUi draws the same line (<see cref="SubtitleForView"/>) over the
        /// full view instead. Each machine chooses its own subtitle style.
        /// </summary>
        public bool ModernSubtitles;
        // Not the original (modern option "Speaker names", owner feedback L16).
        /// <summary>
        /// **Not the original (owner feedback L16):** with modern subtitles, each line is prefixed "Name: " when its speaker
        /// is known (<see cref="DialogSpeakers"/>; GameUi tints the name). Null: no names.
        /// </summary>
        public DialogSpeakers SpeakerNames;
        readonly List<string> _playingIds = new List<string>();

        string WithSpeaker(string line, HPSimulation hp1 = null)
        {
            if (SpeakerNames == null || line == null) return line;
            _playingIds.Clear();
            Audio?.PlayingDialogIds(_playingIds);
            // HP1: who the scene gives the last line to (the Weasley twins' IDs name both; owner feedback 2026-11-14).
            string talkerClass = null, talkerLine = null;
            if (hp1 != null) hp1.ReadTalker(out talkerClass, out talkerLine);
            string who = SpeakerNames.SpeakerOfText(line, _playingIds, talkerClass, talkerLine);
            return who != null ? who + ": " + line : line;
        }
        public bool Enabled = true;
        readonly Dictionary<int, string> _subtitles = new Dictionary<int, string>();

        /// <summary>
        /// The subtitle a view shows with modern subtitles (its own player's HUD line, or the followed player's in a
        /// cut-scene follow view); null when none, when subtitles are off or the option is off.
        /// </summary>
        public string SubtitleForView(int viewSlot, int followSlot)
        {
            if (!ModernSubtitles || !DialogText) return null;
            int slot = followSlot >= 0 ? followSlot : viewSlot;
            return slot >= 0 && _subtitles.TryGetValue(slot, out var t) ? t : null;
        }
        readonly Dictionary<int, CanvasFrame> _frames = new Dictionary<int, CanvasFrame>();
        /// <summary>HUD renders since creation (tests; GameUi refreshes its canvases when it changes).</summary>
        public int Renders { get; private set; }
        /// <summary>HUD interface sounds of remote players' views drawn this tick (sent with the tick's events).</summary>
        public readonly List<SimEvent> RemoteSounds = new List<SimEvent>();

        public CanvasFrame FrameOf(int slot) => slot >= 0 && _frames.TryGetValue(slot, out var f) ? f : null;

        /// <summary>The frame a view shows: its own HUD, or (cut-scene follow view) the followed player's HUD drawn for it.</summary>
        public CanvasFrame FrameForView(int viewSlot, int followSlot) =>
            followSlot >= 0 && followSlot != viewSlot ? FollowFrameOf(viewSlot) : FrameOf(viewSlot);

        public CanvasFrame FollowFrameOf(int viewSlot) => _follow.TryGetValue(viewSlot, out var f) ? f : null;

        readonly Dictionary<int, CanvasFrame> _follow = new Dictionary<int, CanvasFrame>();
        readonly HashSet<string> _hp2Errors = new HashSet<string>();

        public void Clear() { _frames.Clear(); _follow.Clear(); _subtitles.Clear(); RemoteSounds.Clear(); }

        public void Render(GameSession s)
        {
            RemoteSounds.Clear();
            _subtitles.Clear();
            // H3.3 part 6: HP3's own HUD items (health portraits, counters, boss bars) on a 600-high canvas per view.
            if (Enabled && s.Sim is Hp3Simulation hud3 && s.Locals != null && Content != null)
            {
                foreach (var p in s.Locals.Players)
                {
                    if (p.Slot < 0 || p.View == null || p.View.Camera == null) continue;
                    var px = p.View.Camera.pixelRect;
                    float aspect = px.height > 0 ? px.width / px.height : 4f / 3f;
                    int sizeX = Mathf.Max(1, Mathf.RoundToInt(Hp3HudRenderer.CanvasHeight * aspect));
                    int follow = s.FollowSlotFor(p.Slot);
                    RenderHp3Slot(hud3, p.Slot, sizeX, follow, !ModernSubtitles, DialogText && !ModernSubtitles);
                    if (ModernSubtitles)
                    {
                        int slot = follow >= 0 ? follow : p.Slot;
                        var line = WithSpeaker(hud3.ReadSubtitle(slot));
                        if (line != null) _subtitles[slot] = line;
                    }
                }
                foreach (int slot in s.RemoteSlots())
                {
                    s.RemoteViews.TryGetValue(slot, out var v);
                    int sizeX = v.SizeX > 0 ? v.SizeX : 800;
                    RenderHp3Slot(hud3, slot, sizeX, s.FollowSlotFor(slot),
                        !v.ModernSubtitles, !v.ModernSubtitles && (v.SizeX <= 0 || v.Subtitles));
                }
                return;
            }
            // Owner feedback L28 (2026-11-14): HP2's own HUD (status icons, challenge score) on the per-view canvas.
            if (Enabled && s.Sim is Hp2Simulation hud2 && s.Locals != null && Content != null)
            {
                foreach (var p in s.Locals.Players)
                {
                    if (p.Slot < 0 || p.View == null || p.View.Camera == null) continue;
                    var px = p.View.Camera.pixelRect;
                    float aspect = px.height > 0 ? px.width / px.height : 4f / 3f;
                    int sizeX = Mathf.Max(1, Mathf.RoundToInt(CanvasHeight * aspect));
                    // Owner feedback L49: the vendor bar's pointer (player 1 trades: VendorManager uses PlayerHarryActor).
                    if (p.Slot == 0) { try { Hp2HudRenderer.UpdateVendorPointer(hud2, 0, px, sizeX); } catch (System.Exception ex) { if (_hp2Errors.Add(ex.Message)) Debug.LogWarning($"[HUD] HP2 vendor pointer: {ex}"); } }
                    RenderHp2Slot(hud2, p.Slot, sizeX, s.FollowSlotFor(p.Slot), !ModernSubtitles, DialogText && !ModernSubtitles);
                }
                foreach (int slot in s.RemoteSlots())
                {
                    s.RemoteViews.TryGetValue(slot, out var v);
                    RenderHp2Slot(hud2, slot, v.SizeX > 0 ? v.SizeX : DefaultSizeX, s.FollowSlotFor(slot),
                        !v.ModernSubtitles, !v.ModernSubtitles && (v.SizeX <= 0 || v.Subtitles));
                }
            }
            if (Enabled && ModernSubtitles && s.Sim is Hp2Simulation hp2 && s.Locals != null)
            {
                // Owner feedback L4 (2026-11-13): HP2's subtitle (CutSceneManager.strText) for the modern subtitle line;
                // Hp2HudOverlay then draws no cinema border and no subtitle of its own.
                foreach (var p in s.Locals.Players)
                {
                    if (p.Slot < 0) continue;
                    int follow = s.FollowSlotFor(p.Slot);
                    int src = follow >= 0 ? follow : p.Slot;
                    var line = WithSpeaker(hp2.ReadSubtitle(src));
                    if (line != null) _subtitles[src] = line;
                }
                return;
            }
            if (!Enabled || !(s.Sim is HPSimulation hp) || Content == null || s.Locals == null) return;
            foreach (var p in s.Locals.Players)
            {
                if (p.Slot < 0 || p.View == null) continue;
                var px = p.View.Camera.pixelRect;
                float aspect = px.height > 0 ? px.width / px.height : 4f / 3f;
                int sizeX = Mathf.Max(1, Mathf.RoundToInt(CanvasHeight * aspect));
                // The follow rule of this tick's state (the view's FollowSlot is refreshed only once per frame).
                int follow = s.FollowSlotFor(p.Slot);
                RenderSlot(hp, p.Slot, sizeX, DialogText && !ModernSubtitles, follow, PlayHudSound, !ModernSubtitles);
                if (ModernSubtitles)
                {
                    int src = follow >= 0 ? follow : p.Slot;
                    var line = WithSpeaker(hp.ReadSubtitle(src), hp);
                    if (line != null) _subtitles[src] = line;
                }
            }
            // Online clients' players (Not the original: UE1 clients ran their own HUD; ours have no simulation).
            foreach (int slot in s.RemoteSlots())
            {
                s.RemoteViews.TryGetValue(slot, out var v);
                int sizeX = v.SizeX > 0 ? v.SizeX : DefaultSizeX;
                bool dialog = !v.ModernSubtitles && (v.SizeX <= 0 || v.Subtitles);
                int captured = slot;
                RenderSlot(hp, slot, sizeX, dialog, s.FollowSlotFor(slot), (snd, vol) =>
                    RemoteSounds.Add(new SimEvent { Type = EventsMessage.HudSound, Slot = captured, Data = snd, Volume = vol, SourcePlayer = captured, ActorId = -1 }),
                    border: !v.ModernSubtitles);
            }
        }

        void RenderHp3Slot(Hp3Simulation sim, int slot, int sizeX, int follow, bool borders, bool dialog)
        {
            bool following = follow >= 0 && follow != slot;
            _frames.Remove(slot);
            _follow.Remove(slot);
            try
            {
                var frame = Hp3HudRenderer.Render(sim, following ? follow : slot, sizeX, Content, borders, dialog);
                if (frame == null) return;
                (following ? _follow : _frames)[slot] = frame;
                Renders++;
            }
            catch (System.Exception ex)
            {
                if (_hp2Errors.Add(ex.Message)) Debug.LogWarning($"[HUD] HP3 HUD: {ex}");
            }
        }

        void RenderHp2Slot(Hp2Simulation sim, int slot, int sizeX, int follow, bool borders, bool dialog)
        {
            bool following = follow >= 0 && follow != slot;
            _frames.Remove(slot);
            _follow.Remove(slot);
            try
            {
                var frame = Hp2HudRenderer.Render(sim, following ? follow : slot, sizeX, CanvasHeight, Content, borders, dialog, slot);
                if (frame == null) return;
                (following ? _follow : _frames)[slot] = frame;
                Renders++;
            }
            catch (System.Exception ex)
            {
                if (_hp2Errors.Add(ex.Message)) Debug.LogWarning($"[HUD] HP2 HUD: {ex}");
            }
        }

        void RenderSlot(HPSimulation hp, int slot, int sizeX, bool dialog, int follow, System.Action<string, float> sound, bool border = true)
        {
            var f = hp.RenderHud(slot, sizeX, CanvasHeight, Content, dialog, sound, -1, border);
            if (f != null) { _frames[slot] = f; Renders++; }
            else _frames.Remove(slot);
            if (follow >= 0 && follow != slot)
            {
                var ff = hp.RenderHud(follow, sizeX, CanvasHeight, Content, dialog, null, slot, border);
                if (ff != null) _follow[slot] = ff; else _follow.Remove(slot);
            }
            else _follow.Remove(slot);
        }

        /// <summary>Online client: takes the host's canvases for this machine's views from the selected presentation frame.</summary>
        public void ApplyRemote(RemotePresentation rp, IEnumerable<int> slots)
        {
            _subtitles.Clear();
            if (ModernSubtitles && DialogText)
                for (int slot = 0; slot < rp.Current.Slots.Length; slot++)
                {
                    string line = rp.Current.Slots[slot].Subtitle;
                    if (!string.IsNullOrEmpty(line)) _subtitles[slot] = WithSpeaker(line);
                }
            foreach (int slot in slots)
            {
                if (slot < 0) continue;
                var f = rp.Hud(slot);
                if (f != null) _frames[slot] = f; else _frames.Remove(slot);
                var ff = rp.FollowHud(slot);
                if (ff != null) _follow[slot] = ff; else _follow.Remove(slot);
            }
            Renders++;
        }

        void PlayHudSound(string sound, float volume) => Audio?.PlayInterfaceSound(sound, volume);
    }
}
