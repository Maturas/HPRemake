using System.Collections.Generic;

namespace Unreal.Formats.Script
{
    /// <summary>UProperty flags (CPF_*), stock UE1 values; checked on HP1 bytes (Core.dll!0x6c8a0 tests 0x20 for RepOffset).</summary>
    public static class PropertyFlagBits
    {
        public const uint Edit = 0x1, Const = 0x2, Input = 0x4, ExportObject = 0x8, OptionalParm = 0x10,
            Net = 0x20, ConstRef = 0x40, Parm = 0x80, OutParm = 0x100, SkipParm = 0x200, ReturnParm = 0x400,
            CoerceParm = 0x800, Native = 0x1000, Transient = 0x2000, Config = 0x4000, Localized = 0x8000,
            Travel = 0x10000, EditConst = 0x20000, GlobalConfig = 0x40000, OnDemand = 0x100000, New = 0x200000,
            NeedCtorLink = 0x400000;

        static readonly KeyValuePair<uint, string>[] Names =
        {
            P(Edit, "Edit"), P(Const, "Const"), P(Input, "Input"), P(ExportObject, "ExportObject"),
            P(OptionalParm, "OptionalParm"), P(Net, "Net"), P(ConstRef, "ConstRef"), P(Parm, "Parm"),
            P(OutParm, "OutParm"), P(SkipParm, "SkipParm"), P(ReturnParm, "ReturnParm"), P(CoerceParm, "CoerceParm"),
            P(Native, "Native"), P(Transient, "Transient"), P(Config, "Config"), P(Localized, "Localized"),
            P(Travel, "Travel"), P(EditConst, "EditConst"), P(GlobalConfig, "GlobalConfig"), P(OnDemand, "OnDemand"),
            P(New, "New"), P(NeedCtorLink, "NeedCtorLink"),
        };

        public static string Describe(uint flags) => FlagText.Describe(flags, Names);
        static KeyValuePair<uint, string> P(uint b, string n) => new KeyValuePair<uint, string>(b, n);
    }

    /// <summary>UFunction flags (FUNC_*), stock UE1 values (Core.dll!0x2c400 tests 0x40 for RepOffset).</summary>
    public static class FunctionFlagBits
    {
        public const uint Final = 0x1, Defined = 0x2, Iterator = 0x4, Latent = 0x8, PreOperator = 0x10,
            Singular = 0x20, Net = 0x40, NetReliable = 0x80, Simulated = 0x100, Exec = 0x200, Native = 0x400,
            Event = 0x800, Operator = 0x1000, Static = 0x2000, NoExport = 0x4000, Const = 0x8000, Invariant = 0x10000,
            // UE2 (HP3 v129; UT2004 numbering, **verified** only for Delegate: GUI.u delegates carry 0x100000).
            Public = 0x20000, Private = 0x40000, Protected = 0x80000, Delegate = 0x100000;

        static readonly KeyValuePair<uint, string>[] Names =
        {
            P(Final, "Final"), P(Defined, "Defined"), P(Iterator, "Iterator"), P(Latent, "Latent"),
            P(PreOperator, "PreOperator"), P(Singular, "Singular"), P(Net, "Net"), P(NetReliable, "NetReliable"),
            P(Simulated, "Simulated"), P(Exec, "Exec"), P(Native, "Native"), P(Event, "Event"), P(Operator, "Operator"),
            P(Static, "Static"), P(NoExport, "NoExport"), P(Const, "Const"), P(Invariant, "Invariant"),
            P(Public, "Public"), P(Private, "Private"), P(Protected, "Protected"), P(Delegate, "Delegate"),
        };

        public static string Describe(uint flags) => FlagText.Describe(flags, Names);
        static KeyValuePair<uint, string> P(uint b, string n) => new KeyValuePair<uint, string>(b, n);
    }

    /// <summary>UClass flags (CLASS_*), stock UE1 values.</summary>
    public static class ClassFlagBits
    {
        public const uint Abstract = 0x1, Compiled = 0x2, Config = 0x4, Transient = 0x8, Parsed = 0x10,
            Localized = 0x20, SafeReplace = 0x40, RuntimeStatic = 0x80, NoExport = 0x100, NoUserCreate = 0x200,
            PerObjectConfig = 0x400, NativeReplication = 0x800;

