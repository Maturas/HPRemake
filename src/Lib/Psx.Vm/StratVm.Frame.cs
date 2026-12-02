using System;
using Psx.Formats.Strat;
using Psx.Formats.Wad;

namespace Psx.Vm
{
    public sealed partial class StratVm
    {
        /// <summary>P1.2: the sound driver model (always present; silent unless <see cref="PsxSound.Out"/> is set).</summary>
        public PsxSound Sound { get; private set; }
        /// <summary>P1.2: level text, dialogue boxes, HUD text draws.</summary>
        public PsxTextSystem Text { get; private set; }
        /// <summary>P1.2: HP2's per-map flag table (4-byte records), captured by <see cref="Hp2Layout.Apply"/>.</summary>
        public byte[] Hp2FlagTable;

        /// <summary>GTE projection distance H (!0x78E8C): !0x13AB8(n) = 410 * n &gt;&gt; 8 (410 = !0x78E3C from !0x13ADC(0x200, 0x19A)).</summary>
        public const uint ProjH = 0x80078E8C;

        void InitP12()
        {
            Sound = new PsxSound(this);
            Text = new PsxTextSystem(this);
            P12Ops.Register(this);
            SetProjection(0xA0);
        }

        /// <summary>!0x13AB8: H = 0x19A * n &gt;&gt; 8. The GTE projects into a 512 x 410 virtual screen (OFX 256, OFY 205) whose y
        /// the 2D layer scales by 0.625 to the 256-line frame (!0x40AE0), i.e. tan(half fov) = 256 / H across, 205 / H down.</summary>
        public void SetProjection(int n) => Ram.W32(ProjH, 0x19A * (n & 0xFFFF) >> 8);

        /// <summary>P1.2: everything the level needs besides XSPD: sound tables, text, font (call after <see cref="LoadLevel"/>).</summary>
        public void LoadLevelExtras(WadFile w, byte[] languageBin, int language = 0)
        {
            Sound.Load(w);
            Text.Load(w, languageBin, language);
            Visibility = new PsxPortals(this);
            Visibility.Load(w, w.Level);
        }

        /// <summary>P1.3 round 8: the engine's world visibility, run headless each frame for <see cref="MarkDrawn"/>.</summary>
        public PsxPortals Visibility { get; private set; }
        /// <summary>P1.3 round 8: mark the strats the object draw would not draw (see <see cref="MarkDrawn"/>); HP1 only for
        /// now (HP2's object draw was not compared).</summary>
        public bool DrawSleep = true;

        /// <summary>
        /// P1.3 round 8: the strat flags of the object draw !0x1F6AC, which runs after the ticks every frame. Each strat
        /// gets +0xA0 0x800 ("not drawn"); one whose cell (!0x7B5FC) has another zone id than the camera strat's cell gets
        /// 0x8800; one in a cell the world draw stamped this frame (!0x7D360) is drawn and both bits are cleared. The next
        /// frame's tick (!0x35CD0) and collision pass skip a strat with 0x18000 (0x10000 = "sleeps when not drawn", set by
        /// op 0x2F) or 0x880. Without this a teacher left behind kept running: HP1 T1L3M001's Quirrell restarts his lesson
        /// once Harry is more than 4096 units away (Level jump +0x12F764) and its cut scene pulled Harry back out of the
        /// test chamber.
        /// // Not the original: the frustum test of the draw (!0x23140, +0xA0 0x8000 for a stamped cell outside the view)
        /// // is not applied (such strats count as drawn); the first draw list's position +0x78 is taken as +0x34; levels
        /// // without portals (TROP) are not marked.
        /// </summary>
        void MarkDrawn()
        {
            var vis = Visibility;
            if (!DrawSleep || vis == null || !vis.Active || Game.Game != PsxGame.HP1) return;
            if (!PsxPad.CameraView(this, out int ex, out int ey, out int ez, out int pitch, out int yaw)) return;
            vis.Update(ex, ey, ez, pitch, yaw, Ram.S32(ProjH));
            foreach (var s in LiveStrats())
            {
                uint a0 = Ram.U32(s + 0xA0) | 0x800;
                int x = Ram.S32(s + 0x34), z = Ram.S32(s + 0x3C);
                if (vis.Bypassed) a0 &= 0xFFFF77FF;
                else if (vis.ZoneIdAt(x, z) != vis.CameraZoneId) a0 |= 0x8800;
                else if (vis.ObjectVisible(x, z)) a0 &= 0xFFFF77FF;
                Ram.W32(s + 0xA0, a0);
            }
        }

