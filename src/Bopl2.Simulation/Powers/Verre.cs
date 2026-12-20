namespace Bopl2.Sim.Powers
{
    /// <summary>
    /// VERRE — turn a platform to glass for a few seconds. Landing on it is safe, however far you fall; being
    /// slammed into it faster than you could ever fall shatters you.
    ///
    /// The rule reads the slime's own physics. The impact speed is the component of its last airborne velocity
    /// against the surface it sticks to; it shatters above a multiple of the fastest impact the slime's own
    /// movement could produce against that very surface (falling at terminal speed onto a top, jumping into a
    /// ceiling, running or wall-jumping into a side, any mix of those on a corner). Only boosted impacts kill
    /// (thrown, launched, dashed, rammed), so the power turns every knockback into a threat at a place the caster
    /// chose — the caster included.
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

        /// <summary>
        /// The fastest impact the slime's own movement can produce against a surface of outward normal
        /// <paramref name="n"/>: the support function, along -n, of the box of its natural velocities —
        /// horizontally up to its top speed or its jump speed (a jump off a wall), vertically from its terminal
        /// fall down to its jump speed up. Conservative on purpose: no native move ever reaches the shatter speed.
        /// </summary>
        public static F NaturalImpact(in SlimeView s, FV2 n)
        {
            F vertical = n.Y >= F.Zero ? TerminalFall(s) * n.Y : NaturalJump(s) * -n.Y;
            return NaturalSide(s) * F.Abs(n.X) + vertical;
        }

        /// <summary>The slime's jump speed (the PlayerPhysics default if its own could not be read).</summary>
        private static F NaturalJump(in SlimeView s) => s.JumpSpeed > F.Zero ? s.JumpSpeed : Tuning.Verre.NativeJump;

        /// <summary>The fastest horizontal speed of the slime's own moves: its top speed, or a jump off a wall.</summary>
        private static F NaturalSide(in SlimeView s)
        {
            return F.Max(s.MaxAirSpeed > F.Zero ? s.MaxAirSpeed : Tuning.Verre.NativeTopSpeed, NaturalJump(s));
        }

        /// <summary>
        /// True if <paramref name="v"/> would shatter the slime against some surface: outside the box of natural
        /// velocities scaled by the shatter factor (the same envelope as <see cref="ShatterSpeed"/>, whatever the
        /// normal), and above the floor. Presentation only (the warning streaks).
        /// </summary>
        public static bool CanShatter(in SlimeView s, FV2 v)
        {
            F k = Tuning.Verre.ShatterFactor;
            bool outside = F.Abs(v.X) >= NaturalSide(s) * k || -v.Y >= TerminalFall(s) * k || v.Y >= NaturalJump(s) * k;
            F floor = Tuning.Verre.ShatterFloor;
            return outside && v.SqrLength >= floor * floor;
        }

        /// <summary>The impact speed at which <paramref name="s"/> shatters against a surface of normal <paramref name="n"/>.</summary>
        public static F ShatterSpeed(in SlimeView s, FV2 n)
        {
            return F.Max(Tuning.Verre.ShatterFloor, NaturalImpact(s, n) * Tuning.Verre.ShatterFactor);
        }

        /// <summary>The impact speed above which the glass cracks under <paramref name="s"/> (a warning).</summary>
        public static F CrackSpeed(in SlimeView s, FV2 n)
        {
            return F.Min(ShatterSpeed(s, n), NaturalImpact(s, n) * Tuning.Verre.CrackFactor);
        }

        /// <summary>Records who is already standing on the glass, so they are not judged as "landing" on it.</summary>
        internal void Snapshot(PowerWorld world) => Record(world);

        /// <summary>
        /// Judges the bodies that stuck to the glass during the game's tick, before any power moves anyone: a body
        /// another power launches this very tick (a Contour front, a cue ball) is judged on its landing all the
        /// same, whichever of the two was cast first. The glass still exists on this tick if the step that follows
        /// does not end it (platform present, <c>Age + dt</c> within the duration).
        /// </summary>
        public override void EarlyStep(PowerWorld world, F dt)
        {
            if (!world.View.SurfacePerimeter(Platform, out _) || Age + dt > Tuning.Verre.Duration) return;
            var slimes = world.Slimes;
            for (int n = 0; n < slimes.Count; n++)
            {
                var s = slimes[n];
                if (!s.Grounded || s.GroundHandle != Platform) continue;
                int p = IndexOfPrev(s.Handle);
                if (p >= 0 && !prevOnGlass[p]) Judge(world, s, prevVel[p]);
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
            }
        }

        /// <summary>
        /// End of the tick, after every power has moved whoever it moved: remember each body's state, with the
        /// velocity a power gave it this tick if any, so the next landing is judged the same whatever the order
        /// the effects stepped in.
        /// </summary>
        public override void LateStep(PowerWorld world) => Record(world);

        private void Record(PowerWorld world)
        {
            var slimes = world.Slimes;
            int cur = 0;
            HotCount = 0;
            for (int n = 0; n < slimes.Count && cur < Max; n++)
            {
                var s = slimes[n];
                bool onGlass = s.Grounded && s.GroundHandle == Platform;
                FV2 vel = s.Velocity;
                if (world.WrittenVelocity(s.Handle, out var written, out bool launched))
                {
                    vel = written;
                    if (launched) onGlass = false;
                }
                if (!onGlass && CanShatter(s, vel))
                {
                    hotPos[HotCount] = s.Position;
                    hotVel[HotCount] = vel;
                    HotCount++;
                }
                prevHandle[cur] = s.Handle;
                prevOnGlass[cur] = onGlass;
                prevVel[cur] = vel;
                cur++;
            }
            prevCount = cur;
        }

        private void Judge(PowerWorld world, in SlimeView s, FV2 before)
        {
            var normal = s.GroundNormal;
            F impact = -FV2.Dot(before, normal);
            if (impact <= F.Zero) return;
            F shatter = ShatterSpeed(s, normal);
            F crack = CrackSpeed(s, normal);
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