        static readonly KeyValuePair<uint, string>[] Names =
        {
            P(Abstract, "Abstract"), P(Compiled, "Compiled"), P(Config, "Config"), P(Transient, "Transient"),
            P(Parsed, "Parsed"), P(Localized, "Localized"), P(SafeReplace, "SafeReplace"),
            P(RuntimeStatic, "RuntimeStatic"), P(NoExport, "NoExport"), P(NoUserCreate, "NoUserCreate"),
            P(PerObjectConfig, "PerObjectConfig"), P(NativeReplication, "NativeReplication"),
        };

        public static string Describe(uint flags) => FlagText.Describe(flags, Names);
        static KeyValuePair<uint, string> P(uint b, string n) => new KeyValuePair<uint, string>(b, n);
    }

    /// <summary>Probe function names by bit (NAME_PROBEMIN = 300 + bit) for UState.ProbeMask/IgnoreMask.</summary>
    public static class ProbeNames
    {
        /// <summary>UE1 (HP1/HP2) UnNames.h order.</summary>
        public static readonly string[] UE1 =
        {
            "Spawned", "Destroyed", "GainedChild", "LostChild", "Probe4", "Probe5", "Trigger", "UnTrigger", "Timer",
            "HitWall", "Falling", "Landed", "ZoneChange", "Touch", "UnTouch", "Bump", "BeginState", "EndState",
            "BaseChange", "Attach", "Detach", "ActorEntered", "ActorLeaving", "KillCredit", "AnimEnd", "EndedRotation",
            "InterpolateEnd", "EncroachingOn", "EncroachedBy", "FootZoneChange", "HeadZoneChange", "PainTimer",
            "SpeechTimer", "MayFall", "Probe34", "Die", "Tick", "PlayerTick", "Expired", "Probe39", "SeePlayer",
            "EnemyNotVisible", "HearNoise", "UpdateEyeHeight", "SeeMonster", "SeeFriend", "SpecialHandling",
            "BotDesireability",
        };

        /// <summary>
        /// UE2 (HP3 v129): the hard-coded name registration order in HP3 Core.dll (UTF-16 string table starting at
        /// "Spawned"), names 300..357; bits 58..63 have no probe name.
        /// </summary>
        public static readonly string[] UE2 =
        {
            "Spawned", "Destroyed", "GainedChild", "LostChild", "Probe4", "Probe5", "Trigger", "UnTrigger", "Timer",
            "HitWall", "Falling", "Landed", "PhysicsVolumeChange", "Touch", "UnTouch", "Bump", "BeginState", "EndState",
            "BaseChange", "Attach", "Detach", "ActorEntered", "ActorLeaving", "ZoneChange", "AnimEnd", "EndedRotation",
            "InterpolateEnd", "EncroachingOn", "EncroachedBy", "NotifyTurningInPlace", "HeadVolumeChange", "PostTouch",
            "PawnEnteredVolume", "MayFall", "CheckDirectionChange", "PawnLeavingVolume", "PhysicsChangedFor",
            "ActorEnteredVolume", "ActorLeavingVolume", "Tick", "PlayerTick", "ModifyVelocity", "CheckMovementTransition",
            "SeePlayer", "EnemyNotVisible", "HearNoise", "UpdateEyeHeight", "SeeMonster", "SeeFriend", "SpecialHandling",
            "BotDesireability", "NotifyBump", "NotifyPhysicsVolumeChange", "AIHearSound", "NotifyHeadVolumeChange",
            "NotifyLanded", "NotifyHitWall", "PostNetReceive",
        };

        public static string[] ForVersion(int packageVersion) => packageVersion >= ScriptObjectReader.UE2Version ? UE2 : UE1;
    }

    /// <summary>UState flags (STATE_*).</summary>
    public static class StateFlagBits
    {
        public const uint Editable = 0x1, Auto = 0x2, Simulated = 0x4;
    }

    static class FlagText
    {
        public static string Describe(uint flags, KeyValuePair<uint, string>[] names)
        {
            var parts = new List<string>();
            uint known = 0;
            foreach (var kv in names)
            {
                known |= kv.Key;
                if ((flags & kv.Key) != 0) parts.Add(kv.Value);
            }
            uint rest = flags & ~known;
            if (rest != 0) parts.Add("0x" + rest.ToString("X"));
            return string.Join("|", parts);
        }
    }
}
