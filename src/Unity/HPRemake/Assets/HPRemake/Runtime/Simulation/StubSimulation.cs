using System;
using System.Collections.Generic;

namespace HPRemake.Simulation
{
    /// <summary>
    /// Placeholder simulation so the Unity side (runner, interpolation, splitscreen, netcode, settings) is testable
    /// before HP.Sim lands. NOT the original's movement: pawns are cylinders moving at constant speed on a flat
    /// floor plane, with a parabolic jump; no collision. Numbers borrowed from HP1 for plausibility only:
    /// GroundSpeed 200 / JumpZ 245 / CollisionRadius 15 / CollisionHeight 42 (HarryPotter.harry defaults,
    /// work\hp1\defaults\HarryPotter\harry.txt), gravity −512 (M2.md §1 item 6), view pitch limits 18000 up /
    /// −16384 down (Engine.PlayerPawn.UpdateRotation clamps ViewRotation.Pitch to ≤18000 or ≥49152).
    /// </summary>
    public sealed class StubSimulation : ISimulation
    {
        public const ushort Magic = 0x5348; // "HS"
        public const byte Version = 1;
        public const int Players = 3;

        public sealed class Config
        {
            /// <summary>Spawn location of slot 0 (Unreal units, actor centre) and its yaw.</summary>
            public float StartX, StartY, StartZ;
            public int StartYaw;
            /// <summary>Sideways spacing between the slots' spawn points.</summary>
            public float SpawnSpacing = 64f;
            public float GroundSpeed = 200f, JumpZ = 245f, Gravity = -512f, AirControl = 0.25f;
            public float CollisionRadius = 15f, CollisionHeight = 42f;
            /// <summary>Keyboard/stick turn rate at full deflection (rotator units per second, ≈140°/s).</summary>
            public float TurnRate = 25486f, LookRate = 16384f;
            /// <summary>Rotator units per raw mouse count.</summary>
            public float MouseYawPerCount = 16f, MousePitchPerCount = 16f;
            /// <summary>Floor plane height = spawn Z − CollisionHeight unless set.</summary>
            public float? FloorZ;
            public string[] PlayerClasses = { "harry", "RON", "HERMIONE" };
        }

        struct Pawn
        {
            public bool Present;
            public int Id;
            public float X, Y, Z, VX, VY, VZ;
            public int Yaw, ViewPitch;
            public bool OnGround;
            public byte Teleport;
        }

        readonly Config _cfg;
        readonly Pawn[] _p = new Pawn[Players];
        readonly List<SimEvent> _events = new List<SimEvent>();
        int _tick;
        int _nextId = 1;

        public StubSimulation(Config cfg = null) { _cfg = cfg ?? new Config(); }

        public Config Settings => _cfg;
        public int Tick => _tick;
        public int MaxPlayers => Players;
        public IReadOnlyList<SimEvent> Events => _events;
        float FloorZ => _cfg.FloorZ ?? _cfg.StartZ - _cfg.CollisionHeight;

        public bool HasPlayer(int slot) => slot >= 0 && slot < Players && _p[slot].Present;

        public bool AddPlayer(int slot)
        {
            if (slot < 0 || slot >= Players || _p[slot].Present) return false;
            float yaw = _cfg.StartYaw * (float)(Math.PI * 2 / 65536.0);
            // Right vector of the start rotation (Unreal: yaw turns +X toward +Y).
            float rx = -MathF.Sin(yaw), ry = MathF.Cos(yaw);
            float side = slot == 0 ? 0 : (slot == 1 ? 1 : -1) * _cfg.SpawnSpacing;
            _p[slot] = new Pawn
            {
                Present = true, Id = _nextId++,
                X = _cfg.StartX + rx * side, Y = _cfg.StartY + ry * side, Z = FloorZ + _cfg.CollisionHeight,
                Yaw = _cfg.StartYaw & 0xFFFF, OnGround = true,
            };
            _events.Add(new SimEvent { Tick = _tick, ActorId = _p[slot].Id, Type = "PlayerJoined", Data = slot.ToString() });
            return true;
        }

        public void RemovePlayer(int slot)
        {
            if (!HasPlayer(slot)) return;
            _events.Add(new SimEvent { Tick = _tick, ActorId = _p[slot].Id, Type = "PlayerLeft", Data = slot.ToString() });
            _p[slot] = default;
        }

