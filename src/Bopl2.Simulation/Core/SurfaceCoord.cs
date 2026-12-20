namespace Bopl2.Sim
{
    /// <summary>
    /// Conversion between the game's own coordinate along a platform outline and the one the simulation uses.
    ///
    /// The game (<c>StickyRoundedRectangle.LocalPlayerPosFromPos</c> / <c>PositionFromLocalPlayerPos</c>) measures
    /// a point on the outline as a fraction of the loop in [0, 1). The simulation measures it as an arc length in
    /// [0, perimeter), so that speeds, widths and distances along the outline are in world units whatever the size
    /// of the platform. Every call into the game converts here, in one place, and nowhere else.
    /// </summary>
    public static class SurfaceCoord
    {
        /// <summary>Arc length wrapped into [0, perimeter). A non-positive perimeter gives zero.</summary>
        public static F Wrap(F arc, F perimeter)
        {
            if (perimeter <= F.Zero) return F.Zero;
            F r = arc % perimeter;
            if (r < F.Zero) r += perimeter;
            return r;
        }

        /// <summary>The game's fraction of the loop (any value, wrapped into [0, 1)) to an arc length.</summary>
        public static F ToArc(F fraction, F perimeter)
        {
            if (perimeter <= F.Zero) return F.Zero;
            return Wrap(Wrap(fraction, F.One) * perimeter, perimeter);
        }

        /// <summary>Unit tangent of a platform outline at an arc length, towards increasing arc length.</summary>
        public static FV2 Tangent(IGameView view, int platform, F arc)
        {
            if (!view.SurfacePerimeter(platform, out var per)) return FV2.Right;
            F eps = F.Milli(100);
            var a = view.SurfacePoint(platform, Wrap(arc - eps, per), F.Zero);
            var b = view.SurfacePoint(platform, Wrap(arc + eps, per), F.Zero);
            return (b - a).NormalizedOr(FV2.Right);
        }

        /// <summary>An arc length (any value, wrapped around the loop) to the game's fraction in [0, 1).</summary>
        public static F ToFraction(F arc, F perimeter)
        {
            if (perimeter <= F.Zero) return F.Zero;
            F f = Wrap(arc, perimeter) / perimeter;
            return f >= F.One ? F.Zero : f;
        }
    }
}
