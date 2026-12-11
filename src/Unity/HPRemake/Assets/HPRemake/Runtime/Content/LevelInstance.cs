using System.Collections.Generic;
using Unreal.Formats.Levels;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>What one placed actor became in the scene (browser labels, class filter, inspector).</summary>
    public sealed class ActorView : MonoBehaviour
    {
        public string ActorName;
        public string ClassName;
        /// <summary>Class chain, most derived first ("Harry > baseHarry > PlayerPawn > Pawn > Actor").</summary>
        public string ClassChain;
        public bool Hidden;
        public byte DrawType;
        /// <summary>
        /// Number of ULevel.Actors slots that hold this actor. HP1 maps repeat 212 actors (M0 open item). The engine
        /// keeps the repeats: ULevel::Serialize (Engine.dll!0xae940) and ULevel::PostLoad (0xae610) do not de-duplicate,
        /// and URender::SetupDynamics (Render.dll!0x1235 → loop over Level->Actors at 0x2f882) walks every slot, so a
        /// repeated actor is set up (drawn) once per slot. Visually identical for the classes concerned (brushes, opaque
        /// pickups, lights, triggers); the scene keeps one object and records the count here. For M2: the engine ticks
        /// per slot as well (ULevel::Tick iterates the same array) — to be confirmed when the tick is ported.
        /// </summary>
        public int SlotCount = 1;
        public int LevelIndex;
        public ActorProps Props;
        public UnrealAnimator Animator;
        /// <summary>Why the actor is not drawn the original way (or null).</summary>
        public string Note;
        /// <summary>
        /// K6 (owner 2026-11-13): the simulated actor's Location (Unreal space), where UE1 sets up its mesh lighting
        /// (URender SetupForActor uses Actor->Location). Set by the presenter once the simulation moves the actor; the
        /// mesh origin (transform) can sit at the feet, inside the floor's solid leaf, which lit a walking NPC with zone 0's
        /// ambient (dark blue) whenever a 2 s relight caught it there.
        /// </summary>
        public bool HasLightLocation;
        public float LightX, LightY, LightZ;
    }

    /// <summary>One BSP batch (zone × material) with the polygons in vertex order, for lighting modes that re-bake UVs.</summary>
    public sealed class BspBatch
    {
        public int Zone;
        public MeshRenderer Renderer;
        public UnityEngine.Mesh Mesh;
        /// <summary>Per submesh: the polygons whose vertices fill that submesh (in order).</summary>
        public List<List<BspPolygon>> Polygons = new List<List<BspPolygon>>();
        /// <summary>Per submesh: material as built for the unlit/modern modes.</summary>
        public Material[] BaseMaterials;
        public string[] Textures;
        public uint[] Flags;
    }

    /// <summary>A light actor as the lighting modes see it (values with class defaults applied).</summary>
    public sealed class LightInfo
    {
        public string Name;
        public int ExportRef;
        public Vec3 Location;
        public Rotator Rotation;
        public byte LightType, LightEffect, Brightness, Hue, Saturation, Radius, Cone;
        public ActorView View;
    }

    /// <summary>Statistics of one level build (tour CSV, browser status line).</summary>
    public sealed class LevelStats
    {
        public string Map;
        public int Actors, ActorSlots, DuplicateSlots, BspPolygons, BspBatches, BspTriangles, Zones;
        public int MeshActors, SpriteActors, Movers, Lights, Gizmos, HiddenActors, Errors;
        public int Textures, Meshes, Materials;
        public double LoadMs, ParseMs, DecodeMs, BuildMs;
        public long ManagedBytes, NativeBytes;
        public string SkyZone;
        public List<string> Problems = new List<string>();
    }

    /// <summary>Root of an assembled level.</summary>
    public sealed class LevelInstance : MonoBehaviour
    {
        public string MapName;
        public LevelMap Map;
        public Model Model;
        public GameContentSource Source;
        public LevelStats Stats = new LevelStats();
        public readonly List<ActorView> Actors = new List<ActorView>();
        public readonly List<BspBatch> Bsp = new List<BspBatch>();
        public readonly List<LightInfo> Lights = new List<LightInfo>();
        /// <summary>Per BSP zone: the zone actor's effective properties (zone 0 = LevelInfo, ULevel::GetZoneActor).</summary>
        public ActorProps[] ZoneActors;
        public Transform BspRoot, ActorRoot, GizmoRoot;
        public ActorView SkyZone;
        /// <summary>HP3 (UE2, H3.4): the level's static lights and zone ambient for mesh actors (characters); null for UE1 levels.</summary>
        public Unreal.Formats.Levels.Lighting.Ue2ActorLighting Ue2ActorLights;
        public Ue2LevelResources Ue2Resources { get; internal set; }
        /// <summary>PF_Mirrored planes (HP2; MirrorRig).</summary>
        public readonly List<MirrorSurface> Mirrors = new List<MirrorSurface>();
        /// <summary>Where the player starts (PlayerStart, else the placed player pawn): Unity position + Unreal rotator.</summary>
        public Vector3 StartPosition;
        public Rotator StartRotation;
        public string StartActor;
        public Bounds Bounds;

        public bool GizmosVisible
        {
            get => GizmoRoot != null && GizmoRoot.gameObject.activeSelf;
            set { if (GizmoRoot != null) GizmoRoot.gameObject.SetActive(value); }
        }

        /// <summary>Destroys the scene objects (cached textures/meshes stay in the content source).</summary>
        public void Unload()
        {
            ReleaseResources();
            UnityObjects.Destroy(gameObject);
        }

        /// <summary>
        /// Frees the Unity objects this level created itself (BSP meshes, mover meshes, lighting textures, lit mesh
        /// copies). Called explicitly because OnDestroy does not run for DestroyImmediate in edit mode (batch tour).
        /// </summary>
        public void ReleaseResources()
        {
            foreach (var b in Bsp) if (b.Mesh != null) UnityObjects.Destroy(b.Mesh);
            Bsp.Clear();
            foreach (var mf in GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null && (mf.sharedMesh.name.EndsWith("(instance)") || mf.GetComponentInParent<ActorView>() != null && mf.name == "Brush"))
                    UnityObjects.Destroy(mf.sharedMesh);
            var fl = GetComponent<FaithfulLighting.Data>();
            if (fl != null) fl.Release();
        }

        void OnDestroy() => ReleaseResources();
    }
}
