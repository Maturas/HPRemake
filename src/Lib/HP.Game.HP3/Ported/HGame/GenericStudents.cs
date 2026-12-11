using HP.Sim;
using HP.Sim.Engine;

// H3.5 (hp3dev5): HGame.HPGenericStudent's random appearance (work/hp3/src/HGame/HPGenericStudent.uc) — the generic
// students of the hubs and classrooms (HP3_GroundsDADA's DADA class) pick gender, skin colour, house, prefect and age
// at random, then their body mesh, a hair actor on the head bone and the skins of every slot (uniform, cloak, face,
// eyes, hands, sash).
// UE2 Actor.Skins is kept in HP.Sim's Actor.MultiSkins (8 slots, Skins[i] = material slot i; the students use 0–7).
// The material tables are the class defaults (HGame.HPGenericStudent.default.MaleHairArray … HandsArray, data
// references): the scaffold's typed Material lists stay unassigned, so the port indexes these path tables.
// The vendor states (Luring … PostVendorTransaction): VendorStudents.cs (H3.27). (The despawn delegate and spawner:
// StudentSpawning.cs, H3.11.)
namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        /// <summary>kwGame.KWPawn.SetActorMeshes: Target.LinkMesh(the named mesh); a skin name other than "none" goes to
        /// Skins[0]. Not the original: DynamicLoadObject's existence check is not made (the presenter reports a missing mesh).</summary>
        public virtual void SetActorMeshes(Actor Target, string meshname, string SkinName = default)
        {
            if (Target == null || string.IsNullOrEmpty(meshname)) return;
            Target.Mesh = meshname;
            if (!string.IsNullOrEmpty(SkinName) && SkinName != "none") Target.MultiSkins[0] = SkinName;
        }
    }

    public partial class KWDecoration
    {
        /// <summary>Engine.Decoration.default.DrawType = DT_Mesh (HP3 Engine.u; HP.Sim's Decoration is the UE1 one without
        /// it): spawned decorations — the students' hair actors — are meshes.</summary>
        partial void OnConstructed() { DrawType = EDrawType.DT_Mesh; }
    }
}

namespace HP.Game.HP3.HGame
{
    using HP.Game.HP3.kwGame;

    public partial class HPGenericStudent
    {
        // HGame.HPGenericStudent.default.* material tables (paths).
        static readonly string[] MaleHair = Hair("HPCharTextures.Generic_Students.HP3GenMale_Hair");
        static readonly string[] FemaleHair = Hair("HPCharTextures.Generic_Students.HP3GenFem_Hair");
        static readonly string[] MaleFace = { G + "HP3GenMale_FaceBlack", G + "HP3GenMale_FaceBrown", G + "HP3GenMale_FaceWhite" };
        static readonly string[] FemaleFace = { G + "HP3GenFem_FaceBlack", G + "HP3GenFem_FaceBrown", G + "HP3GenFem_FaceWhite" };
        static readonly string[] MaleUpper = Houses("HP3GenMale_Cloak", "S");
        static readonly string[] MaleLower = Houses("HP3GenMale_Cloak", "2S");
        static readonly string[] MaleUniform = Houses("HP3GenMale_Uniform", "");
        static readonly string[] MalePrefect = Houses("HP3GenMale_Cloak", "PrefectS");
        static readonly string[] MaleSash = Houses("HP3GenMale_Sash", "");
        // FemaleUpperUniformArray[1] is spelled "HP3GenFem_CloakHufs" in the defaults (package names are case-insensitive).
        static readonly string[] FemaleUpper = Houses("HP3GenFem_Cloak", "S");
        static readonly string[] FemaleLower = Houses("HP3GenFem_Cloak", "2S");
        static readonly string[] FemaleUniform = Houses("HP3GenFem_Uniform", "");
        static readonly string[] FemalePrefect = Houses("HP3GenFem_Cloak", "PrefectS");
        static readonly string[] FemaleSash = Houses("HP3GenFem_Sash", "");
        static readonly string[] Eyes = { "HPCharTextures.Discard.at_gen_eye_green", "HPCharTextures.Discard.at_gen_eye_blue", "HPCharTextures.Discard.at_gen_eye_brown" };
        static readonly string[] Hands = { G + "HP3Gen_HandsLegsBlack", G + "HP3Gen_handsLegsBrown", G + "HP3Gen_handsLegsWhite" };
        const string G = "HPCharTextures.Generic_Students.";

