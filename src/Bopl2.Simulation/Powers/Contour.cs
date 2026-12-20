using System.Collections.Generic;

namespace Bopl2.Sim.Powers
{
    /// <summary>
    /// CONTOUR — slam the platform: two ripples race around its whole outline in opposite directions and fling
    /// whatever stands on the surface; where they meet, on the far side, a crest erupts.
    ///
    /// The ripple lives in the platform's own surface coordinate (arc length along the outline), so it follows
    /// springy, pushed and rotating platforms, runs over walls and ceilings, and dies with its platform.
    /// Non-lethal: the danger is where the launch sends you (water, blast zones, other powers).
    /// </summary>
    public sealed class ContourLogic : IPowerLogic
    {
        public PowerKind Kind => PowerKind.Contour;
        public F Cooldown => Tuning.Contour.Cooldown;

        public CastResult Cast(PowerWorld world, in CastCommand cmd)
        {
            int platform = -1;
            F origin = F.Zero;
            FV2 originPoint = cmd.Position;

            if (world.FindSlime(cmd.SlimeHandle, out var caster) && caster.Grounded && caster.GroundHandle >= 0)
            {
                platform = caster.GroundHandle;
                origin = caster.GroundParam;
                originPoint = world.View.SurfacePoint(platform, origin, F.Zero);
            }
            else if (world.View.RaycastPlatform(cmd.Position, FV2.Down, Tuning.Contour.AirReach, out var hit) && hit.PlatformHandle >= 0)
            {
                platform = hit.PlatformHandle;
                origin = world.View.SurfaceParam(platform, hit.Point);
                originPoint = hit.Point;
            }

            if (platform < 0 || !world.View.SurfacePerimeter(platform, out var perimeter))
            {
                // Nothing to slam: a short, honest fizzle instead of a wasted full cooldown.
                world.Emit(PowerKind.Contour, ContourWave.CueFizzle, 0, cmd.PlayerId, cmd.Position, FV2.Zero, F.Zero);
                world.View.SetCooldownRemaining(cmd.SlimeHandle, cmd.Slot, Tuning.Contour.FizzleCooldown);
                return CastResult.NoCooldown;
            }

            var wave = world.Spawn(new ContourWave(platform, origin, perimeter), cmd);
            world.Emit(wave, ContourWave.CueSlam, originPoint, world.View.SurfaceNormal(platform, originPoint), perimeter);
            return CastResult.Cooldown;
        }
    }

    public sealed class ContourWave : Effect
    {
        public const byte CueSlam = 1;      // A = origin point, B = surface normal, Value = perimeter
        public const byte CueFling = 2;     // A = body position, B = launch velocity, Value = 1 slime / 0 object
        public const byte CueCrest = 3;     // A = crest point, B = surface normal
        public const byte CueFizzle = 4;    // A = caster position

        /// <summary>Platform (handle) the ripple runs on.</summary>
        public readonly int Platform;
        /// <summary>Arc length of the slam point on the outline as it is now. If the platform changes size, the
        /// slam point keeps its fraction of the loop, as the bodies standing on it do.</summary>
        public F Origin => SurfaceCoord.Rescale(origin, originPerimeter, Perimeter);
        /// <summary>Distance travelled by each front since the slam.</summary>
        public F Travel { get; private set; }
        public F Perimeter { get; private set; }
        public bool Crested { get; private set; }
        /// <summary>World positions of the two fronts at the last step (for the presentation and debug overlay).</summary>
        public FV2 ForwardPoint { get; private set; }
        public FV2 BackwardPoint { get; private set; }

        private readonly F origin, originPerimeter;   // the slam point, on the outline as it was at the slam
        private readonly List<int> hitForward = new List<int>(8);
        private readonly List<int> hitBackward = new List<int>(8);
        private readonly List<int> hitCrest = new List<int>(8);
        private readonly List<int> objectsHit = new List<int>(8);
        private readonly List<ObjectView> objScratch = new List<ObjectView>(16);

        public ContourWave(int platform, F origin, F perimeter)
        {
            Platform = platform;
            this.origin = origin;
            originPerimeter = perimeter;
            Perimeter = perimeter;
        }

        /// <summary>Half the outline: each front stops where they meet.</summary>
        public F Half => Perimeter / 2;

        /// <summary>Arc length of the forward (+) or backward (-) front.</summary>
        public F FrontParam(bool forward) => Wrap(forward ? Origin + Travel : Origin - Travel, Perimeter);

        public override void Step(PowerWorld world, F dt)
        {
            if (!world.View.SurfacePerimeter(Platform, out var perimeter))
            {
                End(world, EndReason.Cancelled); // the platform vanished (Blink gun, black hole...)
                return;
            }
            Perimeter = perimeter;
            F prev = Travel;
            F crestStart = Half - Tuning.Contour.CrestHalfWidth;
            Travel = F.Min(Travel + Tuning.Contour.Speed * dt, crestStart);

            SweepSlimes(world, prev, Travel);
            SweepObjects(world, true);
            SweepObjects(world, false);

            if (Travel >= crestStart)
            {
                Crest(world);
                End(world, EndReason.Resolved);
            }
        }

