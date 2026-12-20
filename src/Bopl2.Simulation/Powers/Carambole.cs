using System.Collections.Generic;

namespace Bopl2.Sim.Powers
{
    /// <summary>
    /// CARAMBOLE — for a few seconds you are a cue ball: whatever you strike takes your momentum and you stop dead.
    ///
    /// Each contact is a 2D elastic collision along the line of centres, with masses that follow slime scale, so
    /// off-centre hits split at an angle exactly like billiards. It creates no energy: the speed has to come from
    /// you (running, falling, being launched...) or from whoever rams you. Never lethal by itself.
    ///
    /// The cooldown starts when the status ends. A second press ends it early.
    /// </summary>
    public sealed class CaramboleLogic : IPowerLogic
    {
        public PowerKind Kind => PowerKind.Carambole;
        public F Cooldown => Tuning.Carambole.Cooldown;

        public CastResult Cast(PowerWorld world, in CastCommand cmd)
        {
            var ball = world.Spawn(new CueBall(), cmd);
            world.Emit(ball, CueBall.CueOn, cmd.Position, FV2.Zero, F.FromInt(Tuning.Carambole.Charges));
            return CastResult.NoCooldown;
        }
    }

    public sealed class CueBall : Effect
    {
        public const byte CueOn = 1;      // A = caster position, Value = charges
        public const byte CueClack = 2;   // A = contact point, B = struck body's new velocity, Value = charges left
        public const byte CueOff = 3;     // A = caster position, Value = 1 if ended by the last charge

        /// <summary>Charges left.</summary>
        public int Charges { get; private set; } = Tuning.Carambole.Charges;
        /// <summary>Caster position and velocity as of the last step (for the presentation).</summary>
        public FV2 Position { get; private set; }
        public FV2 Velocity { get; private set; }
        public F Radius { get; private set; }
        public F Remaining => F.Max(F.Zero, Tuning.Carambole.Duration - Age);

        private readonly List<int> lockHandles = new List<int>(8);
        private readonly List<F> lockUntil = new List<F>(8);
        private readonly List<ObjectView> objScratch = new List<ObjectView>(8);

        public override bool AcceptsRecast => true;

        public override CastResult Recast(PowerWorld world, in CastCommand cmd)
        {
            world.Emit(this, CueOff, Position, FV2.Zero, F.Zero);
            End(world, EndReason.Resolved);
            return CastResult.Cooldown; // the game starts the cooldown for this press
        }

        public override void Step(PowerWorld world, F dt)
        {
            if (!world.FindSlime(CasterSlime, out var c))
            {
                // The cue ball died (or the clone vanished). The status ends and its cooldown starts: a body that
                // is revived comes back with the slot spent, never with a free cue ball.
                Finish(world, EndReason.Cancelled);
                return;
            }
            Position = c.Position;
            Velocity = c.Velocity;
            Radius = c.Radius;
            if (Age > Tuning.Carambole.Duration)
            {
                world.Emit(this, CueOff, c.Position, FV2.Zero, F.Zero);
                Finish(world, EndReason.Expired);
                return;
            }
            // Inside a native ability form (Dash, Roll, ...) the game moves the body, not physics Bopl² can
            // exchange momentum with: the cue ball is suspended (the clock keeps running) and resumes on exit.
            if (c.InAbility) return;

            ExpireLocks();
            FV2 cv = c.Velocity;
            bool casterMoved = false;

            var slimes = world.Slimes;
            for (int i = 0; i < slimes.Count && Charges > 0; i++)
            {
                var s = slimes[i];
                if (s.Handle == c.Handle || s.InAbility || IsLocked(s.Handle)) continue;
                if (!Touching(c.Position, cv, s.Position, s.Velocity, c.Radius + s.Radius + Tuning.Carambole.ContactSlack, dt, out var n)) continue;
                F m1 = c.Scale * c.Scale, m2 = s.Scale * s.Scale;
                if (!Collide(cv, s.Velocity, m1, m2, n, out var v1, out var v2)) continue;

                if (s.Grounded) v2 = Pop(v2, s.GroundNormal);
                world.SetSlimeVelocity(s, v2);
                cv = v1;
                casterMoved = true;
                Lock(s.Handle);
                Charges--;
                world.Emit(this, CueClack, (c.Position + s.Position) / 2, v2, F.FromInt(Charges));
            }

            if (Charges > 0)
            {
                objScratch.Clear();
                F speed = cv.Length;
                world.View.CollectObjects(c.Position, c.Radius + Tuning.Carambole.ItemReach + speed * dt, objScratch);
                for (int i = 0; i < objScratch.Count && Charges > 0; i++)
                {
                    var o = objScratch[i];
                    if (o.Class != ObjectClass.Item || IsLocked(o.Handle)) continue;
                    if (!Touching(c.Position, cv, o.Position, o.Velocity, c.Radius + o.Radius + Tuning.Carambole.ContactSlack, dt, out var n)) continue;
                    if (!Collide(cv, o.Velocity, c.Scale * c.Scale, Tuning.Carambole.ItemMass, n, out var v1, out var v2)) continue;
                    world.View.SetObjectVelocity(o.Handle, v2);
                    cv = v1;
                    casterMoved = true;
                    Lock(o.Handle);
                    Charges--;
                    world.Emit(this, CueClack, (c.Position + o.Position) / 2, v2, F.FromInt(Charges));
                }
            }

            if (casterMoved)
            {
                // Airborne, the cue ball keeps what the collision leaves it (the emergency brake). On the ground, a
                // striker that is left almost still keeps its footing and only its leftover speed along the ground
                // (under KeepFootingSpeed: it gave the rest away); one that was rammed is knocked off it.
                if (c.Grounded && cv.SqrLength <= Tuning.Carambole.KeepFootingSpeed * Tuning.Carambole.KeepFootingSpeed)
                {
                    var t = SurfaceCoord.Tangent(world.View, c.GroundHandle, c.GroundParam);
                    world.SetGroundSpeed(c, FV2.Dot(cv, t), t);
                }
                else
                    world.SetSlimeVelocity(c, c.Grounded ? Pop(cv, c.GroundNormal) : cv);
            }
            Velocity = cv;

            if (Charges == 0)
            {
                world.Emit(this, CueOff, c.Position, FV2.Zero, F.One);
                Finish(world, EndReason.Resolved);
            }
        }