        static string[] Hair(string prefix)
        {
            var colours = new[] { "Black", "Brunette", "Blond", "Redhead" };
            var r = new string[12];
            for (int s = 0; s < 3; s++)
                for (int c = 0; c < 4; c++) r[s * 4 + c] = $"{prefix}0{s + 1}_{colours[c]}";
            return r;
        }

        static string[] Houses(string prefix, string suffix) =>
            new[] { G + prefix + "Gry" + suffix, G + prefix + "Huf" + suffix, G + prefix + "Rav" + suffix, G + prefix + "Sly" + suffix };

        /// <summary>HPGenericStudent.PostBeginPlay: force the first lure line; Super; a limited life goes on the despawn list.</summary>
        public override void Global_PostBeginPlay()
        {
            bForceLureDialog = true;
            base.Global_PostBeginPlay();
            if (bLimitedLife) Hp3Game.DespawnDel(XLevel)?.AddActor(this, fLifeTime);
        }

        /// <summary>HPGenericStudent.TooFarFromHarry: farther than TooFar from the player hero.</summary>
        public virtual bool TooFarFromHarry(Vector Loc)
        {
            var hero = Level?.PlayerHeroActor;
            return hero != null && (Loc - hero.Location).Size() > TooFar;
        }

        /// <summary>HPGenericStudent.Destroyed: the hair actor goes too; the spawner hears of it (SpawnExpired); Super
        /// (HPCharacter.Destroyed through the base call).</summary>
        public override void Global_Destroyed()
        {
            if (HairActor != null && !HairActor.bDeleteMe) HairActor.Destroy();
            SpawnedBy?.SpawnExpired(this);
            base.Global_Destroyed();
        }

        /// <summary>HPGenericStudent.SetUpBumpLines: the bump-line prefix from house (s/g), age (Y/O) and gender (M/F).</summary>
        public virtual void SetUpBumpLines()
        {
            if (string.IsNullOrEmpty(BumpLineSet) || !string.IsNullOrEmpty(BumpLineSetPrefix)) return;
            BumpLineSetPrefix = (BumpLineSetPrefix ?? "") + (House == EHouse.House_Sly ? "s" : "g");
            BumpLineSetPrefix += StudentAge == EStudentAge.StudentAge_Younger ? "Y" : "O";
            BumpLineSetPrefix += Gender == EGender.Gender_Male ? "M" : "F";
        }

