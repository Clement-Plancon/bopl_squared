namespace Bopl2.Sim.Powers
{
    /// <summary>
    /// FATUM — a gong: every enemy near you sees a ghost of where its momentum will carry it in 1.2 s. When the
    /// bell tolls, whoever is still on their ghost is struck.
    ///
    /// The ghost is computed once, at the cast, from the target's own velocity and gravity, and stays visible the
    /// whole time: the rule is readable and fully in the target's hands ("change what you are doing").
    /// The ghost of a grounded target, or of an airborne one predicted to land, is glued to the platform's outline,
    /// so springy and rotating platforms carry it along with the slime standing on it.
    /// </summary>
    public sealed class FatumLogic : IPowerLogic
    {
        public PowerKind Kind => PowerKind.Fatum;
        public F Cooldown => Tuning.Fatum.Cooldown;

        public CastResult Cast(PowerWorld world, in CastCommand cmd)
        {
            FV2 center = cmd.Position;
            if (world.FindSlime(cmd.SlimeHandle, out var caster)) center = caster.Position;

            var mark = new FatumMark(center);
            var slimes = world.Slimes;
            F r2 = Tuning.Fatum.Radius * Tuning.Fatum.Radius;
            for (int i = 0; i < slimes.Count && mark.Count < Tuning.Fatum.MaxTargets; i++)
            {
                var s = slimes[i];
                if (!PowerWorld.AreEnemies(cmd.Team, cmd.PlayerId, s.Team, s.PlayerId)) continue;
                if (FV2.SqrDistance(s.Position, center) > r2) continue;
                mark.AddTarget(world, s);
            }

            if (mark.Count == 0)
            {
                world.Emit(PowerKind.Fatum, FatumMark.CueFizzle, 0, cmd.PlayerId, center, FV2.Zero, Tuning.Fatum.Radius);
                world.View.SetCooldownRemaining(cmd.SlimeHandle, cmd.Slot, Tuning.Fatum.FizzleCooldown);
                return CastResult.NoCooldown;
            }

            world.Spawn(mark, cmd);
            world.Emit(mark, FatumMark.CueGong, center, FV2.Zero, Tuning.Fatum.Radius);
            for (int t = 0; t < mark.Count; t++)
                world.Emit(mark, FatumMark.CueMark, mark.Ghost(t), mark.TargetStart(t), F.FromInt(t));
            return CastResult.Cooldown;
        }
    }

    public enum FateState : byte { Pending = 0, Escaped = 1, Struck = 2, Gone = 3 }

    public sealed class FatumMark : Effect
    {
        public const byte CueGong = 1;     // A = caster position, Value = pulse radius
        public const byte CueMark = 2;     // A = ghost, B = target position, Value = target index
        public const byte CueToll = 3;     // A = caster position at cast
        public const byte CueStrike = 4;   // A = ghost, B = body position, Value = target index
        public const byte CueEscape = 5;   // A = ghost, B = body position, Value = target index
        public const byte CueFizzle = 6;   // A = caster position, Value = pulse radius

        private const int Max = Tuning.Fatum.MaxTargets;
        private const int Samples = Tuning.Fatum.PathSamples;

        public readonly FV2 Center;
        public int Count { get; private set; }
        /// <summary>Seconds the countdown has run (pauses while a Soleil gaze holds fate).</summary>
        public F Elapsed { get; private set; }
        /// <summary>True on ticks where a Soleil gaze holds the countdown.</summary>
        public bool Held { get; private set; }
        public F Progress => F.Clamp01(Elapsed / Tuning.Fatum.Delay);

        private readonly int[] handles = new int[Max];
        private readonly int[] players = new int[Max];
        private readonly F[] radii = new F[Max];
        private readonly FV2[] starts = new FV2[Max];
        private readonly FateState[] states = new FateState[Max];
        private readonly SurfaceAnchor[] ghosts = new SurfaceAnchor[Max];
        private readonly FV2[] path = new FV2[Max * Samples];
        private readonly int[] pathCounts = new int[Max];

        public FatumMark(FV2 center) { Center = center; }

        public int TargetHandle(int i) => handles[i];
        public int TargetPlayer(int i) => players[i];
        public F TargetRadius(int i) => radii[i];
        public FV2 TargetStart(int i) => starts[i];
        public FateState State(int i) => states[i];
        public FV2 Ghost(int i) => ghosts[i].World;
        public int PathCount(int i) => pathCounts[i];
        public FV2 PathPoint(int i, int k) => path[i * Samples + k];

        internal void AddTarget(PowerWorld world, in SlimeView s)
        {
            int i = Count++;
            handles[i] = s.Handle;
            players[i] = s.PlayerId;
            radii[i] = s.Radius;
            starts[i] = s.Position;
            states[i] = FateState.Pending;
            ghosts[i] = FatePredictor.Predict(world.View, s, Tuning.Fatum.Delay, world.TickDt, path, i * Samples, Samples, out pathCounts[i]);
        }

        public override void Step(PowerWorld world, F dt)
        {
            for (int i = 0; i < Count; i++) ghosts[i].Resolve(world.View);

            Held = world.FateHeld;
            if (Held) return;

            Elapsed += dt;
            for (int i = 0; i < Count; i++)
            {
                // A body missing for a moment (between two forms, waiting to be revived) stays marked: only its
                // presence when the bell tolls counts.
                if (states[i] == FateState.Pending && world.FindSlime(handles[i], out var s)) radii[i] = s.Radius;
            }
            if (Elapsed < Tuning.Fatum.Delay) return;

            world.Emit(this, CueToll, Center);
            for (int i = 0; i < Count; i++)
            {
                if (states[i] != FateState.Pending) continue;
                if (!world.FindSlime(handles[i], out var s)) { states[i] = FateState.Gone; continue; }
                var g = ghosts[i].World;
                F reach = s.Radius * Tuning.Fatum.StrikeRadiusScale;
                if (FV2.SqrDistance(s.Position, g) < reach * reach && world.Kill(s.Handle, OwnerId))
                {
                    states[i] = FateState.Struck;
                    world.Emit(this, CueStrike, g, s.Position, F.FromInt(i));
                }
                else
                {
                    states[i] = FateState.Escaped;
                    world.Emit(this, CueEscape, g, s.Position, F.FromInt(i));
                }
            }
            End(world, EndReason.Resolved);
        }

        public override void DebugShapes(IDebugSink sink)
        {
            for (int i = 0; i < Count; i++)
            {
                sink.Circle(ghosts[i].World, radii[i] * Tuning.Fatum.StrikeRadiusScale);
                for (int k = 1; k < pathCounts[i]; k++) sink.Line(path[i * Samples + k - 1], path[i * Samples + k]);
            }
        }
    }

    /// <summary>
    /// Where a slime's current momentum takes it after <c>horizon</c> seconds if it does nothing.
    ///
    /// Airborne: the game's own per-tick gravity (PlayerPhysics.AddGravityFactor: add <c>a</c> downward, then a
    /// vertical drag of <c>a / maxFall</c>), integrated tick by tick and swept against platforms; on a hit the
    /// slime is assumed to stick where it lands. Grounded: the slime keeps its ground speed along the outline.
    /// Native knockback decay and air control are not modelled: the ghost is a promise of the rule, shown to
    /// everybody, not a replay of the engine.
    /// </summary>
    public static class FatePredictor
    {
        public static SurfaceAnchor Predict(IGameView view, in SlimeView s, F horizon, F dt, FV2[] path, int offset, int samples, out int count)
        {
            if (dt <= F.Zero) dt = F.Ratio(1, 50);
            int ticks = (horizon / dt).RoundToInt();
            if (ticks < 1) ticks = 1;

            if (s.Grounded && s.GroundHandle >= 0 && view.SurfacePerimeter(s.GroundHandle, out var perimeter))
                return PredictGrounded(view, s, horizon, perimeter, path, offset, samples, out count);
            return PredictAirborne(view, s, ticks, dt, path, offset, samples, out count);
        }

        private static SurfaceAnchor PredictGrounded(IGameView view, in SlimeView s, F horizon, F perimeter, FV2[] path, int offset, int samples, out int count)
        {
            F lift = SurfaceAnchor.MeasureLift(view, s.GroundHandle, s.GroundParam, s.Position, s.Radius);
            F travel = s.GroundSpeed * horizon;
            count = 0;
            for (int k = 0; k < samples; k++)
            {
                F t = F.Ratio(k, samples - 1);
                F param = ContourWave.Wrap(s.GroundParam + travel * t, perimeter);
                path[offset + count++] = view.SurfacePoint(s.GroundHandle, param, lift);
            }
            F end = ContourWave.Wrap(s.GroundParam + travel, perimeter);
            return SurfaceAnchor.OnSurface(view, s.GroundHandle, end, lift);
        }

        private static SurfaceAnchor PredictAirborne(IGameView view, in SlimeView s, int ticks, F dt, FV2[] path, int offset, int samples, out int count)
        {
            F a = s.GravityPerTick;
            F drag = s.MaxFallSpeed > F.Zero ? a / s.MaxFallSpeed : F.Zero;
            FV2 p = s.Position;
            FV2 v = s.Velocity;
            FV2 segStart = p;
            int segTicks = 0;
            count = 0;
            path[offset + count++] = p;
            int every = Tuning.Fatum.RaycastEvery;
            int sampleEvery = (ticks + samples - 2) / (samples - 1);
            if (sampleEvery < 1) sampleEvery = 1;

            for (int k = 1; k <= ticks; k++)
            {
                F vy = v.Y - a;
                vy = vy - drag * vy;
                v = new FV2(v.X, vy);
                p += v * dt;
                segTicks++;

                if (segTicks >= every || k == ticks)
                {
                    var seg = p - segStart;
                    F len = seg.Length;
                    if (len > F.Zero)
                    {
                        var dir = seg / len;
                        if (view.RaycastPlatform(segStart, dir, len + s.Radius, out var hit) && hit.PlatformHandle >= 0)
                        {
                            // The body touches when its centre is one radius from the surface, which along a slanted
                            // ray is a little before the point the ray itself hits.
                            F cos = F.Max(F.Milli(200), -FV2.Dot(dir, hit.Normal));
                            F back = F.Clamp(hit.Distance - s.Radius / cos, F.Zero, hit.Distance);
                            var centre = segStart + dir * back;
                            F param = view.SurfaceParam(hit.PlatformHandle, centre);
                            var anchor = SurfaceAnchor.OnSurface(view, hit.PlatformHandle, param, s.Radius);
                            if (count < samples) path[offset + count++] = anchor.World;
                            else path[offset + samples - 1] = anchor.World;
                            return anchor;
                        }
                    }
                    segStart = p;
                    segTicks = 0;
                }

                if (p.Y < view.WaterHeight)
                {
                    if (count < samples) path[offset + count++] = p; else path[offset + samples - 1] = p;
                    return SurfaceAnchor.Fixed(p);
                }
                if (k == ticks) { if (count < samples) path[offset + count++] = p; else path[offset + samples - 1] = p; }
                else if (k % sampleEvery == 0 && count < samples - 1) path[offset + count++] = p;
            }
            return SurfaceAnchor.Fixed(p);
        }
    }
}