        /// <summary>
        /// One game frame of the mode-3 loop (!0x27028) at one logic tick per frame: the dialogue boxes and their text
        /// draws (!0x53568, before the ticks, with !0x7BA6C = ticks of the previous frame = 1), the strat tick (!0x35CD0),
        /// the per-object update's light pick (!0x364E8), then the per-strat sound update (!0x369F0).
        /// The pad must already be applied (<see cref="PsxPad.Apply"/>); the previous pad word goes to !0x78E14.
        /// </summary>
        /// <summary>!0x781D0: 1 when no screen transition (!0x2A2C8) is running; var 0x65 reads it (doors, cut scenes wait for it).</summary>
        public const uint TransitionDone = 0x800781D0;
        // fade state: !0x781D4 value, !0x781D8 step, direction (+1 out to black, -1 in from black), callback active
        int _fadeValue = -1, _fadeStep, _fadeDir;
        bool _fadeActive;

        /// <summary>
        /// P1.3 (p1next): the screen fade the transition draws this frame (!0x284F4): -1 none, 0..255 subtracted from the
        /// screen (a full-screen 512x256 monochrome rectangle, semi-transparency mode 2 "B - F", tpage 0x148), 256 = solid
        /// black (an opaque black rectangle once the value reaches 0x100).
        /// </summary>
        public int FadeDarken => !_fadeActive || _fadeValue < 0 || FadeShape != PsxWipeShape.Fade ? -1 : _fadeValue >= 0x100 ? 256 : _fadeValue;

        /// <summary>
        /// P1.3 (p1next): !0x2A2C8 starts screen transition <paramref name="kind"/>: the flag !0x781D0 goes to 0 and the
        /// per-frame callback (!0x789CC) runs the fade. Fade-outs (kinds 1, 7, 8, 0xC ..., !0x2879C / !0x28804) add the
        /// step (0x20, or 3 for the slow kinds 7/8/0xC) while the flag is 0 until the value passes 0x100 + 2 * step, then
        /// set the flag and keep drawing black; fade-ins (kinds 2, 4, !0x2A230; 3/0xA/0xE/0x10) start at 0x12F/0x14F and
        /// subtract the step until -2 * step, then set the flag and remove the callback (!0x28740).
        /// P1.3 round 6 (p1more): the wipe shapes are drawn (<see cref="FadeShape"/>, <see cref="PsxWipe"/>) and the kinds
        /// follow each game's own switch (HP1 !0x2A2C8, HP2 !0x2B534; the numbering differs):
        /// HP1: 1/3 fade out, 7/8 slow fade out (step 3), 0xC slow fade out whose flag is set at 0x80 (!0x2886C), 2/4 fade
        /// in, 9/0xB iris out (!0x288B0 / !0x28C9C), 0xA iris in (!0x29088), 0xD/0xE arch out/in (!0x29AE0), 0xF/0x10 bolt
        /// out/in (!0x2945C). HP2: 1/3 fade out, 7 slow fade out, 2/4 fade in, 8/0xA iris out (!0x29AC0 / !0x29EAC), 9 iris
        /// in (!0x2A298), 0xB/0xC arch out/in (!0x2ACF0), 0xD/0xE bolt out/in (!0x2A66C), 0xF out with nothing drawn
        /// (!0x29A68). (Kind 3 was taken as a fade-in before; it is a fade-out in both games.)
        /// // Not the original: kinds 5 and 6 (no case in either switch: the flag is cleared and the previous callback
        /// // stays) run as a fade-out; HP2 kind 0x10 (!0x2B490, not decompiled) as a plain fade-in from 0x12F (uncertain).
        /// </summary>
        public void StartTransition(int kind = 1)
        {
            Ram.W32(TransitionDone, 0);
            Ram.W32(0x800789CC, 1);   // "a transition callback is set" (the native stores the function pointer)
            _fadeActive = true;
            _fadeHalfFlag = false;
            FadeShape = PsxWipeShape.Fade;
            void Out(int step, PsxWipeShape sh) { _fadeDir = 1; _fadeValue = 0; _fadeStep = step; FadeShape = sh; }
            void In(int from, PsxWipeShape sh) { _fadeDir = -1; _fadeValue = from; _fadeStep = 0x20; FadeShape = sh; }
            if (kind == 0) { _fadeDir = 0; _fadeValue = 0xFF; Ram.W32(TransitionDone, 1); return; }   // !0x28778: black at once, flag set
            if (Game.Game == PsxGame.HP2)
                switch (kind)
                {
                    case 2: case 4: In(0x12F, PsxWipeShape.Fade); break;
                    case 7: Out(3, PsxWipeShape.Fade); break;
                    case 8: case 0xA: Out(0x20, PsxWipeShape.Iris); break;
                    case 9: In(0x14F, PsxWipeShape.Iris); break;
                    case 0xB: Out(0x20, PsxWipeShape.Arch); break;
                    case 0xC: In(0x14F, PsxWipeShape.Arch); break;
                    case 0xD: Out(0x20, PsxWipeShape.Bolt); break;
                    case 0xE: In(0x14F, PsxWipeShape.Bolt); break;
                    case 0xF: Out(0x20, PsxWipeShape.None); break;
                    case 0x10: In(0x12F, PsxWipeShape.Fade); break;
                    default: Out(0x20, PsxWipeShape.Fade); break;
                }
            else
                switch (kind)
                {
                    case 2: case 4: In(0x12F, PsxWipeShape.Fade); break;
                    case 7: case 8: Out(3, PsxWipeShape.Fade); break;
                    case 0xC: Out(3, PsxWipeShape.Fade); _fadeHalfFlag = true; break;
                    case 9: case 0xB: Out(0x20, PsxWipeShape.Iris); break;
                    case 0xA: In(0x14F, PsxWipeShape.Iris); break;
                    case 0xD: Out(0x20, PsxWipeShape.Arch); break;
                    case 0xE: In(0x14F, PsxWipeShape.Arch); break;
                    case 0xF: Out(0x20, PsxWipeShape.Bolt); break;
                    case 0x10: In(0x14F, PsxWipeShape.Bolt); break;
                    default: Out(0x20, PsxWipeShape.Fade); break;
                }
        }

