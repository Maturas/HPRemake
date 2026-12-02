using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;

// H3.11 round 4 (hp3next): HGame.HPGenericStudentData (work/hp3/src/HGame/HPGenericStudentData.uc) — the spawn data of
// HPGenericStudentSpawner (the students walking the Hogwarts Express corridors) — and HPGenericStudent's limited life
// (HPGenericStudent.uc 135–170, 372: the despawn delegate, SpawnedBy.SpawnExpired, CannotReachLastRouteGoal).
namespace HP.Game.HP3.HGame
{
    public partial class HPGenericStudentData
    {
        /// <summary>
        /// HPGenericStudentData.SetSpawnedProperties: Super (route placement); a student gets no shadow, its spawner,
        /// prefect by PrefectSpawnChance, age (prefects older), gender, house, a limited life of MinLifeSpan + Rand(Max −
        /// Min) when MaxLifeSpan is set, walk or run (StudentMovementMode, random once per data object), the get-out-of-
        /// my-way priority, the bump-line set, then CustomizeGenericStudent.
        /// </summary>
        public override bool SetSpawnedProperties(GenericMobileSpawner Spawner, Actor SpawnedActor)
        {
            if (!base.SetSpawnedProperties(Spawner, SpawnedActor)) return false;
            if (SpawnedActor is HPGenericStudent S)
            {
                S.KWRemoveShadow();
                S.SpawnedBy = Spawner;
                if (PrefectSpawnChance > 0f)
                    S.IsPrefect = S.Rand(100) < PrefectSpawnChance ? HPGenericStudent.EIsPrefect.Student_Prefect : HPGenericStudent.EIsPrefect.Student_Regular;
                if (StudentAge == ESpawnStudentAge.StudentAge_Random)
                    S.StudentAge = S.IsPrefect != HPGenericStudent.EIsPrefect.Student_Prefect
                        ? (HPGenericStudent.EStudentAge)(S.Rand(2) + 1)
                        : HPGenericStudent.EStudentAge.StudentAge_Older;
                S.Gender = SpawnGender == ESpawnGender.Gender_Random ? (HPGenericStudent.EGender)(S.Rand(2) + 1) : (HPGenericStudent.EGender)SpawnGender;
                S.House = SpawnHouse == ESpawnHouse.SpawnHouse_Random ? (HPGenericStudent.EHouse)(S.Rand(4) + 1) : (HPGenericStudent.EHouse)SpawnHouse;
                if (MaxLifeSpan != 0)
                {
                    S.bLimitedLife = true;
                    S.fLifeTime = MinLifeSpan + S.Rand(MaxLifeSpan - MinLifeSpan);
                }
                // The original writes the random pick into this (shared) data object once. The data objects are map
                // subobjects outside the snapshot, so the pick is also kept on the spawner (snapshot state; not the original).
                int di = Spawner.SpawnerDataArray.IndexOf(this);
                if (StudentMovementMode == EStudentMovement.StudentMovement_Random && di >= 0 && di < Spawner.SpawnerDataMovementPick.Count && Spawner.SpawnerDataMovementPick[di] != 0)
                    StudentMovementMode = (EStudentMovement)Spawner.SpawnerDataMovementPick[di];
                if (StudentMovementMode == EStudentMovement.StudentMovement_Random)
                {
                    StudentMovementMode = (EStudentMovement)(S.Rand(2) + 1);
                    if (di >= 0)
                    {
                        while (Spawner.SpawnerDataMovementPick.Count <= di) Spawner.SpawnerDataMovementPick.Add(0);
                        Spawner.SpawnerDataMovementPick[di] = (int)StudentMovementMode;
                    }
                }
                S.SetWalking(StudentMovementMode != EStudentMovement.StudentMovement_Run);
                S.GetOutOfMyWayPriority = GetOutOfTheWayPriority;
                SetBumpLineSet(SpawnedActor);
                S.CustomizeGenericStudent();
            }
            return true;
        }

        /// <summary>HPGenericStudentData.SetBumpLineSet: a set given → the student uses it, at random.</summary>
        public virtual void SetBumpLineSet(Actor SpawnedActor)
        {
            if (SpawnedActor == null || string.IsNullOrEmpty(BumpLineSet)) return;
            if (SpawnedActor is HPGenericStudent S)
            {
                S.BumpLineSet = BumpLineSet;
                S.bUseBumpLine = true;
                S.bDoRandomBumpLine = true;
            }
        }
    }

    public partial class HPPawn
    {
        /// <summary>HGame.HPPawn.GiveDamageToBase: false (FB1126 T15, Pawn.BaseChange).</summary>
        public virtual bool GiveDamageToBase(Actor Base) => false;
    }

    public partial class HPGenericStudent
    {
        /// <summary>HPGenericStudent.PreCutPossess: Super; off the despawn list.</summary>
        public override void Global_PreCutPossess()
        {
            base.Global_PreCutPossess();
            Hp3Game.DespawnDel(XLevel)?.RemoveActor(this);
        }

        /// <summary>HPGenericStudent.PostCutUnPossess: Super; a limited life goes back on the despawn list.</summary>
        public override void Global_PostCutUnPossess()
        {
            base.Global_PostCutUnPossess();
            if (bLimitedLife) Hp3Game.DespawnDel(XLevel)?.AddActor(this, fLifeTime);
        }

        /// <summary>HPGenericStudent.SafeForDespawn: KWPawn's (out of view) or too far from Harry.</summary>
        public override bool SafeForDespawn() => base.SafeForDespawn() || TooFarFromHarry(Location);

        /// <summary>HPGenericStudent.CannotReachLastRouteGoal: its life ends now (despawned when safe).</summary>
        public override void CannotReachLastRouteGoal()
        {
            fLifeTime = 0f;
            bLimitedLife = true;
        }
    }
}
