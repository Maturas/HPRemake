using System;
using System.Collections.Generic;
using Psx.Formats;
using Psx.Formats.Strat;
using Psx.Formats.Wad;

namespace Psx.Vm
{
    /// <summary>
    /// Strat struct field offsets, from the spawn routine EURO1.GAM!0x346B0 (HP1), the var tables !0x3C560 / !0x3C8F0
    /// and the handlers. Every strat lives in <see cref="PsxRam"/> at a native-like address.
    /// </summary>
    public static class StratField
    {
        public const uint Pc = 0x00, Sp = 0x04, Locals = 0x08, Next = 0x0C, Prev = 0x10;
        /// <summary>Path/reference slots copied from the spawner (actor record +0x34/+0x38 for map actors).</summary>
        public const uint Ref14 = 0x14, Ref18 = 0x18, Ref1C = 0x1C, Name = 0x20;
        public const uint RotX = 0x24, RotY = 0x28, RotZ = 0x2C, PosX = 0x34, PosY = 0x38, PosZ = 0x3C;
        /// <summary>Vars 7-9 (+0x54..): the spawn copies the position here; the movers use it as the previous position / velocity.</summary>
        public const uint VelX = 0x54, VelY = 0x58, VelZ = 0x5C;
        /// <summary>GTE rotation matrix (3x3 s16, 4096 = 1.0) built from the rotation by !0x34528.</summary>
        public const uint Matrix = 0x64;
        public const uint SavedRot = 0x84, SavedPos = 0x90;
        public const uint Flags = 0x9C, FlagsA0 = 0xA0, Mask = 0xA4, Triggers = 0xA8, Wait = 0xAC, TriggerCount = 0xAE;
        public const uint Model = 0xC8, Scale = 0xD0, Parent = 0xD8, Child = 0xDC, RefE0 = 0xE0, Sub = 0xE4;
        public const uint Extra = 0x118, Anim = 0x138, AnimFrame = 0x13C, AnimSpeed = 0x140, AnimFrac = 0x142, AnimBlend = 0x144;
        /// <summary>Flags (+0x9C) bits used by the interpreter loop: 2 = yield this tick, 4 = end requested, 0x10 = halted.</summary>
        public const uint FYield = 2, FEnd = 4, FHalted = 0x10;
        /// <summary>Size of the native strat struct (highest field written by !0x346B0 is +0x168).</summary>
        public const int Size = 0x16C;
    }

    public delegate void BaseOp(StratVm vm, uint strat, int arg);
    public delegate void ExtOp(StratVm vm, uint strat);

    /// <summary>
    /// Strat VM for HP1/HP2 PS1. The interpreter loop is EURO1.GAM!0x36EC4 (HP1) / !0x3C1B0 (HP2): clear the yield
    /// flag; if the wait counter (+0xAC) is non-zero, decrement it and return; otherwise fetch words (op = w &amp; 0xFFFF,
    /// arg = (s32)w &gt;&gt; 16) and dispatch base (op &lt; 0x45, handler(strat, arg)) or extended (handler(strat)) ops
    /// until a handler sets yield (2) or halted (0x10). Logic ticks at a fixed 25 Hz (<see cref="VmClock"/>).
    /// P1.1: strats are allocated and linked as in !0x346B0 (two lists: full strats at !0x78A34, light strats at
    /// !0x78A3C), map actors spawn as in !0x36B5C, a tick is !0x35CD0 (anim advance !0x3534C, triggers !0x358BC, run,
    /// ended strats freed by !0x3515C).
    /// </summary>
    public sealed partial class StratVm
    {
        public const int TickHz = 25;

        public readonly StratGame Game;
        public readonly PsxRam Ram = new PsxRam();
        public readonly BaseOp[] Base = new BaseOp[Opcodes.ExtFirst];
        public readonly ExtOp[] Ext;
        /// <summary>Executed instruction count per opcode (all ops) and hits of unported opcodes.</summary>
        public readonly Dictionary<int, long> Executed = new Dictionary<int, long>(), Missing = new Dictionary<int, long>();
        /// <summary>Strat variable numbers without a ported mapping, with hit counts.</summary>
        public readonly Dictionary<int, long> MissingVars = new Dictionary<int, long>();
        /// <summary>Unported opcode -> first strat name / pc that hit it (for the worklist).</summary>
        public readonly Dictionary<int, string> MissingWhere = new Dictionary<int, string>();
        /// <summary>Addresses rewritten by push_dataptr (op 0xB1 -> 0x45) on first use: the self-modification log.</summary>
        public readonly List<uint> SelfModified = new List<uint>();
        /// <summary>Every strat ever allocated (struct addresses; slots are reused after a strat ends, as in the original).</summary>
        public readonly List<uint> Strats = new List<uint>();
        public long Tick { get; private set; }
        public uint XspdBase { get; private set; }
        public int XspdOffsetInWad { get; private set; }
        public Xspd Level { get; private set; }
        /// <summary>Native services behind opcodes (pad, collision, sound, camera ...). Null members fall back to no-ops.</summary>
        public IPsxHost Host;
        /// <summary>Rand state: PS1 BIOS rand (A0h:2Fh) LCG. Which BIOS function !0x5D1D8 calls is uncertain (its A0 index was not read).</summary>
        public uint RandState = 0x24040001;
        /// <summary>When true an unported opcode halts the strat (P1.0 behaviour); when false it is skipped (counted, stack untouched).</summary>
        public bool HaltOnUnported = true;

