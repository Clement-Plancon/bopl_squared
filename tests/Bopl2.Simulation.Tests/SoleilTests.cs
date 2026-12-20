using System.Linq;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using Xunit;

namespace Bopl2.Simulation.Tests
{
    public class SoleilTests
    {
        private static SoleilEye Eye(TestArena a) => (SoleilEye)a.World.Effects.Single(e => e.Kind == PowerKind.Soleil);

        [Fact]
        public void Three_chimes_then_the_eye_opens_then_closes()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            Assert.Equal(CastResult.Cooldown, a.Cast(caster, PowerKind.Soleil));
            var eye = Eye(a);
            int opened = -1, closed = -1, tick = 0;
            var chimes = new System.Collections.Generic.List<int>();
            while (!eye.Ended && tick < 400)
            {
                a.Step(); tick++;
                foreach (var e in a.Drain())
                {
                    if (e.Cue == SoleilEye.CueChime) chimes.Add(e.Value.RoundToInt());
                    if (e.Cue == SoleilEye.CueOpen) opened = tick;
                    if (e.Cue == SoleilEye.CueClose) closed = tick;
                }
            }
            Assert.Equal(new[] { 1, 2, 3 }, chimes); // "un" rings with the cast itself
            Assert.InRange(opened, 75, 77);         // 1.5 s
            Assert.InRange(closed - opened, 59, 62); // 1.2 s
            Assert.True(caster.Alive);
        }

        [Fact]
        public void Whoever_moves_during_the_gaze_is_caught_the_caster_included()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var still = a.Stand(plat, 1, 8);
            var walker = a.Stand(plat, 2, 14);
            a.Cast(caster, PowerKind.Soleil);
            walker.Vel = new FV2(F.FromInt(6), F.Zero); // moving during the count is fine
            a.Step(60);
            walker.Vel = FV2.Zero; // ...stops in time
            a.Step(30);            // the Eye is open
            Assert.Equal(SoleilPhase.Gaze, Eye(a).Phase);
            caster.Vel = new FV2(F.FromInt(-5), F.Zero); // the caster fidgets
            a.RunOut();
            Assert.True(still.Alive);
            Assert.True(walker.Alive);
            Assert.False(caster.Alive);
            Assert.Equal(0, caster.KilledBy);
        }

        [Fact]
        public void A_body_airborne_when_the_eye_opens_falls_out_of_its_circle()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            a.Cast(caster, PowerKind.Soleil);
            a.Step(70);
            var jumper = a.Fly(1, new FV2(F.FromInt(10), F.FromInt(6)), FV2.Zero);
            a.RunOut();
            Assert.False(jumper.Alive);
            Assert.True(caster.Alive);
        }

        [Fact]
        public void A_body_inside_a_native_form_is_watched_like_any_other()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var roller = a.Stand(plat, 1, 10);
            a.Cast(caster, PowerKind.Soleil);
            roller.InAbility = true; roller.Grounded = false; // e.g. curled up in a native form, standing still
            a.Step(80);                                      // the Eye opens on the form
            Assert.Equal(SoleilPhase.Gaze, Eye(a).Phase);
            roller.Vel = new FV2(F.FromInt(12), F.Zero);    // ...and the form rolls away during the gaze
            a.RunOut();
            Assert.False(roller.Alive);
            Assert.True(caster.Alive);
        }

        [Fact]
        public void Small_drift_is_tolerated_and_a_pushed_body_is_caught()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var nudged = a.Stand(plat, 1, 8);
            var pushed = a.Stand(plat, 2, 14);
            a.Cast(caster, PowerKind.Soleil);
            a.Step(90);
            nudged.Pos += new FV2(F.Milli(500), F.Zero);
            pushed.Pos += new FV2(F.Milli(900), F.Zero);
            a.RunOut();
            Assert.True(nudged.Alive);
            Assert.False(pushed.Alive);
        }

        [Fact]
        public void Circles_ride_their_platform()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var rider = a.Stand(plat, 1, 8);
            a.Cast(caster, PowerKind.Soleil);
            a.Step(90);
            // The platform springs 2 u sideways and 1 u down, carrying its passengers with it.
            plat.X0 += F.Two; plat.X1 += F.Two; plat.Y -= F.One;
            caster.Pos += new FV2(F.Two, F.MinusOne);
            rider.Pos += new FV2(F.Two, F.MinusOne);
            a.RunOut();
            Assert.True(caster.Alive);
            Assert.True(rider.Alive);
        }

        [Fact]
        public void One_eye_at_a_time()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var first = a.Stand(plat, 0, 2);
            var second = a.Stand(plat, 1, 8);
            a.Cast(first, PowerKind.Soleil);
            a.Step(10);
            Assert.Equal(CastResult.NoCooldown, a.Cast(second, PowerKind.Soleil));
            Assert.Single(a.World.Effects);
            Assert.Single(a.Game.CooldownRefunds);
        }

        [Fact]
        public void A_protected_body_cannot_be_caught_while_protected()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            var shielded = a.Stand(plat, 1, 8);
            shielded.Invulnerable = true;
            a.Cast(caster, PowerKind.Soleil);
            a.Step(90);
            shielded.Vel = new FV2(F.FromInt(5), F.Zero);
            a.Step(10);
            shielded.Vel = FV2.Zero;
            shielded.Invulnerable = false; // protection ends: its circle is where it stands now
            a.RunOut();
            Assert.True(shielded.Alive);
        }

        [Fact]
        public void A_body_that_appears_during_the_gaze_gets_its_own_circle()
        {
            var a = new TestArena();
            var plat = a.Platform(0, 30, 0);
            var caster = a.Stand(plat, 0, 2);
            a.Cast(caster, PowerKind.Soleil);
            a.Step(90);
            var clone = a.Stand(plat, 1, 12);
            a.Step(5);
            Assert.True(clone.Alive);
            clone.Vel = new FV2(F.FromInt(4), F.Zero);
            a.RunOut();
            Assert.False(clone.Alive);
        }
    }
}
