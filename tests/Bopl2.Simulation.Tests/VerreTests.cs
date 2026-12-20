using System.Linq;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using Xunit;

namespace Bopl2.Simulation.Tests
{
    public class VerreTests
    {
        private static GlassPane Pane(TestArena a) => (GlassPane)a.World.Effects.Single(e => e.Kind == PowerKind.Verre);

        [Fact]
        public void The_cast_vitrifies_the_platform_along_the_aim_or_fizzles_with_a_refund()
        {
            var a = new TestArena();
            var floor = a.Platform(0, 30, 0);
            var ceiling = a.Platform(0, 30, 8);
            var caster = a.Stand(floor, 0, 5);
            Assert.Equal(CastResult.Cooldown, a.Cast(caster, PowerKind.Verre, FV2.Up));
            Assert.Equal(ceiling.Handle, Pane(a).Platform);

            var b = new TestArena();
            var lone = b.Platform(0, 30, 0);
            var c2 = b.Stand(lone, 0, 5);
            Assert.Equal(CastResult.NoCooldown, b.Cast(c2, PowerKind.Verre, FV2.Up));
            Assert.Empty(b.World.Effects);
            Assert.Single(b.Game.CooldownRefunds);
        }

        [Fact]
        public void Falling_onto_glass_from_any_height_is_safe()
        {
            var a = new TestArena();
            var glass = a.Platform(0, 30, 0);
            var caster = a.Stand(glass, 0, 2);
            a.Cast(caster, PowerKind.Verre, FV2.Down);
            var faller = a.Fly(1, new FV2(F.FromInt(15), F.FromInt(60)), FV2.Zero);
            a.Step(150);
            Assert.True(faller.Grounded);
            Assert.True(faller.Alive);
            Assert.Contains(a.Drain(), e => e.Cue == GlassPane.CueTouch);
        }

        [Fact]
        public void Being_slammed_into_glass_shatters_and_a_near_miss_cracks()
        {
            var a = new TestArena();
            var floor = a.Platform(0, 30, 0);
            var ceiling = a.Platform(0, 30, 10);
            var caster = a.Stand(floor, 0, 2);
            // Launched upward into the glass ceiling (a Contour crest, a Carambole cue shot...): the ceiling's
            // underside is at y = 8, so a body touches it when its centre reaches 8 - radius.
            var thrown = a.Fly(1, new FV2(F.FromInt(10), F.FromInt(6)), new FV2(F.Zero, F.FromInt(45)));
            // Lobbed more gently: arrives between the crack and shatter speeds.
            var lobbed = a.Fly(2, new FV2(F.FromInt(20), F.FromInt(6)), new FV2(F.Zero, F.FromInt(34)));
            a.Cast(caster, PowerKind.Verre, FV2.Up);
            Assert.Equal(ceiling.Handle, Pane(a).Platform);
            a.Step(30);
            Assert.False(thrown.Alive);
            Assert.Equal(0, thrown.KilledBy);
            Assert.True(lobbed.Alive);
            Assert.True(lobbed.Grounded);
            var cues = a.Drain();
            // The shatter cue names the victim (its shards take the victim's colour), not the caster.
            Assert.Contains(cues, e => e.Cue == GlassPane.CueShatter && e.PlayerId == thrown.PlayerId);
            Assert.Contains(cues, e => e.Cue == GlassPane.CueCrack);
        }

        [Fact]
        public void The_caster_is_not_immune()
        {
            var a = new TestArena();
            var floor = a.Platform(0, 30, 0);
            a.Platform(0, 30, 10);
            var caster = a.Stand(floor, 0, 2);
            a.Cast(caster, PowerKind.Verre, FV2.Up);
            a.Step();
            caster.Grounded = false; caster.Ground = -1;
            caster.Pos = new FV2(F.FromInt(2), F.FromInt(5));
            caster.Vel = new FV2(F.Zero, F.FromInt(50));
            a.Step(30);
            Assert.False(caster.Alive);
        }

        [Fact]
        public void Bodies_already_on_the_glass_are_not_judged_and_fast_bodies_are_flagged()
        {
            var a = new TestArena();
            var glass = a.Platform(0, 30, 0);
            var caster = a.Stand(glass, 0, 2);
            var sitter = a.Stand(glass, 1, 10);
            sitter.Vel = FV2.Zero;
            a.Cast(caster, PowerKind.Verre, FV2.Down);
            var fast = a.Fly(2, new FV2(F.FromInt(20), F.FromInt(30)), new FV2(F.FromInt(40), F.Zero));
            fast.GravityPerTick = F.Zero;
            fast.Sticky = false;
            a.Step();
            a.Step();
            Assert.True(sitter.Alive);
            Assert.Equal(1, Pane(a).HotCount);
        }

        [Fact]
        public void A_second_cast_moves_the_glass_and_it_reverts_on_time()
        {
            var a = new TestArena();
            var floor = a.Platform(0, 30, 0);
            var ceiling = a.Platform(0, 30, 8);
            var caster = a.Stand(floor, 0, 5);
            a.Cast(caster, PowerKind.Verre, FV2.Up);
            a.Step(10);
            a.Cast(caster, PowerKind.Verre, FV2.Down);
            a.Step();
            Assert.Equal(floor.Handle, Pane(a).Platform);
            int t = a.RunOut();
            Assert.InRange(t, 295, 302); // 6 s after the second cast
            Assert.Contains(a.Drain(), e => e.Cue == GlassPane.CueRevert);
        }

        [Fact]
        public void The_glass_goes_when_its_platform_goes()
        {
            var a = new TestArena();
            var floor = a.Platform(0, 30, 0);
            var caster = a.Stand(floor, 0, 5);
            a.Cast(caster, PowerKind.Verre, FV2.Down);
            a.Step(3);
            a.Game.Platforms.Clear();
            a.Step();
            Assert.Empty(a.World.Effects);
        }
    }
}