        // RAM layout (ours): executable at its load address, XSPD at 1 MB, strat structs at 2.5 MB, strat heap above,
        // all below 4 MB: strats encode pointers as addr << 10 (ops 0x1AD / 0x1AF / 0x1B0 shift them back), which only
        // round-trips for RAM offsets under 4 MB (the PS1 has 2 MB).
        public const uint ExeBase = 0x80010000, XspdAddr = 0x80100000, PoolAddr = 0x80280000, HeapAddr = 0x802C0000, HeapEnd = 0x80400000;
        public const uint StructStride = 0x16C;
        // Native list heads / counters (HP1 addresses; the ops manipulate them directly)
        /// <summary>Main strat list head. P1.2: the VM keeps engine state at the HP1 addresses for both games (HP2's own
        /// is !0x7DCBC; see <see cref="Hp2Layout"/>).</summary>
        public uint ListHead => 0x80078A34u;
        uint _nextStruct = PoolAddr, _heapTop = HeapAddr;
        readonly Dictionary<int, Stack<uint>> _freeHeap = new Dictionary<int, Stack<uint>>();
        readonly Dictionary<uint, int> _heapSize = new Dictionary<uint, int>();
        readonly Stack<uint> _freeFull = new Stack<uint>(), _freeLight = new Stack<uint>();
        readonly HashSet<uint> _light = new HashSet<uint>();
        uint _cursor;
        /// <summary>Light-strat list head (!0x78A3C), kept in RAM because ops walk it.</summary>
        uint _lightHead { get => Ram.U32(0x80078A3C); set => Ram.W32(0x80078A3C, value); }

        public StratVm(StratGame game, byte[] exe = null)
        {
            Game = game;
            Ext = new ExtOp[game.ExtOpCount];
            if (exe != null)
            {
                // PS-X EXE: 0x800 header, then text+data at the load address (t_addr, header +0x18)
                int len = Math.Min(exe.Length - 0x800, (int)(XspdAddr - ExeBase));
                Ram.Load(Bin.U32(exe, 0x18) | PsxRam.Kseg0, exe, 0x800, len);
            }
            CoreOps.Register(this);
            ObjOps.Register(this);
            GameOps.Register(this);
            MoveOps.Register(this);
            MiscOps.Register(this);
            MiscOps2.Register(this);
            MiscOps3.Register(this);
            MiscOps4.Register(this);
            if (game.Game == PsxGame.HP2 && exe != null) Hp2Layout.Apply(this);
            InitP12();
            Ram.W32(0x8007A4AC, PoolAddr);   // !0x7A4AC strat struct array base (struct index = (s - base) / 0x16C)
        }

        public uint GlobalAddr(int n) => (Game.GlobalBase | PsxRam.Kseg0) + (uint)(n * 4);
        public int Global(int n) => Ram.S32(GlobalAddr(n));
        public void SetGlobal(int n, int v) => Ram.W32(GlobalAddr(n), v);

        /// <summary>Native object reference slots: objA = player (!0x78A1C), objB = camera (!0x78A28), objC (!0x78A30), objD (!0x78A24), objE (!0x78A2C).</summary>
        public uint ObjA => Ram.U32(0x80078A1C);
        public uint ObjB => Ram.U32(0x80078A28);

        /// <summary>Copies the WAD's XSPD chunk into RAM and sets the data-base word push_dataptr adds (HP1 _DAT_0007b528).</summary>
        public void LoadLevel(Xspd x)
        {
            if (x.Size > (int)(PoolAddr - XspdAddr)) throw new InvalidOperationException("XSPD too large for the VM RAM layout");
            Ram.Load(XspdAddr, x.D, x.Offset, x.Size);
            XspdBase = XspdAddr;
            XspdOffsetInWad = x.Offset;
            Level = x;
            Ram.W32(Game.DataBaseVar | PsxRam.Kseg0, XspdAddr);
            LevelReloc.Apply(this, x);
        }

        /// <summary>RAM address of a WAD file offset inside the loaded XSPD chunk.</summary>
        public uint AddrOfWadOffset(int wadOffset) => XspdBase + (uint)(wadOffset - XspdOffsetInWad);
        public int WadOffsetOfAddr(uint a) => (int)(a - XspdBase) + XspdOffsetInWad;

        // ---------------------------------------------------------------- allocation
        /// <summary>
        /// Strat heap (locals, stack, trigger table, extra words). // Not the original (P1.1): the native allocator
        /// !0x42858 / free !0x4275C is replaced by a size-bucketed free list over a bump region; blocks are zeroed
        /// like !0x42A00 does.
        /// </summary>
        public uint HeapAlloc(int words)
        {
            int bytes = Math.Max(4, words * 4);
            uint a;
            if (_freeHeap.TryGetValue(bytes, out var st) && st.Count > 0) a = st.Pop();
            else
            {
                if (_heapTop + bytes > HeapEnd) throw new InvalidOperationException("strat heap exhausted");
                a = _heapTop; _heapTop += (uint)bytes;
            }
            _heapSize[a] = bytes;
            Ram.Clear(a, bytes);
            return a;
        }

        public void HeapFree(uint a)
        {
            if (a == 0 || !_heapSize.TryGetValue(a, out int bytes)) return;
            _heapSize.Remove(a);
            if (!_freeHeap.TryGetValue(bytes, out var st)) _freeHeap[bytes] = st = new Stack<uint>();
            st.Push(a);
        }

        uint AllocStruct(bool light)
        {
            var free = light ? _freeLight : _freeFull;
            uint s;
            if (free.Count > 0) s = free.Pop();
            else
            {
                if (_nextStruct + StructStride > HeapAddr) return 0;
                s = _nextStruct; _nextStruct += StructStride;
                Strats.Add(s);
            }
            Ram.Clear(s, (int)StructStride);
            if (light) _light.Add(s); else _light.Remove(s);
            return s;
        }

        public bool IsLight(uint s) => _light.Contains(s);

        /// <summary>Spawn parameters (the native's on-stack spawn descriptor, !0x3E230 / !0x36B5C).</summary>
        public struct SpawnDesc
        {
            public uint Spawner;        // strat whose stack holds the arguments (and that becomes the parent when Link)
            public int NArgs, NLocals, NTriggers, W3, ExtraWords;
            public short Mode;          // 0 map actor, 1 child (runs right after the spawner this tick), 2 append, 4 light
            public uint Actor;          // map actor record (RAM) or 0
            public byte B16, B17;
            public bool Link;           // param_5 of !0x346B0: parent = spawner
        }

