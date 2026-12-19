namespace Bopl2.Sim.Powers
{
    /// <summary>
    /// VERRE — turn a platform to glass for a few seconds. Landing on it is safe, however far you fall; being
    /// slammed into it faster than you could ever fall shatters you.
    ///
    /// The rule reads the slime's own physics: the shatter speed is a multiple of its terminal fall speed, and
    /// the impact speed is the component of its last airborne velocity against the surface it sticks to. Only
    /// boosted impacts kill (thrown, launched, dashed, rammed), so the power turns every knockback into a threat
    /// at a place the caster chose — the caster included.
    /// </summary>
    public sealed class VerreLogic : IPowerLogic
    {
        public PowerKind Kind => PowerKind.Verre;
        public F Cooldown => Tuning.Verre.Cooldown;

        public CastResult Cast(PowerWorld world, in CastCommand cmd)
        {
            FV2 origin = cmd.Position;
            if (world.FindSlime(cmd.SlimeHandle, out var caster)) origin = caster.Position;
            if (!world.View.RaycastPlatform(origin, cmd.Aim, Tuning.Verre.Reach, out var hit) || hit.PlatformHandle < 0
                || !world.View.SurfacePerimeter(hit.PlatformHandle, out _))
            {
                world.Emit(PowerKind.Verre, GlassPane.CueFizzle, 0, cmd.PlayerId, origin, cmd.Aim, Tuning.Verre.Reach);
                world.View.SetCooldownRemaining(cmd.SlimeHandle, cmd.Slot, Tuning.Verre.FizzleCooldown);
                return CastResult.NoCooldown;
            }

            // One pane per caster: a new cast moves the glass.
            var old = world.FindLive(PowerKind.Verre, cmd.CasterKey);
            if (old != null)
            {
                world.Emit(old, GlassPane.CueRevert, ((GlassPane)old).Anchor, FV2.Zero, F.Zero);
                old.End(world, EndReason.Cancelled);
            }

            var pane = world.Spawn(new GlassPane(hit.PlatformHandle, hit.Point), cmd);
            pane.Snapshot(world);
            world.Emit(pane, GlassPane.CueVitrify, hit.Point, origin, F.Zero);
            return CastResult.Cooldown;
        }
    }

    public sealed class GlassPane : Effect
    {
        public const byte CueVitrify = 1;  // A = point hit by the cast, B = caster position
        public const byte CueShatter = 2;  // A = body position, B = surface normal, Value = impact speed, PlayerId = victim
        public const byte CueCrack = 3;    // A = body position, B = surface normal, Value = impact / shatter speed
        public const byte CueTouch = 4;    // A = body position, B = surface normal (a harmless landing)
        public const byte CueRevert = 5;   // A = anchor point (glass turns back to stone)
        public const byte CueFizzle = 6;   // A = caster position, B = aim, Value = reach

        private const int Max = Tuning.Verre.MaxTracked;

        public readonly int Platform;
        /// <summary>The point the cast struck (in world space at cast time).</summary>
        public FV2 Anchor { get; private set; }
        public F Remaining => F.Max(F.Zero, Tuning.Verre.Duration - Age);
        public int Shattered { get; private set; }

        // Previous-tick state of every slime body, to detect the tick it sticks to the glass.
        private readonly int[] prevHandle = new int[Max];
        private readonly bool[] prevOnGlass = new bool[Max];
        private readonly FV2[] prevVel = new FV2[Max];
        private int prevCount;
        private readonly int[] curHandle = new int[Max];
        private readonly bool[] curOnGlass = new bool[Max];
        private readonly FV2[] curVel = new FV2[Max];

        // Bodies currently fast enough to break the glass (for the presentation's warning streaks).
        private readonly FV2[] hotPos = new FV2[Max];
        private readonly FV2[] hotVel = new FV2[Max];
        public int HotCount { get; private set; }
        public FV2 HotPosition(int i) => hotPos[i];
        public FV2 HotVelocity(int i) => hotVel[i];

        public GlassPane(int platform, FV2 anchor)
        {
            Platform = platform;
            Anchor = anchor;
        }

        /// <summary>Fastest a slime can ever fall on its own: the fixed point of the game's gravity and drag.</summary>
        public static F TerminalFall(in SlimeView s)
        {
            F a = F.Max(F.Zero, s.GravityPerTick);
            return F.Max(F.One, s.MaxFallSpeed - a);
        }

        /// <summary>The impact speed at which <paramref name="s"/> shatters.</summary>
        public static F ShatterSpeed(in SlimeView s)
        {
            return F.Max(Tuning.Verre.ShatterFloor, TerminalFall(s) * Tuning.Verre.ShatterFactor);
        }

        /// <summary>The impact speed above which the glass cracks under <paramref name="s"/> (a warning).</summary>
        public static F CrackSpeed(in SlimeView s)
        {
            return F.Min(ShatterSpeed(s), TerminalFall(s) * Tuning.Verre.CrackFactor);
        }

        /// <summary>Records who is already standing on the glass, so they are not judged as "landing" on it.</summary>
        internal void Snapshot(PowerWorld world)
        {
            var slimes = world.Slimes;
            prevCount = 0;
            for (int i = 0; i < slimes.Count && prevCount < Max; i++)
            {
                prevHandle[prevCount] = slimes[i].Handle;
                prevOnGlass[prevCount] = slimes[i].Grounded && slimes[i].GroundHandle == Platform;
                prevVel[prevCount] = slimes[i].Velocity;
                prevCount++;
            }
        }

        public override void Step(PowerWorld world, F dt)
        {
            if (!world.View.SurfacePerimeter(Platform, out _))
            {
                End(world, EndReason.Cancelled); // the platform itself is gone
                return;
            }
            if (Age > Tuning.Verre.Duration)
            {
                world.Emit(this, CueRevert, Anchor);
                End(world, EndReason.Expired);
                return;
            }

            var slimes = world.Slimes;
            int cur = 0;
            HotCount = 0;
            for (int n = 0; n < slimes.Count && cur < Max; n++)
            {
                var s = slimes[n];
                bool onGlass = s.Grounded && s.GroundHandle == Platform;
                int p = IndexOfPrev(s.Handle);
                F shatter = ShatterSpeed(s);
                if (onGlass && p >= 0 && !prevOnGlass[p]) Judge(world, s, prevVel[p], shatter, CrackSpeed(s));

                if (!onGlass && s.Velocity.SqrLength >= shatter * shatter)
                {
                    hotPos[HotCount] = s.Position;
                    hotVel[HotCount] = s.Velocity;
                    HotCount++;
                }
                curHandle[cur] = s.Handle;
                curOnGlass[cur] = onGlass;
                curVel[cur] = s.Velocity;
                cur++;
            }
            System.Array.Copy(curHandle, prevHandle, cur);
            System.Array.Copy(curOnGlass, prevOnGlass, cur);
            System.Array.Copy(curVel, prevVel, cur);
            prevCount = cur;
        }

        private void Judge(PowerWorld world, in SlimeView s, FV2 before, F shatter, F crack)
        {
            var normal = s.GroundNormal;
            F impact = -FV2.Dot(before, normal);
            if (impact <= F.Zero) return;
            if (impact >= shatter)
            {
                if (world.Kill(s.Handle, OwnerId))
                {
                    Shattered++;
                    // The cue carries the victim's player id (for the colour of its shards), not the owner's.
                    world.Emit(Kind, CueShatter, Id, s.PlayerId, s.Position, normal, impact);
                    return;
                }
            }
            if (impact >= crack)
                world.Emit(this, CueCrack, s.Position, normal, impact / shatter);
            else
                world.Emit(this, CueTouch, s.Position, normal, impact / shatter);
        }

        private int IndexOfPrev(int handle)
        {
            for (int i = 0; i < prevCount; i++) if (prevHandle[i] == handle) return i;
            return -1;
        }

        public override void DebugShapes(IDebugSink sink)
        {
            for (int i = 0; i < HotCount; i++) sink.Line(hotPos[i], hotPos[i] + hotVel[i] / 8);
        }
    }
}