        /// <summary>Every end but a second press starts the cooldown now. (A second press ends it through
        /// <see cref="Recast"/>, whose own press starts the cooldown.)</summary>
        private void Finish(PowerWorld world, EndReason reason)
        {
            world.View.StartCooldown(CasterSlime, Slot);
            End(world, reason);
        }

        /// <summary>
        /// Swept contact test over the last tick: the two centres came within <paramref name="reach"/> while
        /// approaching each other. <paramref name="normal"/> points from the cue ball to the other body at the
        /// moment of first contact, so a fast pass-through still splits at the right angle.
        /// </summary>
        public static bool Touching(FV2 p1, FV2 v1, FV2 p2, FV2 v2, F reach, F dt, out FV2 normal)
        {
            normal = FV2.Zero;
            FV2 w = v2 - v1;           // rate of change of the separation
            FV2 d = p2 - p1;           // separation now
            FV2 d0 = d - w * dt;       // separation at the start of the tick
            F r2 = reach * reach;
            if (d0.SqrLength <= r2)
            {
                // Already touching when the tick began (cast while overlapping, or a slow squeeze): judge the
                // direction they had then; bodies drifting apart are not closing and are ignored below.
                normal = d0.NormalizedOr(d.NormalizedOr((-w).NormalizedOr(FV2.Right)));
            }
            else
            {
                // First root of |d0 + w s|² = reach² for s in [0, dt].
                F a = w.SqrLength;
                if (a <= F.Zero) return false;
                F b = FV2.Dot(d0, w);
                if (b >= F.Zero) return false; // moving apart
                F c = d0.SqrLength - r2;
                F disc = b * b - a * c;
                if (disc < F.Zero) return false;
                F s = (-b - F.Sqrt(disc)) / a;
                if (s < F.Zero || s > dt) return false;
                normal = (d0 + w * s).NormalizedOr((-w).NormalizedOr(FV2.Right));
            }
            F closing = -FV2.Dot(w, normal);
            return closing > Tuning.Carambole.MinClosingSpeed;
        }

        /// <summary>
        /// Exchange of the velocity components along <paramref name="n"/> (restitution
        /// <see cref="Tuning.Carambole.Restitution"/>); tangential components are kept.
        /// </summary>
        public static bool Collide(FV2 va, FV2 vb, F ma, F mb, FV2 n, out FV2 outA, out FV2 outB)
        {
            F ua = FV2.Dot(va, n), ub = FV2.Dot(vb, n);
            outA = va; outB = vb;
            if (ua - ub <= F.Zero) return false; // separating
            F e = Tuning.Carambole.Restitution;
            F sum = ma + mb;
            F p = ma * ua + mb * ub;
            F ua2 = (p - mb * e * (ua - ub)) / sum;
            F ub2 = (p + ma * e * (ua - ub)) / sum;
            outA = Cap(va + n * (ua2 - ua));
            outB = Cap(vb + n * (ub2 - ub));
            return true;
        }

        private static FV2 Cap(FV2 v)
        {
            F max = Tuning.Carambole.MaxOutSpeed;
            F l2 = v.SqrLength;
            if (l2 <= max * max) return v;
            return v * (max / F.Sqrt(l2));
        }

        /// <summary>Makes sure a grounded body actually leaves its ground.</summary>
        private static FV2 Pop(FV2 v, FV2 groundNormal)
        {
            F along = FV2.Dot(v, groundNormal);
            if (along >= Tuning.Carambole.GroundPop) return v;
            return Cap(v + groundNormal * (Tuning.Carambole.GroundPop - along));
        }

        private bool IsLocked(int handle) => lockHandles.Contains(handle);

        private void Lock(int handle)
        {
            lockHandles.Add(handle);
            lockUntil.Add(Age + Tuning.Carambole.PairLockout);
        }

        private void ExpireLocks()
        {
            for (int i = lockHandles.Count - 1; i >= 0; i--)
                if (Age >= lockUntil[i]) { lockHandles.RemoveAt(i); lockUntil.RemoveAt(i); }
        }

        public override void DebugShapes(IDebugSink sink)
        {
            sink.Circle(Position, Radius + Tuning.Carambole.ContactSlack);
            sink.Line(Position, Position + Velocity / 4);
        }
    }
}