        bool _fadeHalfFlag;

        /// <summary>P1.3 round 6: the shape the running transition draws (<see cref="PsxWipe"/>).</summary>
        public PsxWipeShape FadeShape { get; private set; }

        /// <summary>P1.3 round 6: the raw transition value (!0x781D4) while a transition draws, else -1.</summary>
        public int FadeValue => _fadeActive ? _fadeValue : -1;

        /// <summary>The per-frame transition callback (!0x789CC) after the draw of this frame's value.</summary>
        void FadeFrame()
        {
            if (!_fadeActive) return;
            if (_fadeDir > 0 && _fadeHalfFlag)
            {
                _fadeValue += _fadeStep;                                    // HP1 !0x2886C (kind 0xC): always adds,
                if (_fadeValue > 0x80) Ram.W32(TransitionDone, 1);         // the flag is set half way
            }
            else if (_fadeDir > 0)
            {
                if (Ram.U32(TransitionDone) == 0) _fadeValue += _fadeStep;
                if (_fadeValue > _fadeStep * 2 + 0x100) Ram.W32(TransitionDone, 1);   // !0x28760: flag only, keeps drawing black
            }
            else if (_fadeDir < 0)
            {
                _fadeValue -= _fadeStep;
                if (_fadeValue <= _fadeStep * -2) { Ram.W32(TransitionDone, 1); Ram.W32(0x800789CC, 0); _fadeActive = false; _fadeValue = -1; }   // !0x28740
            }
        }

        bool _levelFadeStarted;

        public void Frame()
        {
            // P1.3 (p1next): a level opens with a fade from black (uncertain: the load path's !0x2A2C8 kind was not read; kind 2 assumed)
            if (Tick == 0 && !_levelFadeStarted) { _levelFadeStarted = true; StartTransition(2); }
            FadeFrame();
            Text.Draws.Clear();
            Ram.W32(0x8007BA6C, 1);
            Text.Frame();
            PadEdges();
            TickAll();
            CollisionPass();
            PickLights();
            Sound.Frame(1.0 / TickHz);
            MarkDrawn();
        }

        /// <summary>
        /// P1.3 (p1next): !0x13A64, run before every tick: the pad edges the strats test for "just pressed" (var 0x41,
        /// !0x78E08) and "just released" (var 0x40, !0x78E04) from the held word !0x78E10 and the previous one !0x78E14;
        /// once per frame also the second word's edges (!0x78DE0 from !0x78E28 / !0x78E24). Without them no action button
        /// (Square: open doors, talk, pick up; Cross on release ...) ever registered.
        /// </summary>
        void PadEdges()
        {
            uint held = Ram.U32(0x80078E10), prev = Ram.U32(0x80078E14);
            Ram.W32(0x80078E08, ~prev & held);
            Ram.W32(0x80078E04, prev & ~held);
            Ram.W32(0x80078E14, held);
            Ram.W32(0x80078DE0, ~Ram.U32(0x80078E24) & Ram.U32(0x80078E28));
            Ram.W32(0x80078E24, Ram.U32(0x80078E28));
        }

