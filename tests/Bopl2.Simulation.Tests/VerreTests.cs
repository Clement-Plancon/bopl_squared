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
            // Lobbed more gently from just below: hits at 34 u/s, between the crack and shatter speeds of
            // a ceiling (1.04 and 1.18 times the 30 u/s jump).
            var lobbed = a.Fly(2, new FV2(F.FromInt(20), F.FromInt(7)), new FV2(F.Zero, F.FromInt(34)));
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

        /// <summary>A pane whose top is tilted 37° (a rounded corner, a wobbling platform, as far as the normal goes).</summary>
        private static FakeGame.Platform TiltedGlass(TestArena a, out FakeGame.Slime caster)
        {
            var glass = a.Platform(0, 30, 0);
            glass.TopNormal = new FV2(-F.Milli(600), F.Milli(800));
            caster = a.Stand(glass, 0, 2);
            a.Cast(caster, PowerKind.Verre, FV2.Down);
            return glass;
        }

        [Fact]
        public void A_drifting_terminal_fall_onto_a_tilted_pane_is_still_safe()
        {
            var a = new TestArena();
            TiltedGlass(a, out _);
            // Terminal fall (25.4 u/s) with full air drift (19 u/s) into a surface facing the motion: 31.7 u/s
            // against the normal, more than a flat top's shatter speed, but nothing a slime cannot do alone.
            var faller = a.Fly(1, new FV2(F.FromInt(10), F.FromInt(3)), new FV2(F.FromInt(19), -F.Milli(25400)));
            a.Step(20);
            Assert.True(faller.Grounded);
            Assert.True(faller.Alive);
            Assert.DoesNotContain(a.Drain(), e => e.Cue == GlassPane.CueShatter || e.Cue == GlassPane.CueCrack);
        }

        [Fact]
        public void A_boosted_hit_on_a_tilted_pane_shatters()
        {
            var a = new TestArena();
            TiltedGlass(a, out _);
            var thrown = a.Fly(1, new FV2(F.FromInt(10), F.FromInt(4)), new FV2(F.FromInt(30), -F.FromInt(40))); // 50 u/s along -n
            thrown.GravityPerTick = F.Zero;
            a.Step(20);
            Assert.False(thrown.Alive);
        }

        [Fact]
        public void The_shatter_speed_follows_the_surface_a_body_meets()
        {
            var s = new SlimeView { GravityPerTick = F.Milli(1600), MaxFallSpeed = F.FromInt(27), MaxAirSpeed = F.FromInt(19), JumpSpeed = F.FromInt(30) };
            F top = GlassPane.ShatterSpeed(s, FV2.Up), ceiling = GlassPane.ShatterSpeed(s, FV2.Down), side = GlassPane.ShatterSpeed(s, FV2.Right);
            Assert.Equal(29.97, top.ToDouble(), 2);        // 1.18 x terminal fall 25.4
            Assert.Equal(35.4, ceiling.ToDouble(), 2);     // 1.18 x jump 30
            Assert.Equal(35.4, side.ToDouble(), 2);        // 1.18 x jump 30 (a jump off a facing wall)
            Assert.True(GlassPane.CrackSpeed(s, FV2.Up) < top);
        }

        [Fact]
        public void A_dash_that_ends_on_the_glass_shatters()
        {
            var a = new TestArena();
            var glass = a.Platform(0, 30, 0);
            var caster = a.Stand(glass, 0, 2);
            a.Cast(caster, PowerKind.Verre, FV2.Down);
            var dasher = a.Fly(1, new FV2(F.FromInt(15), F.FromInt(6)), new FV2(F.Zero, -F.FromInt(60)));
            dasher.InAbility = true; // the game moves the form; Bopl² only watches it
            a.Step(3);
            Assert.True(dasher.Alive);
            // The form hits the glass and the body comes out of the ability stuck to it.
            dasher.InAbility = false;
            dasher.Grounded = true; dasher.Ground = glass.Handle;
            dasher.Pos = new FV2(F.FromInt(15), F.Milli(760)); dasher.Vel = FV2.Zero;
            a.Step();
            Assert.False(dasher.Alive);
        }

        /// <summary>A target hovering 0.64 u under a glass ceiling, about to be struck upward by a cue ball.</summary>
        private static (FakeGame.Slime target, FakeGame.Slime cue, FakeGame.Slime glazier) PointBlank(TestArena a)
        {
            var floor = a.Platform(0, 30, 0);
            a.Platform(0, 30, 10); // underside at y = 8: a body of radius 0.76 touches it at 7.24
            var glazier = a.Stand(floor, 0, 2);
            var target = a.Fly(1, new FV2(F.FromInt(10), F.Milli(6600)), FV2.Zero);
            target.GravityPerTick = F.Zero;
            var cue = a.Fly(2, new FV2(F.FromInt(10), F.FromInt(5)), new FV2(F.Zero, F.FromInt(40)));
            cue.GravityPerTick = F.Zero;
            return (target, cue, glazier);
        }

        [Fact]
        public void A_point_blank_shot_into_the_glass_shatters_with_the_glass_cast_first()
        {
            var a = new TestArena();
            var (target, cue, glazier) = PointBlank(a);
            a.Cast(glazier, PowerKind.Verre, FV2.Up);
            a.Cast(cue, PowerKind.Carambole);
            a.Step(3);
            Assert.False(target.Alive);
        }

        [Fact]
        public void A_point_blank_shot_into_the_glass_shatters_with_the_shot_cast_first()
        {
            var a = new TestArena();
            var (target, cue, glazier) = PointBlank(a);
            a.Cast(cue, PowerKind.Carambole);
            a.Cast(glazier, PowerKind.Verre, FV2.Up);
            a.Step(3);
            Assert.False(target.Alive);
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
