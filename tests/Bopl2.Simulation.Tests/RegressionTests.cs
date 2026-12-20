using System.Linq;
using Bopl2.Bridge;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using Xunit;

namespace Bopl2.Simulation.Tests
{
    /// <summary>
    /// Non-regression tests of the fixes of version 1.0.1, one region per fix. Each test fails on 1.0.0.
    /// </summary>
    public class RegressionTests
    {
        // ------------------------------------------------------------------------------------------------------
        // A platform that changes size keeps its bodies at their fraction of the loop: points remembered on the
        // outline (Soleil circles, Fatum ghosts, the Contour slam point) must do the same.
        // ------------------------------------------------------------------------------------------------------

        [Fact]
        public void Rescale_keeps_the_fraction_of_the_loop_and_is_exact_while_the_size_is_unchanged()
        {
            Approx.Equal(F.FromInt(22), SurfaceCoord.Rescale(F.FromInt(20), F.FromInt(60), F.FromInt(66)));
            Approx.Equal(F.FromInt(5), SurfaceCoord.Rescale(F.FromInt(10), F.FromInt(60), F.FromInt(30)));
            F odd = F.Milli(12345);
            Assert.Equal(odd, SurfaceCoord.Rescale(odd, F.FromInt(60), F.FromInt(60)));
            Assert.Equal(odd, SurfaceCoord.Rescale(odd, F.Zero, F.FromInt(60))); // unknown size: left as is
        }

        [Fact]
        public void A_still_body_on_a_growing_platform_stays_in_its_Soleil_circle()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var still = a.Stand(plat, 1, 20);
            a.Cast(caster, PowerKind.Soleil);
            a.Step(80);
            var eye = (SoleilEye)a.World.Effects.Single(e => e.Kind == PowerKind.Soleil);
            Assert.Equal(SoleilPhase.Gaze, eye.Phase);
            for (int k = 0; k < 10; k++) { a.Game.ScalePlatform(plat, F.Milli(1010)); a.Step(); } // about +10 %
            a.RunOut();
            Assert.True(still.Alive);  // 1.0.0: its circle slid 2 u away and it was caught without moving
            Assert.True(caster.Alive);
        }