        public void Step(int tick, IReadOnlyList<PlayerInputFrame> inputs)
        {
            if (tick != _tick) throw new InvalidOperationException($"Step({tick}) but the simulation is at tick {_tick}");
            _events.Clear();
            const float dt = (float)SimClock.TickSeconds;
            for (int s = 0; s < Players; s++)
            {
                if (!_p[s].Present) continue;
                var f = inputs != null && s < inputs.Count ? inputs[s] : PlayerInputFrame.Neutral;
                ref var p = ref _p[s];

                p.Yaw = (p.Yaw + (int)MathF.Round(f.aTurn * _cfg.TurnRate * dt + f.MouseX * _cfg.MouseYawPerCount)) & 0xFFFF;
                int pitch = p.ViewPitch + (int)MathF.Round(f.aLookUp * _cfg.LookRate * dt + f.MouseY * _cfg.MousePitchPerCount);
                p.ViewPitch = Math.Max(-16384, Math.Min(18000, pitch));

                float yaw = p.Yaw * (float)(Math.PI * 2 / 65536.0);
                float fx = MathF.Cos(yaw), fy = MathF.Sin(yaw);
                float fwd = f.aForward, str = f.aStrafe;
                float len = MathF.Sqrt(fwd * fwd + str * str);
                if (len > 1f) { fwd /= len; str /= len; }
                float wx = (fx * fwd - fy * str) * _cfg.GroundSpeed;
                float wy = (fy * fwd + fx * str) * _cfg.GroundSpeed;

                if (p.OnGround)
                {
                    p.VX = wx; p.VY = wy;
                    if (f.WasPressed(PlayerButtons.Jump))
                    {
                        p.VZ = _cfg.JumpZ;
                        p.OnGround = false;
                        _events.Add(new SimEvent { Tick = tick, ActorId = p.Id, Type = "Jump" });
                    }
                }
                else
                {
                    p.VX += (wx - p.VX) * _cfg.AirControl * dt * 4f;
                    p.VY += (wy - p.VY) * _cfg.AirControl * dt * 4f;
                    p.VZ += _cfg.Gravity * dt;
                }
                p.X += p.VX * dt;
                p.Y += p.VY * dt;
                p.Z += p.VZ * dt;
                float rest = FloorZ + _cfg.CollisionHeight;
                if (!p.OnGround && p.Z <= rest)
                {
                    p.Z = rest;
                    p.VZ = 0;
                    p.OnGround = true;
                    _events.Add(new SimEvent { Tick = tick, ActorId = p.Id, Type = "Landed" });
                }
            }
            _tick++;
        }

        public void ReadActors(List<SimActorState> into)
        {
            for (int s = 0; s < Players; s++)
            {
                if (!_p[s].Present) continue;
                var p = _p[s];
                float speed2 = p.VX * p.VX + p.VY * p.VY;
                into.Add(new SimActorState
                {
                    Id = p.Id, PlayerSlot = s, ClassName = _cfg.PlayerClasses[s],
                    X = p.X, Y = p.Y, Z = p.Z,
                    Yaw = p.Yaw, ViewYaw = p.Yaw, ViewPitch = p.ViewPitch,
                    VelX = p.VX, VelY = p.VY, VelZ = p.VZ,
                    CollisionRadius = _cfg.CollisionRadius, CollisionHeight = _cfg.CollisionHeight,
                    Physics = p.OnGround ? (byte)1 : (byte)2,
                    AnimSequence = !p.OnGround ? "jump" : speed2 > 100f ? "run" : "breath",
                    AnimRate = 1f,
                    TeleportCount = p.Teleport,
                });
            }
        }

        /// <summary>Moves a player (tests/debug); counts as a teleport for interpolation.</summary>
        public void Teleport(int slot, float x, float y, float z)
        {
            if (!HasPlayer(slot)) return;
            ref var p = ref _p[slot];
            p.X = x; p.Y = y; p.Z = z;
            p.Teleport++;
        }

        public byte[] Snapshot()
        {
            var w = new ByteWriter(16 + Players * 48);
            w.U16(Magic);
            w.U8(Version);
            w.I32(_tick);
            w.I32(_nextId);
            // Fixed layout for every slot (present or not) so consecutive snapshots XOR-delta to mostly zeros.
            for (int s = 0; s < Players; s++)
            {
                var p = _p[s];
                w.Bool(p.Present);
                w.I32(p.Id);
                w.F32(p.X); w.F32(p.Y); w.F32(p.Z);
                w.F32(p.VX); w.F32(p.VY); w.F32(p.VZ);
                w.I32(p.Yaw); w.I32(p.ViewPitch);
                w.Bool(p.OnGround);
                w.U8(p.Teleport);
            }
            return w.ToArray();
        }

        public void Restore(byte[] snapshot)
        {
            var r = new ByteReader(snapshot);
            if (r.U16() != Magic) throw new FormatException("not a stub snapshot");
            byte v = r.U8();
            if (v != Version) throw new FormatException($"stub snapshot version {v}, expected {Version}");
            _tick = r.I32();
            _nextId = r.I32();
            for (int s = 0; s < Players; s++)
            {
                var p = new Pawn { Present = r.Bool(), Id = r.I32() };
                p.X = r.F32(); p.Y = r.F32(); p.Z = r.F32();
                p.VX = r.F32(); p.VY = r.F32(); p.VZ = r.F32();
                p.Yaw = r.I32(); p.ViewPitch = r.I32();
                p.OnGround = r.Bool();
                p.Teleport = r.U8();
                _p[s] = p;
            }
            _events.Clear();
        }
    }
}
