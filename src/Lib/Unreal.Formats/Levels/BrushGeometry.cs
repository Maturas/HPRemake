using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>Brush actor placement: ABrush transform properties (Engine Brush.uc MainScale/PostScale, Actor PrePivot).</summary>
    public struct BrushTransform
    {
        public Vec3 Location, PrePivot, MainScale, PostScale;
        public Rotator Rotation;
        /// <summary>Non-zero SheerRate in MainScale/PostScale (shear is not applied).</summary>
        public bool HasSheer;

        public static BrushTransform Of(PlacedActor a)
        {
            var p = a.Properties;
            var t = new BrushTransform { MainScale = new Vec3(1, 1, 1), PostScale = new Vec3(1, 1, 1) };
            if (p.TryGetVector("Location", out var x, out var y, out var z)) t.Location = new Vec3(x, y, z);
            if (p.TryGetVector("PrePivot", out x, out y, out z)) t.PrePivot = new Vec3(x, y, z);
            if (p.TryGetRotator("Rotation", out var pi, out var ya, out var ro)) t.Rotation = new Rotator(pi, ya, ro);
            t.MainScale = ReadScale(p, "MainScale", ref t.HasSheer);
            t.PostScale = ReadScale(p, "PostScale", ref t.HasSheer);
            return t;
        }

        // Core Object.uc: struct Scale { vector Scale; float SheerRate; enum ESheerAxis SheerAxis; } = 17 bytes (SerializeBin).
        static Vec3 ReadScale(PropertyList p, string name, ref bool sheer)
        {
            var t = p.Find(name);
            if (t == null || t.Size < 16) return new Vec3(1, 1, 1);
            var r = new UReader(p.Package.Data, t.ValueOffset, t.ValueOffset + t.Size);
            var s = Vec3.Read(r);
            if (r.F32() != 0f) sheer = true;
            return s;
        }

        /// <summary>
        /// world = Location + PostScale ⊙ R(Rotation) (MainScale ⊙ (local − PrePivot)), the order of
        /// ABrush::BuildCoords (Engine.dll!0x2aa50: PostScale, Rotation, MainScale). Rotation matrix: roll about X,
        /// pitch about Y, yaw about Z (yaw turns +X toward +Y); **uncertain** for pitch/roll signs (HP1 movers use yaw).
        /// </summary>
        public Vec3 ToWorld(Vec3 v)
        {
            var d = v - PrePivot;
            d = new Vec3(d.X * MainScale.X, d.Y * MainScale.Y, d.Z * MainScale.Z);
            d = Rotate(d);
            d = new Vec3(d.X * PostScale.X, d.Y * PostScale.Y, d.Z * PostScale.Z);
            return d + Location;
        }

        public Vec3 NormalToWorld(Vec3 n)
        {
            n = new Vec3(n.X / MainScale.X, n.Y / MainScale.Y, n.Z / MainScale.Z);
            n = Rotate(n);
            n = new Vec3(n.X / PostScale.X, n.Y / PostScale.Y, n.Z / PostScale.Z);
            float l = n.Length;
            return l > 0 ? n * (1f / l) : n;
        }

        public bool Mirrors => MainScale.X * MainScale.Y * MainScale.Z * PostScale.X * PostScale.Y * PostScale.Z < 0;

        /// <summary>The inverse of <see cref="ToWorld"/>: a world point in the brush's own (model) space.</summary>
        public Vec3 ToLocal(Vec3 w)
        {
            var d = w - Location;
            d = new Vec3(d.X / NonZero(PostScale.X), d.Y / NonZero(PostScale.Y), d.Z / NonZero(PostScale.Z));
            d = RotateInverse(d);
            d = new Vec3(d.X / NonZero(MainScale.X), d.Y / NonZero(MainScale.Y), d.Z / NonZero(MainScale.Z));
            return d + PrePivot;
        }

        static float NonZero(float f) => f == 0f ? 1f : f;

        /// <summary>The inverse rotation of <see cref="Rotate"/> (the transpose: dot products with the axes' images).</summary>
        public Vec3 RotateInverse(Vec3 v)
        {
            var x = Rotate(new Vec3(1, 0, 0));
            var y = Rotate(new Vec3(0, 1, 0));
            var z = Rotate(new Vec3(0, 0, 1));
            return new Vec3(Vec3.Dot(v, x), Vec3.Dot(v, y), Vec3.Dot(v, z));
        }

        public Vec3 Rotate(Vec3 v)
        {
            const double k = Math.PI * 2 / 65536;
            double sp = Math.Sin(Rotation.Pitch * k), cp = Math.Cos(Rotation.Pitch * k);
            double sy = Math.Sin(Rotation.Yaw * k), cy = Math.Cos(Rotation.Yaw * k);
            double sr = Math.Sin(Rotation.Roll * k), cr = Math.Cos(Rotation.Roll * k);
            // Images of the local axes.
            double xx = cp * cy, xy = cp * sy, xz = sp;
            double yx = sr * sp * cy - cr * sy, yy = sr * sp * sy + cr * cy, yz = -sr * cp;
            double zx = -(cr * sp * cy + sr * sy), zy = cy * sr - cr * sp * sy, zz = cr * cp;
            return new Vec3((float)(v.X * xx + v.Y * yx + v.Z * zx), (float)(v.X * xy + v.Y * yy + v.Z * zy), (float)(v.X * xz + v.Y * yz + v.Z * zz));
        }
    }

    /// <summary>
    /// Renderable polygons of a brush actor that the engine draws itself (Movers: DT_Brush, not part of the level
    /// BSP). Built from the brush's editor polygons (UPolys/FPoly) in brush space, UVs from FPoly Base/TextureU/
    /// TextureV/Pan (same mapping as BSP surfaces), then placed with <see cref="BrushTransform"/>.
    /// </summary>
    public static class BrushGeometry
    {
        public static List<BspPolygon> Build(LevelMap map, PlacedActor actor, ITextureInfoSource textures)
        {
            var list = new List<BspPolygon>();
            int brushRef = actor.Properties?.GetObject("Brush") ?? 0;
            if (brushRef <= 0) return list;
            var pkg = map.Package;
            var model = Model.Read(pkg, pkg.Exports[brushRef - 1]);
            if (model.PolysRef <= 0) return list;
            var polys = Polys.Read(pkg, pkg.Exports[model.PolysRef - 1]);
            var xf = BrushTransform.Of(actor);
            foreach (var fp in polys.Items)
            {
                if (fp.Vertices.Length < 3 || PolyFlags.IsHidden(fp.PolyFlags)) continue;
                var tex = textures?.Get(pkg, fp.Texture);
                int n = fp.Vertices.Length;
                var bp = new BspPolygon
                {
                    Node = -1, Surf = -1, Vertices = new Vec3[n], UVs = new Vec2[n],
                    Normal = xf.NormalToWorld(fp.Normal), TextureRef = fp.Texture, Texture = tex,
                    PolyFlags = fp.PolyFlags, LightMap = -1,
                };
                for (int k = 0; k < n; k++)
                {
                    int src = xf.Mirrors ? n - 1 - k : k;
                    bp.Vertices[k] = xf.ToWorld(fp.Vertices[src]);
                    bp.UVs[k] = BspGeometry.TexCoord(fp.Vertices[src], fp.Base, fp.TextureU, fp.TextureV, fp.PanU, fp.PanV, tex);
                }
                list.Add(bp);
            }
            return list;
        }
    }
}
