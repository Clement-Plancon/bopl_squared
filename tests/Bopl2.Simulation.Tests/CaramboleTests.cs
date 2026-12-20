using System.Linq;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using Xunit;

namespace Bopl2.Simulation.Tests
{
    public class CaramboleTests
    {
        private static CueBall Ball(TestArena a) => (CueBall)a.World.Effects.Single(e => e.Kind == PowerKind.Carambole);

        [Fact]
        public void The_cue_ball_stops_dead_and_the_target_leaves_at_its_speed()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var target = a.Stand(plat, 1, 20);
            var cue = a.Fly(0, new FV2(F.FromInt(14), F.Zero), new FV2(F.FromInt(20), F.Zero));
            cue.GravityPerTick = F.Zero; // a level flight, to read the exchange exactly
            cue.Sticky = false;
            Assert.Equal(CastResult.NoCooldown, a.Cast(cue, PowerKind.Carambole));
            int t = 0;
            while (target.Grounded && t++ < 50) a.Step();
            Assert.False(target.Grounded);
            // The normal component (along the line of centres) went over, with restitution 1.1: 0.5·(1+1.1)·20 = 21.
            Assert.True(target.Vel.Length > F.FromInt(19));
            Assert.True(cue.Vel.Length < F.FromInt(3));
            Assert.Equal(Tuning.Carambole.Charges - 1, Ball(a).Charges);
            Assert.Contains(a.Drain(), e => e.Cue == CueBall.CueClack);
            Assert.True(target.Alive && cue.Alive); // never lethal by itself
        }

        [Fact]
        public void Collisions_conserve_momentum_and_split_off_centre_hits()
        {
            var n = new FV2(F.One, F.Zero);
            Assert.True(CueBall.Collide(new FV2(F.FromInt(10), F.FromInt(4)), FV2.Zero, F.One, F.One, n, out var a, out var b));
            // Tangential part stays with the cue ball, normal part goes to the target.
            Assert.Equal(F.FromInt(4), a.Y);
            Assert.Equal(F.Zero, b.Y);
            var p = a.X + b.X;
            Assert.InRange((p - F.FromInt(10)).ToDouble(), -1e-6, 1e-6);
            // Separating bodies do not collide.
            Assert.False(CueBall.Collide(new FV2(F.FromInt(-3), F.Zero), FV2.Zero, F.One, F.One, n, out _, out _));
            // A heavier cue ball (Growth) keeps going; a lighter one bounces back.
            CueBall.Collide(new FV2(F.FromInt(10), F.Zero), FV2.Zero, F.FromInt(4), F.One, n, out var heavy, out _);
            CueBall.Collide(new FV2(F.FromInt(10), F.Zero), FV2.Zero, F.Ratio(1, 4), F.One, n, out var light, out _);
            Assert.True(heavy.X > F.FromInt(5));
            Assert.True(light.X < F.Zero);
        }

        [Fact]
        public void A_fast_pass_through_within_one_tick_still_connects()
        {
            // 200 u/s: 4 u in one tick, from 2 u before the target to 2 u past it, never within reach at a tick.
            Assert.True(CueBall.Touching(new FV2(F.FromInt(2), F.Zero), new FV2(F.FromInt(200), F.Zero),
                FV2.Zero, FV2.Zero, F.Milli(1600), F.Ratio(1, 50), out var normal));
            Assert.True(normal.X > F.Zero); // the target is behind the cue ball now; at contact it was ahead
            // A slow brush is ignored.
            Assert.False(CueBall.Touching(FV2.Zero, new FV2(F.One, F.Zero), new FV2(F.One, F.Zero), FV2.Zero,
                F.Milli(1600), F.Ratio(1, 50), out _));
        }