        /// <summary>
        /// !0x346B0: allocates a strat, copies rotation+position (8 words) from <paramref name="posrot"/>, pops NArgs
        /// arguments from the spawner's stack into its locals and links it into the list. Returns 0 when the pool is full.
        /// </summary>
        public uint SpawnStrat(in SpawnDesc d, uint entry, int[] posrot)
        {
            bool light = d.Mode == 4 || (d.Actor != 0 && Ram.S16(d.Actor + 0x26) != 0);
            uint s = AllocStruct(light);
            if (s == 0) return 0;
            if (d.Spawner != 0 && (Ram.U32(d.Spawner + StratField.FlagsA0) & 0x20000) == 0) Ram.W32(d.Spawner + StratField.Child, s);
            Ram.W32(s + StratField.Pc, entry);
            Ram.W32(s + StratField.Name, 0);
            if (light) { Ram.W32(s + 0x9C, 0); Ram.W32(s + 0xA0, 0x20000); }
            else
            {
                uint sub = s + 0xE8;
                Ram.W32(s + 0xE4, sub);
                Ram.W16(s + 0xEE, 0); Ram.W16(s + 0xF4, unchecked((short)0xFFFE));
                Ram.W32(sub + 0x10, 0x1000); Ram.W16(sub + 0x26, 0); Ram.W32(sub + 0x28, 0x400); Ram.W8(sub + 0x1E, 0);
                Ram.W16(s + 0x120, 0); Ram.W16(s + 0x11E, 0); Ram.W16(s + 0x11C, 0); Ram.W16(s + 0x122, 0x400);
                Ram.W32(s + 0x15C, 0); Ram.W32(s + 0x14C, 0x1000);
                Ram.W32(s + 0x9C, 0); Ram.W32(s + 0xA0, 0); Ram.W32(s + 0xE0, 0); Ram.W32(s + 0xDC, 0); Ram.W32(s + 0xA4, 0);
                Ram.W32(s + 0x160, 0); Ram.W32(s + 0x164, 0); Ram.W32(s + 0x168, 0);
                Ram.W16(s + 0x152, 0); Ram.W16(s + 0x116, 0);
                Ram.W32(s + 0xD8, d.Link ? d.Spawner : 0);
                Ram.W8(s + 0x157, 0xFF); Ram.W8(s + 0x156, 0xFF); Ram.W8(s + 0x154, 0);
                Ram.W32(s + 0x134, 0x1000);
                Ram.W16(s + 0xD4, 0x1000); Ram.W16(s + 0xD2, 0x1000); Ram.W16(s + 0xD0, 0x1000);
                Ram.W32(s + 0xC8, 0); Ram.W32(s + 0xCC, 0); Ram.W32(s + 0x138, 0);
                Ram.W16(s + 0x140, 0x1000); Ram.W32(s + 0x144, 0);
                Ram.W32(s + 0x148, d.Spawner != 0 ? Ram.U32(d.Spawner + 0x1C) : 0);
                Ram.W8(s + 0x15B, 0);   // !0x7D3FC colour override inactive // uncertain: global set by a lighting op
                Ram.W16(s + 0x130, 0);
            }
            if (d.Actor != 0 && (Ram.U16(d.Actor + 0x3C) & 4) != 0) Ram.W32(s + 0xA0, Ram.U32(s + 0xA0) | 0x800000);
            Ram.W16(s + 0xC2, 0);
            Ram.W8(s + 0xC0, d.B16);
            Ram.W32(s + 0xB0, 0x1000); Ram.W32(s + 0xB4, 0x8000); Ram.W32(s + 0xB8, 0); Ram.W32(s + 0xBC, 0);
            Ram.W8(s + 0xC1, d.B17);
            Ram.W8(s + 0xAE, (byte)d.NTriggers);
            int extra = d.ExtraWords == 0 ? 0 : d.ExtraWords & 0x3FFFFFFF;
            int words = d.NLocals + d.NTriggers == 0 ? 0x14 : d.NLocals + d.NTriggers * 4 + 0x14;
            uint locals = HeapAlloc(extra + words);
            Ram.W32(s + StratField.Locals, locals);
            if (!light) Ram.W32(s + StratField.Extra, d.ExtraWords == 0 ? 0 : locals + (uint)(words * 4));
            Ram.W32(s + StratField.Sp, locals + (uint)(d.NLocals * 4));
            uint trig = locals + (uint)(d.NLocals * 4) + 0x50;
            Ram.W32(s + StratField.Triggers, trig);
            for (int i = 0; i < d.NTriggers; i++) Ram.W32(trig + (uint)(i * 16), 0);
            // pop the arguments from the spawner's stack into locals[0..n-1]
            if (d.Spawner != 0)
                for (int k = 1; k <= d.NArgs; k++)
                {
                    uint sp = Ram.U32(d.Spawner + 4) - 4;
                    Ram.W32(d.Spawner + 4, sp);
                    Ram.W32(locals + (uint)((d.NArgs - k) * 4), Ram.U32(sp));
                }
            if (d.Spawner != 0)
            {
                Ram.W32(s + 0x14, Ram.U32(d.Spawner + 0x14));
                Ram.W32(s + 0x18, Ram.U32(d.Spawner + 0x18));
                Ram.W32(s + 0x1C, Ram.U32(d.Spawner + 0x1C));
            }
            for (int i = 0; i < 8; i++)
            {
                Ram.W32(s + 0x24 + (uint)(i * 4), posrot[i]);
                Ram.W32(s + 0x44 + (uint)(i * 4), posrot[i]);
            }
            SaveTransform(s);
            Ram.W16(s + StratField.Wait, 0);
            UpdateMatrix(s);
            Link(s, light, d);
            return s;
        }

