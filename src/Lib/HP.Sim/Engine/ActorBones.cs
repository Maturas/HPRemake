namespace HP.Sim.Engine
{
    public partial class Actor
    {
        /// <summary>
        /// BonePos(BoneName) (KW native on Actor, M4.5): the world position of a bone of the actor's skeletal mesh in its
        /// current animation (<see cref="AnimSequence"/> at <see cref="AnimFrame"/>): Location + PrePivot + the
        /// bAlignBottom drop + the actor rotation applied to the bone's actor-local position (<see cref="IBonePosData"/>),
        /// the same frame as Pawn.UpdateWeaponCoords. **uncertain**: the native's exact transform (RotOrigin, Fatness,
        /// tween blending, aux channels). Without skeletal data (or for an unknown bone) the actor's Location.
        /// </summary>
        public Vector BonePos(Name BoneName)
        {
            if (!(XLevel?.Anims is IBonePosData bd)) return Location;
            if (!bd.TryGetBoneLocal(Mesh, AnimSequence, AnimFrame, BoneName, DrawScale, out var o)) return Location;
            var c = Coords.FromRotation(Rotation);
            var w = new Vector(
                (float)((double)o.X * c.XAxis.X + (double)o.Y * c.YAxis.X + (double)o.Z * c.ZAxis.X),
                (float)((double)o.X * c.XAxis.Y + (double)o.Y * c.YAxis.Y + (double)o.Z * c.ZAxis.Y),
                (float)((double)o.X * c.XAxis.Z + (double)o.Y * c.YAxis.Z + (double)o.Z * c.ZAxis.Z));
            return Location + PrePivot + new Vector(0f, 0f, MeshAlignOffsetZ()) + w;
        }
    }
}
