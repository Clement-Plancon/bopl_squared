namespace Bopl2.Sim.Powers
{
    /// <summary>
    /// SOLEIL ! — "un, deux, trois... soleil !" Three chimes, then a great Eye opens over the arena: every slime
    /// that moves while it watches is caught. Everyone, the caster included.
    ///
    /// "Moving" is measured against a chalk circle drawn under each body when the Eye opens. The circle of a
    /// grounded body is glued to its platform's outline, so a platform that springs, rotates or is pushed carries
    /// the circle with it: only motion relative to the ground counts. Abilities that keep you in place (aiming,
    /// throwing, shooting, spawning a platform) stay legal; being pushed does not.
    /// </summary>
    public sealed class SoleilLogic : IPowerLogic
    {
        public PowerKind Kind => PowerKind.Soleil;
        public F Cooldown => Tuning.Soleil.Cooldown;

        public CastResult Cast(PowerWorld world, in CastCommand cmd)
        {
            if (world.AnyLive(PowerKind.Soleil))
            {
                // One Eye at a time over the arena: a second call would only be noise.
                world.Emit(PowerKind.Soleil, SoleilEye.CueFizzle, 0, cmd.PlayerId, cmd.Position, FV2.Zero, F.Zero);
                world.View.SetCooldownRemaining(cmd.SlimeHandle, cmd.Slot, Tuning.Soleil.FizzleCooldown);
                return CastResult.NoCooldown;
            }
            var eye = world.Spawn(new SoleilEye(), cmd);
            world.Emit(eye, SoleilEye.CueChime, cmd.Position, FV2.Zero, F.One);
            return CastResult.Cooldown;
        }
    }

    public enum SoleilPhase : byte { Count = 0, Gaze = 1 }

    public sealed class SoleilEye : Effect
    {
        public const byte CueChime = 1;    // Value = 1, 2, 3 (the count)
        public const byte CueOpen = 2;     // the Eye opens; Value = number of chalk circles drawn
        public const byte CueCircle = 3;   // A = circle centre, Value = watched index
        public const byte CueCaught = 4;   // A = body position, B = circle centre, Value = watched index
        public const byte CueClose = 5;
        public const byte CueFizzle = 6;

        private const int Max = Tuning.Soleil.MaxWatched;

        public SoleilPhase Phase { get; private set; }
        /// <summary>Seconds spent in the current phase.</summary>
        public F PhaseTime { get; private set; }
        public int WatchedCount { get; private set; }
        /// <summary>Count progress (0..1) during the count, gaze progress during the gaze.</summary>
        public F PhaseProgress => Phase == SoleilPhase.Count
            ? F.Clamp01(PhaseTime / Tuning.Soleil.Count)
            : F.Clamp01(PhaseTime / Tuning.Soleil.Gaze);

        private readonly int[] handles = new int[Max];
        private readonly int[] players = new int[Max];
        private readonly bool[] caught = new bool[Max];
        private readonly SurfaceAnchor[] circles = new SurfaceAnchor[Max];
        private readonly FV2[] bodies = new FV2[Max];
        private int chimes = 1;

        public int WatchedHandle(int i) => handles[i];
        public int WatchedPlayer(int i) => players[i];
        public bool IsCaught(int i) => caught[i];
        public FV2 Circle(int i) => circles[i].World;
        /// <summary>Last known position of the watched body.</summary>
        public FV2 Body(int i) => bodies[i];

        public override bool HoldsFate => Phase == SoleilPhase.Gaze;

        public override void Step(PowerWorld world, F dt)
        {
            PhaseTime += dt;
            if (Phase == SoleilPhase.Count)
            {
                F third = Tuning.Soleil.Count / 3;
                while (chimes < 3 && PhaseTime >= third * chimes)
                {
                    chimes++;
                    world.Emit(this, CueChime, FV2.Zero, FV2.Zero, F.FromInt(chimes));
                }
                if (PhaseTime < Tuning.Soleil.Count) return;
                Phase = SoleilPhase.Gaze;
                PhaseTime = F.Zero;
                DrawCircles(world);
                world.Emit(this, CueOpen, FV2.Zero, FV2.Zero, F.FromInt(WatchedCount));
                return; // the circles were drawn where everybody stands now: nobody can have moved yet
            }

            Watch(world);
            if (PhaseTime >= Tuning.Soleil.Gaze)
            {
                world.Emit(this, CueClose, FV2.Zero);
                End(world, EndReason.Resolved);
            }
        }

        private void DrawCircles(PowerWorld world)
        {
            var slimes = world.Slimes;
            for (int i = 0; i < slimes.Count; i++) DrawCircle(world, slimes[i]);
        }

        private int DrawCircle(PowerWorld world, in SlimeView s)
        {
            if (WatchedCount >= Max) return -1;
            int i = WatchedCount++;
            handles[i] = s.Handle;
            players[i] = s.PlayerId;
            caught[i] = false;
            circles[i] = SurfaceAnchor.OfSlime(world.View, s);
            bodies[i] = s.Position;
            world.Emit(this, CueCircle, circles[i].World, FV2.Zero, F.FromInt(i));
            return i;
        }

        private int IndexOf(int handle)
        {
            for (int i = 0; i < WatchedCount; i++) if (handles[i] == handle) return i;
            return -1;
        }

        private void Watch(PowerWorld world)
        {
            for (int i = 0; i < WatchedCount; i++) circles[i].Resolve(world.View);

            var slimes = world.Slimes;
            for (int n = 0; n < slimes.Count; n++)
            {
                var s = slimes[n];
                int i = IndexOf(s.Handle);
                if (i < 0)
                {
                    // A body that appears during the gaze (a fresh clone, a revive) gets its circle where it stands.
                    DrawCircle(world, s);
                    continue;
                }
                if (caught[i]) continue;
                bodies[i] = s.Position;
                if (s.Invulnerable)
                {
                    // The Eye cannot touch a protected body; its circle follows it until the protection ends.
                    circles[i] = SurfaceAnchor.OfSlime(world.View, s);
                    continue;
                }
                F tol = Tuning.Soleil.Tolerance;
                if (FV2.SqrDistance(s.Position, circles[i].World) <= tol * tol) continue;
                if (world.Kill(s.Handle, OwnerId))
                {
                    caught[i] = true;
                    world.Emit(this, CueCaught, s.Position, circles[i].World, F.FromInt(i));
                }
            }
        }

        public override void DebugShapes(IDebugSink sink)
        {
            if (Phase != SoleilPhase.Gaze) return;
            for (int i = 0; i < WatchedCount; i++)
                if (!caught[i]) sink.Circle(circles[i].World, Tuning.Soleil.Tolerance);
        }
    }
}