        void Link(uint s, bool light, in SpawnDesc d)
        {
            if (light)
            {
                Ram.W32(s + 0xC, _lightHead);
                if (_lightHead != 0) Ram.W32(_lightHead + 0x10, s);
                _lightHead = s;
                return;
            }
            uint head = Ram.U32(ListHead);
            if (head == 0) { Ram.W32(s + 0xC, 0); Ram.W32(ListHead, s); return; }
            if (d.Mode == 1 && d.Spawner != 0)
            {
                uint sp = d.Spawner, nx = Ram.U32(sp + 0xC);
                Ram.W32(s + 0x10, sp);
                Ram.W32(s + 0xC, nx);
                if (nx != 0) Ram.W32(nx + 0x10, s);
                _cursor = s;              // _DAT_0007b590: the child runs next in this tick
                Ram.W32(sp + 0xC, s);
                return;
            }
            if (d.Mode == 2 || !d.Link)
            {
                uint p = head;
                while (Ram.U32(p + 0xC) != 0) p = Ram.U32(p + 0xC);
                Ram.W32(p + 0xC, s); Ram.W32(s + 0xC, 0); Ram.W32(s + 0x10, p);
                if (_cursor == 0 && _inTick) _cursor = s;
                return;
            }
            Ram.W32(s + 0xC, head); Ram.W32(head + 0x10, s); Ram.W32(ListHead, s);
        }

        /// <summary>!0x3B624: saved rotation/position copy (+0x84..+0x98).</summary>
        public void SaveTransform(uint s)
        {
            for (int i = 0; i < 3; i++)
            {
                Ram.W32(s + 0x90 + (uint)(i * 4), Ram.U32(s + 0x34 + (uint)(i * 4)));
                Ram.W32(s + 0x84 + (uint)(i * 4), Ram.U32(s + 0x24 + (uint)(i * 4)));
            }
        }

        /// <summary>
        /// !0x34528 / !0x13E0C: rotation matrix (+0x64, 3x3 s16) from the 20.12 rotation angles (4096-step circle),
        /// then the position copy +0x78. // uncertain: the rotation order of !0x13E0C (Y*X*Z assumed, the PsyQ
        /// RotMatrixYXZ shape); the scale (+0xD0..) multiply is not applied.
        /// </summary>
        public void UpdateMatrix(uint s)
        {
            int ax = Ram.S32(s + 0x24) >> 12, ay = Ram.S32(s + 0x28) >> 12, az = Ram.S32(s + 0x2C) >> 12;
            int sx = Sin(ax), cx = Sin(ax + 0x400), sy = Sin(ay), cy = Sin(ay + 0x400), sz = Sin(az), cz = Sin(az + 0x400);
            // R = Ry * Rx * Rz (fixed 4096)
            int m00 = (cy * cz + (sy * sx >> 12) * sz) >> 12, m01 = (-cy * sz + (sy * sx >> 12) * cz) >> 12, m02 = sy * cx >> 12;
            int m10 = cx * sz >> 12, m11 = cx * cz >> 12, m12 = -sx;
            int m20 = (-sy * cz + (cy * sx >> 12) * sz) >> 12, m21 = (sy * sz + (cy * sx >> 12) * cz) >> 12, m22 = cy * cx >> 12;
            uint m = s + 0x64;
            Ram.W16(m + 0, (short)m00); Ram.W16(m + 2, (short)m01); Ram.W16(m + 4, (short)m02);
            Ram.W16(m + 6, (short)m10); Ram.W16(m + 8, (short)m11); Ram.W16(m + 10, (short)m12);
            Ram.W16(m + 12, (short)m20); Ram.W16(m + 14, (short)m21); Ram.W16(m + 16, (short)m22);
            Ram.W32(s + 0x78, Ram.U32(s + 0x34)); Ram.W32(s + 0x7C, Ram.U32(s + 0x38)); Ram.W32(s + 0x80, Ram.U32(s + 0x3C));
        }

        /// <summary>4096-entry sine table of the executable (HP1 !0x6C940, HP2 !0x718FC), 4096 = 1.0.</summary>
        public int Sin(int index)
        {
            return Ram.S16(0x8006C940u + (uint)((index & 0xFFF) * 2));   // HP2's table (!0x718FC) is copied here (Hp2Layout)
        }

        /// <summary>
        /// Test/tool helper: a strat at <paramref name="entry"/> with 64 locals, 4 trigger slots and the given position
        /// (world units), appended to the list.
        /// </summary>
        public uint Spawn(uint entry, int x = 0, int y = 0, int z = 0, uint parent = 0)
        {
            var d = new SpawnDesc { NLocals = 64, NTriggers = 4, Mode = 2, Spawner = 0 };
            uint s = SpawnStrat(d, entry, new[] { 0, 0, 0, 0, x, y, z, 0 });
            Ram.W32(s + StratField.Parent, parent);
            return s;
        }

        /// <summary>
        /// !0x36B5C: spawns every map actor whose record flags (+0x3C) lack 0x400. The record is the 0x40-byte entry of
        /// the map's actor table (in the XSPD copy, relocated as the loader !0x17754 does: entry +0x18 += data base,
        /// argument offset +0x20 += argument block, path index +0x34 -> pointer).
        /// </summary>
        public void SpawnMapActors()
        {
            var m = Level.Map;
            if (m == null) return;
            uint actors = AddrOfWadOffset(m.Actors);
            // a fake spawner whose stack holds the arguments, as the native builds on its own stack
            uint fake = HeapAlloc(0x60);
            for (int i = 0; i < m.NActors; i++)
            {
                uint a = actors + (uint)(i * 0x40);
                // fields relocated by LevelReloc (entry +0x18, arguments +0x20, path +0x34 / last node +0x38)
                uint entry = Ram.U32(a + 0x18);
                uint argp = Ram.U32(a + 0x20);
                uint path = Ram.U32(a + 0x34), pathEnd = Ram.U32(a + 0x38);
                if ((Ram.U16(a + 0x3C) & 0x400) != 0) continue;
                int nargs = Ram.S32(a + 0x1C);
                Ram.W32(fake + 4, argp + (uint)(nargs * 4));
                Ram.W32(fake + 0x14, path); Ram.W32(fake + 0x18, pathEnd); Ram.W32(fake + 0x1C, path);
                var d = new SpawnDesc
                {
                    Spawner = fake, NArgs = nargs, NLocals = Ram.S16(a + 0x24), NTriggers = Ram.S32(a + 0x28),
                    W3 = Ram.S32(a + 0x2C), ExtraWords = Ram.S32(a + 0x30), Mode = 0, Actor = a,
                    B16 = Ram.U8(a + 0x3E), B17 = Ram.U8(a + 0x3F), Link = false,
                };
                var pr = new int[8];
                pr[0] = Ram.S16(a + 0) << 12; pr[1] = Ram.S16(a + 2) << 12; pr[2] = Ram.S16(a + 4) << 12; pr[3] = 0;
                pr[4] = Ram.S32(a + 8); pr[5] = Ram.S32(a + 12); pr[6] = Ram.S32(a + 16); pr[7] = Ram.S32(a + 20);
                uint s = SpawnStrat(d, entry, pr);
                if (s != 0) { _actorOf[s] = i; ActorStrat[i] = s; }
            }
            HeapFree(fake);
        }