        /// <summary>When false the per-tick collision pass (!0x35FA8) is skipped (P1.2 behaviour; tests comparing old traces).</summary>
        public bool NativeCollision = true;

        static bool Active(uint a0) => (a0 & 0x18000) != 0x18000 && (a0 & 0x880) != 0x880;

        /// <summary>
        /// P1.3 (p1next): !0x35FA8, the collision pass the mode-3 loop runs after every strat tick. For each running strat
        /// (same visibility and run-mask filter as the tick) it clears the per-tick contact bits (+0xA0 0x3000000, +0x9C
        /// 0xC00000); a strat with +0x9C bit 0x40000 gets the wall push (!0x44068, twice for the camera strat while it
        /// still touches a wall) and one with bit 0x8000 the ground/ceiling probe (!0x42CC8). Then each strat standing on
        /// an object floor (sub +6 bit 2) marks that object (+0xA0 0x1000000, 0x3000000 with +0x9C 0x800) and, when it
        /// carries riders (+0xA0 bit 2), is carried by it: moved by the object's step and turned with it.
        /// Without this pass no strat ever collided with walls or found the floor except where a script ran op 0xC0/0x1B6.
        /// The strat-to-strat sphere contacts run between the two loops (<see cref="Contacts"/>).
        /// </summary>
        void CollisionPass()
        {
            if (!NativeCollision) return;
            var r = Ram;
            uint mask = r.U32(0x8007D3F4);
            for (uint s = r.U32(ListHead); s != 0; s = r.U32(s + 0xC))
            {
                uint a0 = r.U32(s + 0xA0);
                r.W32(s + 0xA0, a0 & 0xFCFFFFFF);
                r.W32(s + 0x9C, r.U32(s + 0x9C) & 0xFF3FFFFF);
                uint m = r.U32(s + 0xA4);
                uint f = r.U32(s + 0x9C);
                if (!Active(a0) || !(mask == 0 || (mask & m) != 0 || m == 0) || (f & 0x48000) == 0) continue;
                uint e4 = r.U32(s + 0xE4);
                if (e4 == 0) continue;   // Not the original: the native would write through a null sub-struct
                r.W16(e4 + 6, (short)(r.U16(e4 + 6) & 0xFFF3));
                if ((f & 0x40000) != 0)
                {
                    MoveOps.Walls(this, s);
                    if (s == ObjB && r.S16(e4 + 0x24) != -1) MoveOps.Walls(this, s);
                }
                if ((r.U32(s + 0x9C) & 0x8000) != 0) MoveOps.Probe(this, s);
            }
            Contacts();   // !0x34EB0 (pairs) + !0x45B64
            for (uint s = r.U32(ListHead); s != 0; s = r.U32(s + 0xC))
            {
                uint a0 = r.U32(s + 0xA0), f = r.U32(s + 0x9C), m = r.U32(s + 0xA4), e4 = r.U32(s + 0xE4);
                if (!Active(a0) || !(mask == 0 || (mask & m) != 0 || m == 0) || (f & 0x48000) == 0 || e4 == 0) continue;
                if ((r.U16(e4 + 6) & 2) == 0) continue;
                uint o = r.U32(0x8007A4AC) + (uint)(r.U16(e4 + 8) * 0x16C);
                uint oa = r.U32(o + 0xA0);
                r.W32(o + 0xA0, oa | 0x1000000);
                if ((f & 0x800) != 0) r.W32(o + 0xA0, oa | 0x3000000);
                if ((a0 & 2) == 0) continue;
                uint of = r.U32(o + 0x9C);
                r.W32(o + 0x9C, of | 0x400000);
                if ((f & 0x800) != 0) r.W32(o + 0x9C, of | 0xC00000);
                if ((f & 0x40000) != 0) r.W32(o + 0xA0, r.U32(o + 0xA0) | 0x40);
                // ride: move by the object's step since its previous pose
                r.W32(s + 0x34, r.S32(s + 0x34) + (r.S32(o + 0x34) - r.S32(o + 0x54)));
                r.W32(s + 0x38, r.S32(s + 0x38) + (r.S32(o + 0x38) - r.S32(o + 0x58)));
                int z = r.S32(s + 0x3C) + (r.S32(o + 0x3C) - r.S32(o + 0x5C));
                r.W32(s + 0x3C, z);
                if (r.S32(o + 0x28) == r.S32(o + 0x48)) continue;
                // the object turned: rotate the rider about it (undo the previous yaw, apply the new one)
                int prev = r.S32(o + 0x48) * -0x10 >> 0x10;
                int dx = r.S32(s + 0x34) - r.S32(o + 0x34), dz = z - r.S32(o + 0x3C);
                // !0x5FC78 = sin, !0x5FBD8 = cos
                int a6 = dz * Sin(prev) + dx * Sin(prev + 0x400) >> 12;
                int a9 = dz * Sin(prev + 0x400) - dx * Sin(prev) >> 12;
                int now = (r.S32(o + 0x28) << 4) >> 0x10;
                r.W32(s + 0x34, r.S32(o + 0x34) + (a9 * Sin(now) + a6 * Sin(now + 0x400) >> 12));
                r.W32(s + 0x3C, r.S32(o + 0x3C) + (a9 * Sin(now + 0x400) - a6 * Sin(now) >> 12));
                r.W32(s + 0x54, r.S32(s + 0x54) + r.S32(s + 0x34) >> 1);
                r.W32(s + 0x58, r.S32(s + 0x58) + r.S32(s + 0x38) >> 1);
                r.W32(s + 0x28, (r.S32(s + 0x28) + (r.S32(o + 0x28) - r.S32(o + 0x48))) & 0xFFFFFF);
                r.W32(s + 0x5C, r.S32(s + 0x5C) + r.S32(s + 0x3C) >> 1);
            }
        }