        [Fact]
        public void A_still_target_on_a_growing_platform_is_struck_on_its_ghost()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 12);
            var idle = a.Stand(plat, 1, 20);
            a.Cast(caster, PowerKind.Fatum);
            var mark = (FatumMark)a.World.Effects.Single(e => e.Kind == PowerKind.Fatum);
            Assert.Equal(1, mark.Count);
            a.Step(30);
            a.Game.ScalePlatform(plat, F.Milli(1100)); // x = 20 becomes x = 20.5
            a.RunOut();
            Assert.Equal(FateState.Struck, mark.State(0));
            Assert.False(idle.Alive); // 1.0.0: its ghost slid 2 u away and it escaped by doing nothing
        }

        [Fact]
        public void The_Contour_slam_point_keeps_its_place_on_a_growing_platform()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var slammer = a.Stand(plat, 0, 10);
            a.Cast(slammer, PowerKind.Contour);
            var wave = (ContourWave)a.World.Effects.Single(e => e.Kind == PowerKind.Contour);
            a.Game.ScalePlatform(plat, F.Milli(1100)); // 0..30 becomes -1.5..31.5; x = 10 becomes x = 9.5
            a.Step();
            Assert.False(wave.Ended);
            var origin = a.Game.SurfacePoint(plat.Handle, wave.Origin, F.Zero);
            Approx.Equal(F.Milli(9500), origin.X);
            Approx.Equal(slammer.Pos.X, origin.X);
        }

        // ------------------------------------------------------------------------------------------------------
        // Verre judges a landing on the state the game left, before any power moves anyone: a power that
        // launches the body in the same tick does not hide the landing, whatever the cast order.
        // ------------------------------------------------------------------------------------------------------

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_slam_onto_the_glass_shatters_whichever_was_cast_first(bool contourFirst)
        {
            var a = new TestArena();
            var glass = a.Platform(0, 30, 0);
            var slammer = a.Stand(glass, 0, 10);  // its Contour fronts reach the landing point this very tick
            var glazier = a.Stand(glass, 2, 25);
            var thrown = a.Fly(1, new FV2(F.Milli(10500), F.Milli(1260)), new FV2(F.Zero, -F.FromInt(50)));
            if (contourFirst)
            {
                a.Cast(slammer, PowerKind.Contour);
                a.Cast(glazier, PowerKind.Verre, FV2.Down);
            }
            else
            {
                a.Cast(glazier, PowerKind.Verre, FV2.Down);
                a.Cast(slammer, PowerKind.Contour);
            }
            a.Step();
            Assert.False(thrown.Alive); // 1.0.0: survived when Contour was cast first (the front flung it first)
            Assert.Contains(a.Drain(), e => e.Power == PowerKind.Verre && e.Cue == GlassPane.CueShatter);
        }

        [Fact]
        public void A_body_shattered_this_tick_is_not_flung_by_a_Contour_front()
        {
            var a = new TestArena();
            var glass = a.Platform(0, 30, 0);
            var slammer = a.Stand(glass, 0, 10);
            var glazier = a.Stand(glass, 2, 25);
            a.Fly(1, new FV2(F.Milli(10500), F.Milli(1260)), new FV2(F.Zero, -F.FromInt(50)));
            a.Cast(slammer, PowerKind.Contour);
            a.Cast(glazier, PowerKind.Verre, FV2.Down);
            a.Step();
            var cues = a.Drain();
            Assert.Contains(cues, e => e.Power == PowerKind.Verre && e.Cue == GlassPane.CueShatter);
            Assert.DoesNotContain(cues, e => e.Power == PowerKind.Contour && e.Cue == ContourWave.CueFling);
        }

        // ------------------------------------------------------------------------------------------------------
        // The Verre warning streaks flag exactly the velocities that could shatter against some surface.
        // ------------------------------------------------------------------------------------------------------

        /// <summary>Hot bodies after one tick of a body flying far from the glass with the native gravity (the
        /// velocity recorded is the one after the game's tick: gravity and drag applied).</summary>
        private static int HotCountFor(FV2 velocity)
        {
            var a = new TestArena();
            var glass = a.Platform(0, 30, 0);
            var caster = a.Stand(glass, 0, 2);
            a.Cast(caster, PowerKind.Verre, FV2.Down);
            var mover = a.Fly(1, new FV2(F.FromInt(70), F.FromInt(40)), velocity);
            mover.Sticky = false;
            a.Step();
            return ((GlassPane)a.World.Effects.Single(e => e.Kind == PowerKind.Verre)).HotCount;
        }

        [Fact]
        public void Ordinary_moves_are_not_flagged_as_dangerous()
        {
            // Thresholds with the native physics: terminal fall 25.4 (x 1.18 = 29.97), jump and wall jump 30 (35.4).
            Assert.Equal(0, HotCountFor(new FV2(F.FromInt(19), -F.Milli(25400)))); // terminal fall + full drift (1.0.0: flagged)
            Assert.Equal(0, HotCountFor(new FV2(F.FromInt(19), F.FromInt(30))));    // running jump (1.0.0: flagged)
            Assert.Equal(0, HotCountFor(new FV2(F.FromInt(30), F.Zero)));           // wall jump (1.0.0: flagged)
        }

        [Fact]
        public void Speeds_that_can_shatter_are_flagged()
        {
            Assert.Equal(1, HotCountFor(new FV2(F.Zero, -F.FromInt(33))));  // down faster than 1.18 x terminal fall
            Assert.Equal(1, HotCountFor(new FV2(F.FromInt(36), F.Zero)));   // sideways faster than 1.18 x a wall jump
            Assert.Equal(1, HotCountFor(new FV2(F.Zero, F.FromInt(42))));   // up faster than 1.18 x a jump
        }

        // ------------------------------------------------------------------------------------------------------
        // A body in a native ability form: its position, the collision the game kills it through and the
        // protection that counts come from the same object (FormRule, used by the bridge for all three).
        // ------------------------------------------------------------------------------------------------------

        [Fact]
        public void A_form_with_its_own_live_collision_is_killed_through_it()
        {
            var v = FormRule.Decide(collisionLive: true, collisionIsOwnBody: false, abilityFound: true, abilityHasCollision: true);
            Assert.Equal(FormSource.ActiveCollision, v.Source);
            Assert.True(v.Killable);
        }

        [Fact]
        public void A_form_found_only_through_its_ability_object_is_killed_through_that_object()
        {
            // 1.0.0: found (present, reported killable) through the ability object, but killed through the
            // missing active collision: every kill failed, Fatum counted an escape, Soleil retried every tick.
            var v = FormRule.Decide(collisionLive: false, collisionIsOwnBody: false, abilityFound: true, abilityHasCollision: true);
            Assert.Equal(FormSource.AbilityObject, v.Source);
            Assert.True(v.Killable);
            Assert.False(FormRule.ReportInvulnerable(v.Killable, collisionInvulnerable: false));
        }

        [Fact]
        public void A_form_is_never_killed_through_the_switched_off_controller()
        {
            // 1.0.0: the active collision was the controller's own (switched off): the kill went to it while the
            // form kept moving.
            var v = FormRule.Decide(collisionLive: true, collisionIsOwnBody: true, abilityFound: true, abilityHasCollision: true);
            Assert.Equal(FormSource.AbilityObject, v.Source);
            Assert.True(v.Killable);
        }

        [Fact]
        public void A_form_no_kill_can_reach_is_reported_invulnerable()
        {
            var v = FormRule.Decide(collisionLive: false, collisionIsOwnBody: false, abilityFound: true, abilityHasCollision: false);
            Assert.True(v.Present);
            Assert.False(v.Killable);
            Assert.True(FormRule.ReportInvulnerable(v.Killable, collisionInvulnerable: false));
        }

        [Fact]
        public void No_live_form_means_absent_and_protection_still_counts()
        {
            Assert.False(FormRule.Decide(false, false, false, false).Present);
            Assert.False(FormRule.Decide(true, true, false, true).Present);
            Assert.True(FormRule.ReportInvulnerable(killable: true, collisionInvulnerable: true));
            Assert.False(FormRule.ReportInvulnerable(killable: true, collisionInvulnerable: false));
        }
    }
}