        readonly Dictionary<uint, int> _actorOf = new Dictionary<uint, int>();
        /// <summary>Map actor index -> its strat (for tools).</summary>
        public readonly Dictionary<int, uint> ActorStrat = new Dictionary<int, uint>();
        public int ActorOf(uint s) => _actorOf.TryGetValue(s, out int i) ? i : -1;

        public uint Flags(uint s) => Ram.U32(s + StratField.Flags);
        public void SetFlags(uint s, uint f) => Ram.W32(s + StratField.Flags, f);
        public bool IsLive(uint s) => s != 0 && (Flags(s) & (StratField.FEnd | StratField.FHalted)) == 0 && InList(s);

        /// <summary>Live strats in run order (main list then light list).</summary>
        public IEnumerable<uint> LiveStrats()
        {
            for (uint p = Ram.U32(ListHead); p != 0; p = Ram.U32(p + 0xC)) yield return p;
            for (uint p = _lightHead; p != 0; p = Ram.U32(p + 0xC)) yield return p;
        }

        bool InList(uint s)
        {
            foreach (var p in LiveStrats()) if (p == s) return true;
            return false;
        }

        /// <summary>One run of one strat: the interpreter loop of EURO1.GAM!0x36EC4.</summary>
        public void Run(uint s)
        {
            uint f = Flags(s);
            SetFlags(s, f & ~StratField.FYield);
            short wait = Ram.S16(s + StratField.Wait);
            if (wait != 0) { Ram.W16(s + StratField.Wait, (short)(wait - 1)); return; }
            if ((f & StratField.FHalted) != 0) return;
            int guard = 0;
            do
            {
                Step(s);
                // Not the original: a runaway guard (the PS1 would hang); a strat that loops without yielding is halted
                if (++guard > 200000) { SetFlags(s, Flags(s) | StratField.FHalted); break; }
            }
            while ((Flags(s) & (StratField.FYield | StratField.FHalted)) == 0);
        }

        public uint CurrentStrat { get; private set; }

        /// <summary>Fetch and dispatch one instruction.</summary>
        public void Step(uint s)
        {
            uint pc = Ram.U32(s + StratField.Pc);
            uint w = Ram.U32(pc);
            Ram.W32(s + StratField.Pc, pc + 4);
            int op = (int)(w & 0xFFFF), arg = (int)w >> 16;
            Executed[op] = Executed.TryGetValue(op, out long c) ? c + 1 : 1;
            CurrentStrat = s;
            if (op < Opcodes.ExtFirst)
            {
                var h = Base[op];
                if (h != null) { h(this, s, arg); return; }
            }
            else if (op - Opcodes.ExtFirst < Ext.Length)
            {
                var h = Ext[op - Opcodes.ExtFirst];
                if (h != null) { h(this, s); return; }
            }
            Unported(s, op, pc);
        }

        /// <summary>
        /// Fallback. // Not the original (P1.0): an unported opcode halts the strat (flag 0x10) instead of running its
        /// native handler, so later ops never see a corrupted stack; the hit is counted for the porting worklist.
        /// </summary>
        void Unported(uint s, int op, uint pc)
        {
            Missing[op] = Missing.TryGetValue(op, out long c) ? c + 1 : 1;
            if (!MissingWhere.ContainsKey(op)) MissingWhere[op] = $"actor {ActorOf(s)} pc 0x{WadOffsetOfAddr(pc):X}";
            if (HaltOnUnported)
            {
                Ram.W32(s + StratField.Pc, pc);
                SetFlags(s, Flags(s) | StratField.FHalted);
            }
        }

        bool _inTick;

        /// <summary>The ground slope cache: HP2 !0x7DB28 (the strat it was last computed for) and its four values (ObjOps.GroundSlopeCached).</summary>
        public uint SlopeStrat;
        public int[] SlopeCache;