        [Fact]
        public void Being_rammed_while_still_launches_the_cue_ball()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var cue = a.Stand(plat, 0, 20);
            var rammer = a.Fly(1, new FV2(F.FromInt(26), F.Zero), new FV2(F.FromInt(-25), F.Zero));
            rammer.GravityPerTick = F.Zero;
            rammer.Sticky = false;
            a.Cast(cue, PowerKind.Carambole);
            int t = 0;
            while (cue.Grounded && t++ < 50) a.Step();
            Assert.False(cue.Grounded);
            Assert.True(cue.Vel.X < F.FromInt(-20));
            Assert.True(F.Abs(rammer.Vel.X) < F.FromInt(4));
        }

        [Fact]
        public void A_grounded_striker_keeps_its_footing()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var cue = a.Stand(plat, 0, 10);
            var target = a.Stand(plat, 1, 14);
            cue.Vel = new FV2(F.FromInt(19), F.Zero);
            a.Cast(cue, PowerKind.Carambole);
            int t = 0;
            while (target.Grounded && t++ < 50) a.Step();
            Assert.True(cue.Grounded);
            Assert.False(target.Grounded);
            Assert.True(target.Vel.Y >= Tuning.Carambole.GroundPop - F.Milli(10)); // popped off the ground
        }

        [Fact]
        public void Three_charges_then_the_cooldown_starts()
        {
            var a = new TestArena();
            var plat = a.Platform(-60, 60, 0);
            var cue = a.Fly(0, new FV2(F.FromInt(-30), F.FromInt(1)), new FV2(F.FromInt(30), F.Zero));
            cue.GravityPerTick = F.Zero;
            cue.Sticky = false;
            var t1 = a.Stand(plat, 1, -26);
            var t2 = a.Stand(plat, 2, -20);
            var t3 = a.Stand(plat, 3, -14);
            var t4 = a.Stand(plat, 4, -8);
            a.Cast(cue, PowerKind.Carambole);
            var ball = Ball(a);
            // Re-arm the cue ball after each hit so it keeps rolling down the line.
            for (int i = 0; i < 120 && !ball.Ended; i++)
            {
                a.Step();
                cue.Vel = new FV2(F.FromInt(30), F.Zero);
            }
            Assert.True(ball.Ended);
            Assert.Equal(0, ball.Charges);
            Assert.False(t1.Grounded || t2.Grounded || t3.Grounded);
            Assert.True(t4.Grounded); // no charge left for the fourth
            Assert.Single(a.Game.Cooldowns);
        }

        [Fact]
        public void The_status_expires_then_the_cooldown_starts_and_a_second_press_ends_it_early()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var cue = a.Stand(plat, 0, 10);
            a.Cast(cue, PowerKind.Carambole);
            int t = a.RunOut();
            Assert.InRange(t, 200, 202);
            Assert.Single(a.Game.Cooldowns);

            a.Cast(cue, PowerKind.Carambole);
            a.Step(10);
            Assert.Equal(CastResult.Cooldown, a.Cast(cue, PowerKind.Carambole)); // routed to the live cue ball
            a.Step();
            Assert.Empty(a.World.Effects);
        }

        [Fact]
        public void The_same_pair_does_not_retrigger_and_projectiles_are_left_alone()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var cue = a.Fly(0, new FV2(F.FromInt(10), F.FromInt(1)), new FV2(F.FromInt(20), F.Zero));
            cue.GravityPerTick = F.Zero;
            cue.Sticky = false;
            var arrow = a.Game.AddObject(new FV2(F.FromInt(12), F.One), FV2.Zero, ObjectClass.Projectile);
            arrow.Gravity = F.Zero;
            var crate = a.Game.AddObject(new FV2(F.FromInt(16), F.One), FV2.Zero, ObjectClass.Item);
            crate.Gravity = F.Zero;
            a.Cast(cue, PowerKind.Carambole);
            for (int i = 0; i < 40; i++) a.Step();
            Assert.Equal(FV2.Zero, arrow.Vel);
            Assert.True(crate.Vel.X > F.FromInt(20)); // light: it flies faster than the cue ball came in
            Assert.Equal(Tuning.Carambole.Charges - 1, Ball(a).Charges);
        }

        [Fact]
        public void The_status_ends_with_its_body_and_the_cooldown_starts()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var cue = a.Stand(plat, 0, 10);
            a.Cast(cue, PowerKind.Carambole);
            a.Step(5);
            cue.Alive = false;
            a.Step();
            Assert.Empty(a.World.Effects);
            // A revived body comes back with the slot spent, never with a free cue ball.
            Assert.Contains((cue.Handle, 0), a.Game.Cooldowns);
        }

        [Fact]
        public void A_body_missing_from_the_round_for_a_while_cannot_rearm_for_free()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var cue = a.Stand(plat, 0, 10);
            Assert.Equal(CastResult.NoCooldown, a.Cast(cue, PowerKind.Carambole));
            a.Step(3);
            cue.Hidden = true; // waiting to be revived
            a.Step(5);
            Assert.Empty(a.World.Effects);
            Assert.Contains((cue.Handle, 0), a.Game.Cooldowns);
        }

        [Fact]
        public void Inside_a_native_ability_form_the_cue_ball_is_suspended_not_cancelled()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var cue = a.Stand(plat, 0, 10);
            var target = a.Stand(plat, 1, 14);
            a.Cast(cue, PowerKind.Carambole);
            a.Step();
            // A dash: the game moves the form straight through the target; Bopl² must not strike from (or onto) it.
            cue.InAbility = true; cue.Grounded = false; cue.Ground = -1;
            cue.Vel = new FV2(F.FromInt(40), F.Zero);
            a.Step(10);
            var ball = (CueBall)a.World.Effects.Single(e => e.Kind == PowerKind.Carambole);
            Assert.Equal(Tuning.Carambole.Charges, ball.Charges);
            Assert.True(target.Grounded);
            Assert.Empty(a.Game.Cooldowns);
            Assert.DoesNotContain(a.Game.Log, l => l.StartsWith("ignored write"));
            // Out of the form: the status resumes with its clock, and still ends on time with its cooldown.
            cue.InAbility = false;
            a.Step(Tuning.Carambole.Duration.FloorToInt() * 50 + 10);
            Assert.Empty(a.World.Effects);
            Assert.Contains((cue.Handle, 0), a.Game.Cooldowns);
        }

        [Fact]
        public void A_grounded_striker_stops_dead_and_creates_no_energy()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var cue = a.Stand(plat, 0, 10);
            var target = a.Stand(plat, 1, F.FromInt(11) + F.Milli(700));
            cue.Vel = new FV2(F.FromInt(19), F.Zero); // walking into the target
            a.Cast(cue, PowerKind.Carambole);
            a.Step();
            Assert.True(cue.Grounded);
            Assert.True(cue.Vel.Length < Tuning.Carambole.KeepFootingSpeed);
            Assert.Contains(a.Game.GroundSpeedWrites, w => w.slime == cue.Handle);
            Assert.False(target.Grounded);
            // Momentum in = 19 (equal masses) and momentum out = 19: the striker gave its speed away.
            F momentumOut = cue.Vel.X + target.Vel.X;
            Assert.True(momentumOut <= F.FromInt(19) + F.Milli(10), $"momentum out {momentumOut}");
        }
    }
}
