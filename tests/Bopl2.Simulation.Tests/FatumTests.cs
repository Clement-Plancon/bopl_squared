using System.Linq;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using Xunit;

namespace Bopl2.Simulation.Tests
{
    public class FatumTests
    {
        private static FatumMark Mark(TestArena a) => (FatumMark)a.World.Effects.Single(e => e.Kind == PowerKind.Fatum);

        [Fact]
        public void A_target_that_does_nothing_is_struck_when_the_bell_tolls()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var idle = a.Stand(plat, 1, 8);
            Assert.Equal(CastResult.Cooldown, a.Cast(caster, PowerKind.Fatum));
            var mark = Mark(a);
            Assert.Equal(1, mark.Count);
            Approx.Equal(idle.Pos, mark.Ghost(0)); // no momentum: the ghost sits on the body itself

            int ticks = a.RunOut();
            Assert.InRange(ticks, 60, 62); // 1.2 s at 50 ticks/s
            Assert.False(idle.Alive);
            Assert.Equal(0, idle.KilledBy);
            Assert.True(caster.Alive);
            Assert.Contains(a.Drain(), e => e.Cue == FatumMark.CueStrike);
        }

        [Fact]
        public void Stepping_one_radius_off_the_ghost_escapes()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var target = a.Stand(plat, 1, 8);
            a.Cast(caster, PowerKind.Fatum);
            var mark = Mark(a);
            a.Step(30);
            target.Pos = new FV2(target.Pos.X + target.Radius + F.Milli(50), target.Pos.Y); // a short step aside
            a.RunOut();
            Assert.True(target.Alive);
            Assert.Equal(FateState.Escaped, mark.State(0));
            Assert.Contains(a.Drain(), e => e.Cue == FatumMark.CueEscape);
        }

        [Fact]
        public void A_runner_is_projected_along_the_surface_and_must_change_course()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 60, 0);
            var caster = a.Stand(plat, 0, 2);
            var runner = a.Stand(plat, 1, 10);
            runner.Vel = new FV2(F.FromInt(10), F.Zero);
            var stopper = a.Stand(plat, 2, 12);
            stopper.Vel = new FV2(F.FromInt(-10), F.Zero);
            a.Cast(caster, PowerKind.Fatum);
            var mark = Mark(a);
            // 10 u/s for 1.2 s along the top surface.
            Assert.InRange((mark.Ghost(0).X - F.FromInt(22)).ToDouble(), -0.01, 0.01);
            Assert.InRange((mark.Ghost(1).X - F.Zero).ToDouble(), -0.01, 0.01);
            a.Step(20);
            stopper.Vel = FV2.Zero; // changes its mind: stops well short of its ghost
            a.RunOut();
            Assert.False(runner.Alive);
            Assert.True(stopper.Alive);
        }

        [Fact]
        public void A_ballistic_target_is_predicted_onto_its_landing_spot()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var caster = a.Stand(plat, 0, 2);
            var flyer = a.Fly(1, new FV2(F.FromInt(6), F.FromInt(4)), new FV2(F.FromInt(6), F.FromInt(12)));
            a.Cast(caster, PowerKind.Fatum);
            var ghost = Mark(a).Ghost(0);
            a.RunOut();
            Assert.True(flyer.Grounded); // it landed during the countdown...
            Assert.InRange(FV2.Distance(flyer.Pos, ghost).ToDouble(), 0, flyer.Radius.ToDouble() * 0.5); // ...on its ghost
            Assert.False(flyer.Alive);
        }

        [Fact]
        public void Air_control_saves_a_ballistic_target()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 40, 0);
            var caster = a.Stand(plat, 0, 2);
            var flyer = a.Fly(1, new FV2(F.FromInt(6), F.FromInt(4)), new FV2(F.FromInt(6), F.FromInt(12)));
            a.Cast(caster, PowerKind.Fatum);
            a.Step(5);
            flyer.Vel = new FV2(F.FromInt(-2), flyer.Vel.Y); // steers back
            a.RunOut();
            Assert.True(flyer.Alive);
        }

        [Fact]
        public void Only_enemies_within_the_pulse_are_marked_and_an_empty_pulse_is_refunded()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 60, 0);
            var caster = a.Stand(plat, 0, 2, team: 0);
            var ally = a.Stand(plat, 1, 6, team: 0);
            var far = a.Stand(plat, 2, 40, team: 2);
            Assert.Equal(CastResult.NoCooldown, a.Cast(caster, PowerKind.Fatum));
            Assert.Empty(a.World.Effects);
            Assert.Single(a.Game.CooldownRefunds);
            Assert.Equal(Tuning.Fatum.FizzleCooldown, a.Game.CooldownRefunds[0].remaining);

            var near = a.Stand(plat, 3, 9, team: 3);
            a.Step(); // the slime list is read once per tick
            Assert.Equal(CastResult.Cooldown, a.Cast(caster, PowerKind.Fatum));
            Assert.Equal(1, Mark(a).Count);
            Assert.Equal(near.Handle, Mark(a).TargetHandle(0));
            a.RunOut();
            Assert.True(caster.Alive && ally.Alive && far.Alive);
        }

        [Fact]
        public void A_target_missing_for_a_moment_stays_marked()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var target = a.Stand(plat, 1, 8);
            a.Cast(caster, PowerKind.Fatum);
            var mark = Mark(a);
            a.Step(10);
            target.Hidden = true;   // between two native forms, or the like
            a.Step(5);
            target.Hidden = false;  // back where it was, still on its ghost
            a.RunOut();
            Assert.Equal(FateState.Struck, mark.State(0));
            Assert.False(target.Alive);
        }

        [Fact]
        public void A_target_inside_a_native_form_is_judged_by_its_form()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var target = a.Stand(plat, 1, 8);
            a.Cast(caster, PowerKind.Fatum);
            var mark = Mark(a);
            target.InAbility = true; target.Grounded = false;
            target.Vel = new FV2(F.FromInt(20), F.Zero); // a dash carries it off its ghost
            a.RunOut();
            Assert.Equal(FateState.Escaped, mark.State(0));
            Assert.True(target.Alive);
        }

        [Fact]
        public void A_target_that_dies_first_is_forgotten()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var target = a.Stand(plat, 1, 8);
            a.Cast(caster, PowerKind.Fatum);
            a.Step(10);
            target.Alive = false;
            var mark = Mark(a);
            a.RunOut();
            Assert.Equal(FateState.Gone, mark.State(0));
            Assert.DoesNotContain(a.Game.Log, l => l.StartsWith("kill"));
        }

        [Fact]
        public void The_ghost_of_a_grounded_target_rides_its_platform()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var target = a.Stand(plat, 1, 8);
            a.Cast(caster, PowerKind.Fatum);
            var mark = Mark(a);
            // The platform (and everyone on it) is shoved 3 u to the right and 1 u up.
            plat.X0 += F.FromInt(3); plat.X1 += F.FromInt(3); plat.Y += F.One;
            caster.Pos += new FV2(F.FromInt(3), F.One);
            target.Pos += new FV2(F.FromInt(3), F.One);
            a.Step();
            Approx.Equal(target.Pos, mark.Ghost(0));
            a.RunOut();
            Assert.False(target.Alive); // it did not move relative to its ground: fate still holds
        }

        [Fact]
        public void A_Soleil_gaze_holds_the_bell_until_the_eye_closes()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var seer = a.Stand(plat, 0, 2);
            var fate = a.Stand(plat, 1, 4);
            var target = a.Stand(plat, 2, 10);
            a.Cast(seer, PowerKind.Soleil);
            a.Step(80); // the Eye is open
            a.Cast(fate, PowerKind.Fatum);
            var mark = (FatumMark)a.World.Effects.Single(e => e.Kind == PowerKind.Fatum);
            a.Step(40);
            Assert.False(mark.Ended);
            Assert.True(mark.Elapsed < F.Ratio(1, 10));
            // The Eye closes ~1.2 s after it opened; the remaining 1.2 s of the countdown then runs.
            int t = a.RunOut();
            Assert.True(mark.Ended);
            Assert.InRange(t, 75, 100);
        }

        [Fact]
        public void Same_scene_same_outcome()
        {
            string Run()
            {
                var a = new TestArena();
                var plat = a.Platform(0, 40, 0);
                var c = a.Stand(plat, 0, 2);
                a.Fly(1, new FV2(F.FromInt(7), F.FromInt(3)), new FV2(F.FromInt(5), F.FromInt(9)));
                var r = a.Stand(plat, 2, 9); r.Vel = new FV2(F.FromInt(7), F.Zero);
                a.Cast(c, PowerKind.Fatum);
                a.RunOut();
                return string.Join("|", a.Drain().Select(e => $"{e.Tick}:{e.Cue}:{e.A.X.Raw}:{e.A.Y.Raw}")) + string.Join(",", a.Game.Log);
            }
            Assert.Equal(Run(), Run());
        }
    }
}
