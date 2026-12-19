namespace Bopl2.Sim
{
    /// <summary>
    /// Every gameplay number of Bopl², in one place. These are constants of the simulation: they are never read
    /// from configuration files, so all players of an online match always run identical rules.
    ///
    /// Units: world units (u) and seconds. One slime is about 1.5 u wide; native references measured from the
    /// game's defaults: walk speed 19 u/s, jump 30 u/s, terminal fall 27 u/s.
    /// </summary>
    public static class Tuning
    {
        public static class Contour
        {
            public static readonly F Cooldown = F.FromInt(7);
            /// <summary>When cast in the air, how far below the caster a platform can be slammed.</summary>
            public static readonly F AirReach = F.Ratio(15, 2);
            public static readonly F FizzleCooldown = F.One;
            /// <summary>Front speed along the outline: faster than walking, slower than a dash.</summary>
            public static readonly F Speed = F.FromInt(24);
            public static readonly F FrontHalfWidth = F.Milli(550);
            public static readonly F CrestHalfWidth = F.Milli(1200);
            public static readonly F LaunchNormal = F.FromInt(24);
            public static readonly F LaunchTangent = F.FromInt(7);
            public static readonly F CrestLaunch = F.FromInt(38);
            public static readonly F ObjectReach = F.Milli(1400);
            public static readonly F ObjectMaxSpeed = F.FromInt(6);
            public static readonly F ObjectLaunchNormal = F.FromInt(18);
            public static readonly F ObjectLaunchTangent = F.FromInt(5);
        }
    }
}