        /// <summary>
        /// HPGenericStudent.CustomizeGenericStudent: random gender (1–2), skin colour (1–3), house (1–4), prefect
        /// (Rand(100) &gt; PrefectSpawnChance → regular, else prefect and older), age; a new hair actor (HPDecoration, no
        /// collision) with a random style's mesh on Body_Head; hair colour random (black for skin colour 1); the uniform,
        /// face, eyes (random of 3; the third for skin colour 1) and hands skins; prefects get the prefect cloak and sash.
        /// </summary>
        public virtual void CustomizeGenericStudent()
        {
            if (bDeleteMe) return;
            if (bLimitedLife) Hp3Game.DespawnDel(XLevel)?.AddActor(this, fLifeTime);
            if (Gender == EGender.Gender_Random) Gender = (EGender)(Rand(2) + 1);
            if (SkinColor == ESkinColor.SkinColor_Random) SkinColor = (ESkinColor)(Rand(3) + 1);
            if (House == EHouse.House_Random) House = (EHouse)(Rand(4) + 1);
            if (IsPrefect == EIsPrefect.Student_PrefectRandom)
            {
                int randomnumber = Rand(100);
                if (randomnumber > PrefectSpawnChance) IsPrefect = EIsPrefect.Student_Regular;
                else
                {
                    IsPrefect = EIsPrefect.Student_Prefect;
                    StudentAge = EStudentAge.StudentAge_Older;
                }
            }
            if (StudentAge == EStudentAge.StudentAge_Random) StudentAge = (EStudentAge)(Rand(2) + 1);
            if (HairActor != null && !HairActor.bDeleteMe) HairActor.Destroy();
            HairActor = Spawn<HPDecoration>();
            HairActor?.SetCollision(false, false, false);
            bool female = Gender == EGender.Gender_Female;
            bool prefect = IsPrefect == EIsPrefect.Student_Prefect;
            SetActorMeshes(this, BodyMeshArray[female ? (prefect ? 3 : 1) : (prefect ? 2 : 0)]);
            if (HairStyle == EHairStyle.HairStyle_Random) HairStyle = (EHairStyle)(Rand(3) + 1);
            int style = (int)HairStyle - 1;
            SetActorMeshes(HairActor, (female ? FemaleHairMeshArray : MaleHairMeshArray)[style]);
            if (HairActor != null) AttachToBone(HairActor, "Body_Head");
            if (HairColor == EHairColor.HairColor_Random)
                HairColor = SkinColor != ESkinColor.SkinColor_Black ? (EHairColor)(Rand(4) + 1) : EHairColor.HairColor_Black;
            int house = (int)House - 1, skin = (int)SkinColor - 1;
            if (HairActor != null) HairActor.MultiSkins[0] = (female ? FemaleHair : MaleHair)[style * 4 + (int)HairColor - 1];
            MultiSkins[0] = (female ? FemaleUpper : MaleUpper)[house];
            MultiSkins[1] = (female ? FemaleLower : MaleLower)[house];
            MultiSkins[2] = (female ? FemaleUniform : MaleUniform)[house];
            MultiSkins[3] = (female ? FemaleFace : MaleFace)[skin];
            MultiSkins[5] = SkinColor != ESkinColor.SkinColor_Black ? Eyes[Rand(3)] : Eyes[2];
            MultiSkins[6] = Hands[skin];
            if (prefect)
            {
                MultiSkins[0] = (female ? FemalePrefect : MalePrefect)[house];
                MultiSkins[7] = (female ? FemaleSash : MaleSash)[house];
            }
            SetUpBumpLines();
        }

        public partial class StateIdle
        {
            /// <summary>StateIdle.BeginState: Super (the bump notification of the controller: not ported).</summary>
            public override void BeginState(Actor self) => base.BeginState(self);

            /// <summary>StateIdle.Tick: Global.Tick; the vendor lure check (bIsVendor, H3.27: VendorStudents.cs).</summary>
            public override void Tick(Actor self, float DeltaTime)
            {
                var s = (HPGenericStudent)self;
                s.Global_Tick(DeltaTime);
                s.VendorLureCheck();
            }

            /// <summary>StateIdle.CanPlayFidgets: only while walking.</summary>
            public override bool CanPlayFidgets(KWPawn self) => self.Physics == EPhysics.PHYS_Walking;

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>StateIdle code: Begin: CustomizeGenericStudent; LastLureProxCheck = now. Loop: LoopAnim(IdleAnimName,
            /// 0.8–1.2, tween 0.5, channel 0).</summary>
            public override int Code(Actor a, int pc)
            {
                var s = (HPGenericStudent)a;
                if (pc == 0)
                {
                    s.CustomizeGenericStudent();
                    s.LastLureProxCheck = s.Level.TimeSeconds;
                }
                s.LoopAnim(s.IdleAnimName, s.RandRange(0.8f, 1.2f), 0.5f);
                return Stop;
            }
        }
    }
}