        /// <summary>
        /// One 25 Hz logic tick, !0x35CD0: the main list in order (the next pointer is taken before each run, so a
        /// child spawned in mode 1 runs right after its spawner), then the light list. Ended strats (flag 4) are
        /// freed (!0x3515C). Each main strat first advances its animation (!0x3534C) and fires its triggers (!0x358BC).
        /// </summary>
        public void TickAll()
        {
            _inTick = true;
            SlopeStrat = 0;   // HP2 !0x3AC28: the ground slope cache cell (ObjOps.GroundSlopeCached)
            SlopeCache = null;
            Host?.BeginTick(this);
            // P1.3 (p1next): the head of !0x35CD0. The level frame counter !0x7CCD0 (var 0x78/0x79; zeroed by the level
            // load !0x10000) is what the player strats wait on before they read the pad (var 0x78 >= 15): without it no
            // directly loaded level ever gave the player control.
            Ram.W32(0x8007CCD0, Ram.S32(0x8007CCD0) + 1);
            Ram.W32(0x8007C7E4, Ram.U32(0x800789C8) != 0 ? 0x58 : 0x30);
            FlushDeferredWrites();
            Ram.W32(0x800789B4, 0);
            Ram.W32(0x8007BA68, 0);
            uint mask = Ram.U32(0x8007D3F8);   // var 0x7D: run mask
            Ram.W32(0x8007D3F4, mask);
            uint s = Ram.U32(ListHead);
            while (s != 0)
            {
                _cursor = Ram.U32(s + 0xC);
                uint f = Flags(s);
                if ((f & StratField.FEnd) == 0)
                {
                    uint a0 = Ram.U32(s + 0xA0);
                    if ((a0 & 0x40000000) != 0)
                    {
                        uint p = Ram.U32(s + 0xD8);
                        a0 = (a0 & 0xFFFE777F) | (p != 0 ? Ram.U32(p + 0xA0) & 0x18880 : 0);
                        Ram.W32(s + 0xA0, a0);
                    }
                    uint m = Ram.U32(s + 0xA4);
                    if ((a0 & 0x18000) != 0x18000 && (a0 & 0x880) != 0x880 && (mask == 0 || (mask & m) != 0 || m == 0))
                    {
                        AnimAdvance(s);
                        Triggers(s);
                        Run(s);
                        Ram.W32(s + 0xE0, 0);
                        Ram.W16(s + 0x130, 0);
                    }
                }
                else Free(s);
                s = _cursor;
            }
            s = _lightHead;
            while (s != 0)
            {
                uint next = Ram.U32(s + 0xC);
                if ((Flags(s) & StratField.FEnd) == 0)
                {
                    uint a0 = Ram.U32(s + 0xA0);
                    if ((a0 & 0x18000) != 0x18000 && (a0 & 0x880) != 0x880) { Triggers(s); Run(s); }
                }
                else Free(s);
                s = next;
            }
            // !0x35CD0 tail: the countdown !0x78E0C (op 0xC3; at most 0x5A) and the pad vibration level !0x78DF8 (op 0xC2)
            int cd = Ram.S32(0x80078E0C);
            if (cd != 0) Ram.W32(0x80078E0C, Math.Min(cd, 0x5A) - 1);
            int vib = Ram.S32(0x80078DF8);
            if (vib != 0)
            {
                if (Ram.S32(0x80078DFC) > 0) Ram.W32(0x80078DFC, -0xFF);
                Ram.W32(0x80078DF8, Math.Clamp(vib + Ram.S32(0x80078DFC), 0, 0xFF));
            }
            _inTick = false;
            Host?.EndTick(this);
            Tick++;
        }

        /// <summary>!0x34E64: the queued 16-bit writes (count !0x7B5B4, 8-byte records {address, value} at !0x7C068), applied
        /// newest first and cleared at the start of every tick.</summary>
        void FlushDeferredWrites()
        {
            int n = Ram.S32(0x8007B5B4);
            for (int i = n - 1; i >= 0; i--)
            {
                uint rec = 0x8007C068 + (uint)(i * 8);
                Ram.W16(Ram.U32(rec), Ram.S16(rec + 4));
            }
            Ram.W32(0x8007B5B4, 0);
        }

        /// <summary>!0x3515C: clears references to the strat (!0x34DE0), frees its heap block and unlinks it.</summary>
        void Free(uint s)
        {
            for (uint p = Ram.U32(ListHead); p != 0; p = Ram.U32(p + 0xC))
            {
                if (Ram.U32(p + 0xDC) == s) Ram.W32(p + 0xDC, 0);
                if (Ram.U32(p + 0xD8) == s) Ram.W32(p + 0xD8, 0);
                if (Ram.U32(p + 0xE0) == s) Ram.W32(p + 0xE0, 0);
            }
            foreach (uint g in new[] { 0x80078A1Cu, 0x80078A24u, 0x80078A28u, 0x80078A2Cu, 0x80078A30u })
                if (Ram.U32(g) == s) Ram.W32(g, 0);   // Not the original: dangling global refs cleared (the native leaves them)
            Host?.StratFreed(this, s);
            if (Ram.U32(s + 0xB8) != 0) return;
            Sound?.StratFreed(s);
            HeapFree(Ram.U32(s + 8));
            Ram.W32(s + 8, 0);
            uint next = Ram.U32(s + 0xC), prev = Ram.U32(s + 0x10);
            bool light = IsLight(s);
            if (next != 0) Ram.W32(next + 0x10, prev);
            if (prev == 0) { if (light) _lightHead = next; else Ram.W32(ListHead, next); }
            else Ram.W32(prev + 0xC, next);
            Ram.W32(s + 0x9C, 0); Ram.W32(s + 0xA0, 0); Ram.W32(s + 0x10, 0); Ram.W32(s + 0xC, 0);
            _actorOf.Remove(s);
            (light ? _freeLight : _freeFull).Push(s);
        }

        /// <summary>Unlinks strat s from the main list (used by the list-reordering ops).</summary>
        public void Unlink(uint s)
        {
            uint next = Ram.U32(s + 0xC), prev = Ram.U32(s + 0x10);
            if (next != 0) Ram.W32(next + 0x10, prev);
            if (prev == 0) Ram.W32(ListHead, next); else Ram.W32(prev + 0xC, next);
        }

        /// <summary>The tick loop's "next strat" cursor (_DAT_0007b590); list-reordering ops update it.</summary>
        public uint Cursor { get => _cursor; set => _cursor = value; }

