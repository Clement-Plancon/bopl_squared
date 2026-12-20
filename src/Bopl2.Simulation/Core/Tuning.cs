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

        public static class Fatum
        {
            public static readonly F Cooldown = F.FromInt(8);
            /// <summary>Radius of the pulse around the caster: enemies inside are marked.</summary>
            public static readonly F Radius = F.Ratio(21, 2);
            /// <summary>How far ahead the ghost is projected, and when the bell tolls.</summary>
            public static readonly F Delay = F.Ratio(6, 5);
            /// <summary>The toll strikes a slime whose centre is within this many of its own radii of its ghost.</summary>
            public static readonly F StrikeRadiusScale = F.One;
            public static readonly F FizzleCooldown = F.Ratio(3, 2);
            /// <summary>Most slimes one pulse can mark (8 players and their clones in practice).</summary>
            public const int MaxTargets = 16;
            /// <summary>Points kept per predicted path, for the dotted trail.</summary>
            public const int PathSamples = 12;
            /// <summary>Raycast the predicted flight every N ticks (the segments are joined, nothing is skipped).</summary>
            public const int RaycastEvery = 3;
        }

        public static class Soleil
        {
            public static readonly F Cooldown = F.FromInt(15);
            /// <summary>"Un... deux... trois..." — chimes at 0, Count/3 and 2·Count/3; the Eye opens at Count.</summary>
            public static readonly F Count = F.Ratio(3, 2);
            public static readonly F Gaze = F.Ratio(6, 5);
            /// <summary>Distance a body may drift from its chalk circle before the Eye catches it (half a slime).</summary>
            public static readonly F Tolerance = F.Milli(750);
            public static readonly F FizzleCooldown = F.One;
            public const int MaxWatched = 32;
        }

        public static class Carambole
        {
            /// <summary>Cooldown, counted from the moment the cue-ball status ends.</summary>
            public static readonly F Cooldown = F.FromInt(7);
            public static readonly F Duration = F.FromInt(4);
            public const int Charges = 3;
            /// <summary>Extra reach added to the sum of the two radii (bopls overlap freely, so be generous).</summary>
            public static readonly F ContactSlack = F.Milli(150);
            /// <summary>Slower approaches do not resolve (no accidental taps while walking side by side).</summary>
            public static readonly F MinClosingSpeed = F.FromInt(3);
            /// <summary>1 = perfectly elastic. The game drains launch speed over time, so a touch above 1.</summary>
            public static readonly F Restitution = F.Milli(1100);
            public static readonly F MaxOutSpeed = F.FromInt(45);
            public static readonly F PairLockout = F.Milli(300);
            /// <summary>A grounded body that is struck leaves the ground at least this fast.</summary>
            public static readonly F GroundPop = F.FromInt(7);
            /// <summary>Below this outgoing speed a grounded caster keeps its own footing (it was the striker).</summary>
            public static readonly F KeepFootingSpeed = F.FromInt(4);
            /// <summary>Mass of a loose item relative to a scale-1 slime.</summary>
            public static readonly F ItemMass = F.Milli(350);
            public static readonly F ItemReach = F.Milli(600);
        }

        public static class Verre
        {
            public static readonly F Cooldown = F.FromInt(9);
            public static readonly F Duration = F.FromInt(6);
            /// <summary>How far along the aim the platform to vitrify can be.</summary>
            public static readonly F Reach = F.FromInt(14);
            /// <summary>
            /// An impact shatters above this multiple of the slime's natural impact against that surface
            /// (GlassPane.NaturalImpact: its true terminal fall <c>maxFall - a</c> onto a top, its jump into a
            /// ceiling, its top speed or a wall jump into a side, the matching mix on a corner), so no move of its
            /// own ever breaks the glass, however high the fall: only boosted impacts (thrown, launched, dashed,
            /// rammed) do.
            /// </summary>
            public static readonly F ShatterFactor = F.Milli(1180);
            /// <summary>Impacts above this multiple of the natural impact crack the glass (a warning).</summary>
            public static readonly F CrackFactor = F.Milli(1040);
            /// <summary>Lower bound of the shatter speed whatever the slime's gravity settings.</summary>
            public static readonly F ShatterFloor = F.FromInt(20);
            public static readonly F FizzleCooldown = F.One;
            /// <summary>PlayerPhysics defaults (maxSpeed, jumpStrength), for a body whose own values could not be read.</summary>
            public static readonly F NativeTopSpeed = F.FromInt(19);
            public static readonly F NativeJump = F.FromInt(30);
            public const int MaxTracked = 32;
        }
    }
}