        private void SweepSlimes(PowerWorld world, F from, F to)
        {
            var slimes = world.Slimes;
            F w = Tuning.Contour.FrontHalfWidth;
            for (int i = 0; i < slimes.Count; i++)
            {
                var s = slimes[i];
                if (!s.Grounded || s.GroundHandle != Platform) continue;
                if (s.PlayerId == OwnerId) continue; // your own ripple never moves you (or your clones)
                if (world.WasKilledThisTick(s.Handle)) continue; // shattered on its landing this tick
                F d = SignedOffset(s.GroundParam, Origin, Perimeter);
                if (d >= F.Zero && d > from - w && d <= to + w && !hitForward.Contains(s.Handle))
                {
                    hitForward.Add(s.Handle);
                    Fling(world, s, true, Tuning.Contour.LaunchNormal, Tuning.Contour.LaunchTangent);
                }
                else if (d <= F.Zero && -d > from - w && -d <= to + w && !hitBackward.Contains(s.Handle))
                {
                    hitBackward.Add(s.Handle);
                    Fling(world, s, false, Tuning.Contour.LaunchNormal, Tuning.Contour.LaunchTangent);
                }
            }
        }

        private void Fling(PowerWorld world, in SlimeView s, bool forward, F normalSpeed, F tangentSpeed)
        {
            var n = s.GroundNormal;
            var t = Tangent(world, s.GroundParam);
            if (!forward) t = -t;
            var v = n * normalSpeed + t * tangentSpeed;
            world.SetSlimeVelocity(s, v);
            world.Emit(this, CueFling, s.Position, v, F.One);
        }

        private void SweepObjects(PowerWorld world, bool forward)
        {
            F param = FrontParam(forward);
            var p = world.View.SurfacePoint(Platform, param, F.Zero);
            if (forward) ForwardPoint = p; else BackwardPoint = p;
            objScratch.Clear();
            world.View.CollectObjects(p, Tuning.Contour.ObjectReach, objScratch);
            if (objScratch.Count == 0) return;
            var n = world.View.SurfaceNormal(Platform, p);
            var t = Tangent(world, param);
            if (!forward) t = -t;
            for (int i = 0; i < objScratch.Count; i++)
            {
                var o = objScratch[i];
                if (objectsHit.Contains(o.Handle)) continue;
                // Only things resting on (or sliding along) the surface: not projectiles flying past.
                if (o.Velocity.SqrLength > Tuning.Contour.ObjectMaxSpeed * Tuning.Contour.ObjectMaxSpeed) continue;
                objectsHit.Add(o.Handle);
                var v = n * Tuning.Contour.ObjectLaunchNormal + t * Tuning.Contour.ObjectLaunchTangent;
                world.View.SetObjectVelocity(o.Handle, v);
                world.Emit(this, CueFling, o.Position, v, F.Zero);
            }
        }

        private void Crest(PowerWorld world)
        {
            Crested = true;
            F antipode = Wrap(Origin + Half, Perimeter);
            var p = world.View.SurfacePoint(Platform, antipode, F.Zero);
            var n = world.View.SurfaceNormal(Platform, p);
            world.Emit(this, CueCrest, p, n, F.Zero);
            var slimes = world.Slimes;
            for (int i = 0; i < slimes.Count; i++)
            {
                var s = slimes[i];
                if (!s.Grounded || s.GroundHandle != Platform || hitCrest.Contains(s.Handle)) continue;
                if (world.WasKilledThisTick(s.Handle)) continue;
                F d = SignedOffset(s.GroundParam, antipode, Perimeter);
                if (F.Abs(d) > Tuning.Contour.CrestHalfWidth + Tuning.Contour.FrontHalfWidth) continue;
                // The crest throws everyone, the caster included: the far side of your own ripple is a launch pad.
                hitCrest.Add(s.Handle);
                var v = s.GroundNormal * Tuning.Contour.CrestLaunch;
                world.SetSlimeVelocity(s, v);
                world.Emit(this, CueFling, s.Position, v, F.One);
            }
        }

        private FV2 Tangent(PowerWorld world, F param)
        {
            F eps = F.Milli(100);
            var a = world.View.SurfacePoint(Platform, Wrap(param - eps, Perimeter), F.Zero);
            var b = world.View.SurfacePoint(Platform, Wrap(param + eps, Perimeter), F.Zero);
            return (b - a).NormalizedOr(FV2.Right);
        }

        /// <summary>Arc length wrapped into [0, perimeter).</summary>
        public static F Wrap(F s, F perimeter) => SurfaceCoord.Wrap(s, perimeter);

        /// <summary>Shortest signed distance along the loop from <paramref name="origin"/> to <paramref name="s"/>, in (-P/2, P/2].</summary>
        public static F SignedOffset(F s, F origin, F perimeter)
        {
            F d = Wrap(s - origin, perimeter);
            if (d > perimeter / 2) d -= perimeter;
            return d;
        }

        public override void DebugShapes(IDebugSink sink)
        {
            sink.Circle(ForwardPoint, Tuning.Contour.ObjectReach);
            sink.Circle(BackwardPoint, Tuning.Contour.ObjectReach);
        }
    }
}