        /// <summary>
        /// !0x358BC: per-trigger checks. Type 0x20 one-shot countdown, 2 periodic countdown, 4 on flag 0x4000000 (hit),
        /// 8 queued events, 0x10 random interval, 0x40 anim-event bit, 0x80 player within radius, 0x100 player beyond
        /// radius, 0x200 sub-state bit. A firing trigger pushes the pc and jumps to the trigger's target (a call).
        /// </summary>
        void Triggers(uint s)
        {
            int n = Ram.U8(s + 0xAE);
            if (n == 0 || (Flags(s) & 0x40) != 0 || Ram.S16(s + StratField.Wait) != 0)
            {
                SetFlags(s, Flags(s) & 0xFBFFFFFF);
                return;
            }
            int fire = 0;
            uint tbl = Ram.U32(s + StratField.Triggers);
            for (int i = 0; i < n; i++)
            {
                uint t = tbl + (uint)(i * 16);
                uint type = Ram.U32(t);
                if (type == 0) continue;
                switch (type)
                {
                    case 0x20:
                        Ram.W32(t + 12, Ram.S32(t + 12) - 0x1000);
                        if (Ram.S32(t + 12) == 0) { fire++; Ram.W32(t, 0); }
                        break;
                    case 2:
                        Ram.W32(t + 12, Ram.S32(t + 12) - 0x1000);
                        if (Ram.S32(t + 12) == 0) { fire++; Ram.W32(t + 12, Ram.U32(t + 4)); }
                        break;
                    case 4:
                        if ((Flags(s) & 0x4000000) != 0) { fire++; SetFlags(s, Flags(s) & 0xFBFFFFFF); }
                        break;
                    case 8:
                        while (Ram.U32(t + 12) != 0)
                        {
                            CallTo(s, Ram.U32(t + 8));
                            Ram.W32(t + 12, Ram.S32(t + 12) - 1);
                        }
                        break;
                    case 0x10:
                        Ram.W32(t + 4, Ram.S32(t + 4) - 1);
                        if (Ram.U32(t + 4) < 3) { fire++; if (Ram.U32(t + 4) < 2) Ram.W32(t + 4, (int)(NextRand() % 0x5A) + 2); }
                        break;
                    case 0x40:
                        if (((Ram.U16(s + 0x114) >> (int)(Ram.U32(t + 4) & 31)) & 1) != 0) CallTo(s, Ram.U32(t + 8));
                        break;
                    case 0x80:
                    case 0x100:
                        {
                            uint pl = ObjA;
                            if (pl == 0) break;
                            uint d2 = DistSq(s + 0x34, pl + 0x34);
                            int r = Ram.S32(t + 4);
                            uint r2 = (uint)(r * r);
                            if (type == 0x80 ? d2 <= r2 : r2 <= d2) fire++;
                        }
                        break;
                    case 0x200:
                        if ((Ram.U16(Ram.U32(s + 0xE4) + 6) & 0xC) != 0) fire++;
                        break;
                }
                if (fire != 0) { CallTo(s, Ram.U32(t + 8)); fire = 0; }
            }
        }

        void CallTo(uint s, uint target)
        {
            uint sp = Ram.U32(s + 4);
            Ram.W32(sp, Ram.U32(s));
            Ram.W32(s + 4, sp + 4);
            Ram.W32(s, target);
        }

        /// <summary>
        /// !0x4534C: squared distance between two positions (world units). // uncertain: the native squares in 32 bits
        /// after a >> shift that was not read yet; computed in 64 bits and clamped here.
        /// </summary>
        public uint DistSq(uint a, uint b)
        {
            long dx = Ram.S32(a) - Ram.S32(b), dy = Ram.S32(a + 4) - Ram.S32(b + 4), dz = Ram.S32(a + 8) - Ram.S32(b + 8);
            long d = dx * dx + dy * dy + dz * dz;
            return d > uint.MaxValue ? uint.MaxValue : (uint)d;
        }

        /// <summary>
        /// !0x3534C (part): animation frame advance while flag 8 is set: frame fraction += speed; each whole frame
        /// steps the frame, ORs the anim's event bits for that frame into +0x114, and clears flag 8 on the last frame.
        /// // Not the original (P1.1): root-motion (anim +0xC table) is not ported; the anim record is read through the
        /// RAM anim pointer (+0x138). The blend states (flags 0x4000/0x10000): <see cref="BlendAdvance"/> (P1.3).
        /// </summary>
        void AnimAdvance(uint s)
        {
            Ram.W16(s + 0x114, 0);
            if ((Flags(s) & 8) != 0) MainAnimAdvance(s);
            BlendAdvance(s);
        }

        void MainAnimAdvance(uint s)
        {
            uint anim = Ram.U32(s + 0x138);
            if (anim == 0) { SetFlags(s, Flags(s) & ~8u); return; }
            ushort frac = (ushort)(Ram.U16(s + 0x142) + Ram.U16(s + 0x140));
            Ram.W16(s + 0x142, (short)frac);
            int nframes = Ram.S32(anim + 8);
            while (Ram.U16(s + 0x142) > 0xFFF)
            {
                Ram.W16(s + 0x142, (short)(Ram.U16(s + 0x142) - 0x1000));
                int frame = Ram.S32(s + 0x13C);
                // P1.3 (p1spell): while a cross-fade (flag 0x10000) weighs more than half, the fade source's events count instead
                if ((Flags(s) & 0x10000) == 0 || Ram.U32(Ram.U32(s + 0x144) + 0x1C) < 0x801) Events(s, anim, frame);
                if (frame >= nframes - 1) { SetFlags(s, Flags(s) & 0xFFFFFFF7); break; }
                Ram.W32(s + 0x13C, frame + 1);
                if (Ram.U32(anim + 0x10) != 0) MiscOps.VertexAnim(this, Ram.U32(s + StratField.Model), anim, frame + 1);
            }
        }