        /// <summary>
        /// !0x364E8 (light part): a strat with a model that moved keeps up to two map lights (+0x156/+0x157) whose range
        /// box (!0x34D24: inner radius +0x14 + ((flags &amp; 1) + 2) &lt;&lt; ((flags &gt;&gt; 1) + 8)) holds it; a lost light is
        /// replaced by the first other light in range. // Not the original: the grid path (!0x36FA4, per-cell light
        /// lists at !0x79174) is not ported; the scan over all lights is used for every map.
        /// </summary>
        void PickLights()
        {
            var x = Level;
            for (uint s = Ram.U32(ListHead); s != 0; s = Ram.U32(s + 0xC))
            {
                uint a0 = Ram.U32(s + 0xA0);
                if ((a0 & 0x18000) == 0x18000 || (a0 & 0x880) == 0x880) continue;
                // P1.3 (p1next): the rest of !0x364E8: the rotation matrix, then the previous pose (+0x44..+0x60 = +0x24..+0x40),
                // which the wall push, the riding carry and the scripts (vars 7..12) read as "where it was last tick".
                UpdateMatrix(s);
                bool moved = Ram.S32(s + 0x34) != Ram.S32(s + 0x54) || Ram.S32(s + 0x38) != Ram.S32(s + 0x58) || Ram.S32(s + 0x3C) != Ram.S32(s + 0x5C);
                if (x != null && x.LightCount != 0 && Ram.U32(s + 0xC8) != 0 && moved) PickLightsOf(s, x);
                for (uint k = 0; k < 8; k++) Ram.W32(s + 0x44 + k * 4, Ram.U32(s + 0x24 + k * 4));
            }
        }

        void PickLightsOf(uint s, Psx.Formats.Wad.Xspd x)
        {
            {
                for (int k = 0; k < 2; k++)
                {
                    int cur = Ram.U8(s + 0x156 + (uint)k);
                    if (cur != 0xFF && LightInRange(s, cur)) continue;
                    Ram.W8(s + 0x156 + (uint)k, 0xFF);
                    int other = Ram.U8(s + 0x156 + (uint)(k ^ 1));
                    for (int l = 0; l < x.LightCount; l++)
                        if (l != other && LightInRange(s, l)) { Ram.W8(s + 0x156 + (uint)k, (byte)l); break; }
                }
            }
        }

        /// <summary>RAM address of map light <paramref name="i"/> (32-byte records).</summary>
        public uint LightAddr(int i) => AddrOfWadOffset(Level.LightsOffset) + (uint)(i * 32);

        /// <summary>!0x34D24: outer range of a light (cube test).</summary>
        public int LightRange(uint l) => (((Ram.S32(l + 0x18) & 1) + 2) << ((Ram.S32(l + 0x18) >> 1) + 8 & 31)) + Ram.S32(l + 0x14);

        bool LightInRange(uint s, int i)
        {
            uint l = LightAddr(i);
            int range = LightRange(l);
            for (uint k = 0; k < 3; k++)
            {
                int d = Ram.S32(s + 0x34 + k * 4) - Ram.S32(l + k * 4);
                if (d > range || d < -range) return false;
            }
            return true;
        }
    }
}
