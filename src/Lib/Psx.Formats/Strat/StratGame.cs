using System;
using System.Collections.Generic;

namespace Psx.Formats.Strat
{
    public enum PsxGame { HP1, HP2 }

    /// <summary>
    /// Per-game constants of the strat VM, all read from the respective EURO1.GAM (load base 0x10000, file offset =
    /// address - 0xF800). HP1 = Philosopher's Stone (SLES-03662), HP2 = Chamber of Secrets (SLES-03972).
    /// The two games share the VM (460 of HP1's 521 handlers byte-identical) but number their globals differently.
    /// </summary>
    public sealed class StratGame
    {
        public PsxGame Game;
        public uint Interpreter;       // run-one-strat loop
        public uint BaseTable;         // ops 0x00..0x44: handler(strat, arg)
        public uint ExtTable;          // ops 0x45..: handler(strat)
        public uint GlobalBase;        // push_global n reads GlobalBase + 4n
        public uint DataBaseVar;       // RAM word holding the XSPD data address (push_dataptr adds it)
        public uint WadLoader;
        public uint MainLoop;
        /// <summary>Global variable names recovered from the debug strat's print lists (HP1_PS1.md §4.3, HP2_PS1.md §4).</summary>
        public Dictionary<int, string> GlobalNames;

        public int ExtOpCount => (int)(BaseTable - ExtTable) / 4;
        public int OpCount => 0x45 + ExtOpCount;

        public const uint LoadBase = 0x10000;
        public const uint FileDelta = 0xF800;

        public static readonly StratGame HP1 = new StratGame
        {
            Game = PsxGame.HP1, Interpreter = 0x36EC4, BaseTable = 0x6B7FC, ExtTable = 0x6B0EC, GlobalBase = 0x7C8C8,
            DataBaseVar = 0x7B528, WadLoader = 0x17754, MainLoop = 0x27028,
            GlobalNames = new Dictionary<int, string>
            {
                [1] = "wgFreezeButtons", [2] = "wgCamFlags", [4] = "wgPlayerFreeze", [5] = "PlayerDesiredYaw",
                [12] = "wgPlayerPossessed", [13] = "wgCamOveride", [14] = "wgPlayerSpd", [15] = "PlayerSpeedX",
                [16] = "PlayerSpeedY", [17] = "PlayerSpeedZ", [18] = "CamDesiredX", [19] = "CamDesiredY", [20] = "CamDesiredZ",
                [25] = "wgCamFocusY", [28] = "wgCamRotated", [55] = "wgPlayerDead", [83] = "wgPlayerRecovering",
            },
        };

        public static readonly StratGame HP2 = new StratGame
        {
            Game = PsxGame.HP2, Interpreter = 0x3C1B0, BaseTable = 0x707B8, ExtTable = 0x70080, GlobalBase = 0x7F7F0,
            DataBaseVar = 0x7E100, WadLoader = 0x17644, MainLoop = 0x28B80,
            GlobalNames = new Dictionary<int, string>
            {
                [12] = "wgCamOveride", [22] = "wgCamFocusY", [24] = "wgCamRotated", [34] = "wgFreezeButtons",
                [35] = "wgPlayerFreeze", [36] = "wgPlayerPossessed", [40] = "wgPlayerSpd", [41] = "PlayerSpeedX",
                [42] = "PlayerSpeedY", [43] = "PlayerSpeedZ", [47] = "wgPlayerDead", [85] = "wgPlayerRecovering",
            },
        };

        public static StratGame For(PsxGame g) => g == PsxGame.HP1 ? HP1 : HP2;

        /// <summary>Handler address of every opcode, read from the executable's two tables.</summary>
        public uint[] ReadHandlers(byte[] exe)
        {
            var o = new uint[OpCount];
            for (int op = 0; op < OpCount; op++)
            {
                uint a = op < 0x45 ? BaseTable + (uint)op * 4 : ExtTable + (uint)(op - 0x45) * 4;
                o[op] = BitConverter.ToUInt32(exe, (int)(a - FileDelta));
            }
            return o;
        }
    }
}