        /// <summary>
        /// P1.3 (p1spell): the rest of !0x3534C, the two blend states of +0x144 (see MiscOps4 ops 0x1CE / 0x1ED).
        /// Flag 0x4000, the secondary (masked) anim [0]: frame [1] advanced by speed +8 / fraction +0xA, its event bits
        /// ORed into +0x114, flag cleared on its last frame (var 0x8A then reads 0: the HP1 player strat waits on this
        /// to go from the pick-up anim to the carry anim, E29E8+0x2250 in T1L1M006). Flag 0x10000, the cross-fade source
        /// +0x10: frame +0x14 advanced by +0x18 / +0x1A, its events while the blend weight +0x1C > 0x800; at its end, or
        /// every tick while flag 0x20000 is set, the weight falls by 0x400 and the fade ends (flags 0x30000 cleared) at 0.
        /// Without this a secondary anim never ended. // uncertain: the native's 0x20000 path is reached also when the
        /// source anim is still running; kept as decompiled.
        /// </summary>
        void BlendAdvance(uint s)
        {
            uint b = Ram.U32(s + 0x144);
            if ((Flags(s) & 0x4000) != 0 && b != 0)
            {
                Ram.W16(b + 10, (short)(Ram.U16(b + 10) + Ram.U16(b + 8)));
                while (Ram.U16(b + 10) >= 0x1000)
                {
                    Ram.W16(b + 10, (short)(Ram.U16(b + 10) - 0x1000));
                    uint a = Ram.U32(b);
                    if (a == 0) { SetFlags(s, Flags(s) & 0xFFFFBFFF); break; }
                    Events(s, a, Ram.S32(b + 4));
                    if (Ram.S32(b + 4) == Ram.S32(a + 8) - 1) { SetFlags(s, Flags(s) & 0xFFFFBFFF); break; }
                    Ram.W32(b + 4, Ram.S32(b + 4) + 1);
                    if (Ram.U32(a + 0x10) != 0) MiscOps.VertexAnim(this, Ram.U32(s + StratField.Model), a, Ram.S32(b + 4));
                }
            }
            if ((Flags(s) & 0x10000) == 0 || b == 0) return;
            Ram.W16(b + 0x1A, (short)(Ram.U16(b + 0x1A) + Ram.U16(b + 0x18)));
            while (true)
            {
                if (Ram.U16(b + 0x1A) < 0x1000)
                {
                    if ((Flags(s) & 0x20000) != 0) FadeStep(s, b);
                    return;
                }
                Ram.W16(b + 0x1A, (short)(Ram.U16(b + 0x1A) - 0x1000));
                uint a = Ram.U32(b + 0x10);
                if (a == 0) { SetFlags(s, Flags(s) & 0xFFFCFFFF); return; }
                if (Ram.U32(b + 0x1C) > 0x800) Events(s, a, Ram.S32(b + 0x14));
                if (Ram.S32(b + 0x14) == Ram.S32(a + 8) - 1)
                {
                    if ((Flags(s) & 0x20000) != 0) { FadeStep(s, b); return; }
                    SetFlags(s, Flags(s) & 0xFFFEFFFF);
                    return;
                }
                Ram.W32(b + 0x14, Ram.S32(b + 0x14) + 1);
                if (Ram.U32(a + 0x10) != 0) MiscOps.VertexAnim(this, Ram.U32(s + StratField.Model), a, Ram.S32(b + 0x14));
            }
        }

        void FadeStep(uint s, uint b)
        {
            Ram.W32(b + 0x1C, Ram.S32(b + 0x1C) - 0x400);
            if (Ram.S32(b + 0x1C) != 0) return;
            Ram.W32(b + 0x1C, 0);
            SetFlags(s, Flags(s) & 0xFFFCFFFF);
        }

        /// <summary>The event bits of anim <paramref name="a"/> at <paramref name="frame"/> ORed into +0x114.</summary>
        void Events(uint s, uint a, int frame)
        {
            uint nev = Ram.U32(a), evt = Ram.U32(a + 4);
            for (uint k = 0; k < nev && evt != 0; k++)
            {
                uint e = evt + k * 4;
                if (Ram.U16(e) == frame) Ram.W16(s + 0x114, (short)(Ram.U16(s + 0x114) | Ram.U16(e + 2)));
            }
        }

        // ---- stack helpers (sp grows up, 32-bit cells, sp points at the next free cell)
        public void Push(uint s, int v)
        {
            uint sp = Ram.U32(s + StratField.Sp);
            Ram.W32(sp, v);
            Ram.W32(s + StratField.Sp, sp + 4);
        }
        public void Push(uint s, uint v) => Push(s, (int)v);
        public int Pop(uint s)
        {
            uint sp = Ram.U32(s + StratField.Sp) - 4;
            Ram.W32(s + StratField.Sp, sp);
            return Ram.S32(sp);
        }
        public int Peek(uint s, int depth = 1) => Ram.S32(Ram.U32(s + StratField.Sp) - (uint)(4 * depth));
        public void Poke(uint s, int depth, int v) => Ram.W32(Ram.U32(s + StratField.Sp) - (uint)(4 * depth), v);
        public uint FetchInline(uint s)
        {
            uint pc = Ram.U32(s + StratField.Pc);
            Ram.W32(s + StratField.Pc, pc + 4);
            return Ram.U32(pc);
        }

        public uint NextRand()
        {
            RandState = RandState * 0x41C64E6D + 0x3039;
            return (RandState >> 16) & 0x7FFF;
        }
    }

    /// <summary>
    /// Fixed 25 Hz logic clock: one tick per 2 PAL vblanks, at most 2 catch-up ticks per rendered frame
    /// (EURO1.GAM!0x27028 main loop, !0x53F58 timing). Rendering interpolates between ticks (<see cref="Alpha"/>).
    /// </summary>
    public sealed class VmClock
    {
        public const double TickSeconds = 1.0 / StratVm.TickHz;
        public const int MaxTicksPerFrame = 2;
        double _acc;
        public double Alpha => _acc / TickSeconds;

        /// <summary>Adds frame time and returns how many logic ticks to run now (0..2). Excess time beyond the cap is dropped.</summary>
        public int Advance(double dt)
        {
            _acc += dt;
            int n = 0;
            while (_acc >= TickSeconds && n < MaxTicksPerFrame) { _acc -= TickSeconds; n++; }
            if (n == MaxTicksPerFrame && _acc >= TickSeconds) _acc %= TickSeconds;
            return n;
        }
    }

    /// <summary>
    /// Native services the opcodes call into (the parts of EURO1.GAM that are not strat bytecode). The VM ships
    /// a default with pad state and no-op sound; Unity supplies rendering-side hooks.
    /// </summary>
    public interface IPsxHost
    {
        void BeginTick(StratVm vm);
        void EndTick(StratVm vm);
        void StratFreed(StratVm vm, uint s);
    }
}
