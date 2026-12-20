namespace Bopl2.Sim
{
    /// <summary>
    /// A point that is either fixed in the world or glued to a platform's outline (arc length + height above
    /// the surface), so it follows the platform when the platform springs, rotates, is pushed or changes size (it
    /// keeps its fraction of the loop then, as a body standing on the platform does).
    ///
    /// Used wherever a power remembers "where a slime is / should be" relative to the terrain: the Fatum ghost
    /// and the Soleil chalk circle. Mutable value type: keep it in arrays, never in a List.
    /// </summary>
    public struct SurfaceAnchor
    {
        /// <summary>Platform handle, or -1 for a world-fixed point.</summary>
        public int Platform;
        /// <summary>Arc length on the outline as it was when the anchor was made (see <see cref="Perimeter"/>).</summary>
        public F Param;
        /// <summary>Perimeter of the outline when the anchor was made (zero if unknown).</summary>
        public F Perimeter;
        public F Lift;
        /// <summary>World position as of the last <see cref="Resolve"/>.</summary>
        public FV2 World;

        public bool Attached => Platform >= 0;

        public static SurfaceAnchor Fixed(FV2 world)
        {
            return new SurfaceAnchor { Platform = -1, World = world };
        }

        public static SurfaceAnchor OnSurface(IGameView view, int platform, F param, F lift)
        {
            view.SurfacePerimeter(platform, out var perimeter);
            var a = new SurfaceAnchor { Platform = platform, Param = param, Perimeter = perimeter, Lift = lift };
            a.World = view.SurfacePoint(platform, param, lift);
            return a;
        }

        /// <summary>Where a slime body is right now: on its ground if it is grounded, else in the world.</summary>
        public static SurfaceAnchor OfSlime(IGameView view, in SlimeView s)
        {
            if (!s.Grounded || s.GroundHandle < 0) return Fixed(s.Position);
            view.SurfacePerimeter(s.GroundHandle, out var perimeter);
            var a = new SurfaceAnchor { Platform = s.GroundHandle, Param = s.GroundParam, Perimeter = perimeter };
            a.Lift = MeasureLift(view, s.GroundHandle, s.GroundParam, s.Position, s.Radius);
            a.World = s.Position;
            return a;
        }

        /// <summary>Height of <paramref name="pos"/> above the outline point at <paramref name="param"/>, clamped to a sane range.</summary>
        public static F MeasureLift(IGameView view, int platform, F param, FV2 pos, F radius)
        {
            var foot = view.SurfacePoint(platform, param, F.Zero);
            return F.Clamp(FV2.Distance(pos, foot), F.Zero, radius * 3);
        }

        /// <summary>
        /// Re-reads the world position (at the same fraction of the loop if the platform changed size); an anchor
        /// whose platform vanished stays where it last was.
        /// </summary>
        public FV2 Resolve(IGameView view)
        {
            if (Platform >= 0)
            {
                if (view.SurfacePerimeter(Platform, out var perimeter))
                    World = view.SurfacePoint(Platform, SurfaceCoord.Rescale(Param, Perimeter, perimeter), Lift);
                else Platform = -1;
            }
            return World;
        }
    }
}
