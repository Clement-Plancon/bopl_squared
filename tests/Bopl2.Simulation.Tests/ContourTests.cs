using System.Linq;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using Xunit;

namespace Bopl2.Simulation.Tests
{
    public class ContourTests
    {
        private static (FakeGame game, PowerWorld world, FakeGame.Platform plat) Arena(int length = 20)
        {
            var game = new FakeGame();
            var world = new PowerWorld(game);
            world.Register(new ContourLogic());
            var plat = game.AddPlatform(F.Zero, F.FromInt(length), F.Zero);
            return (game, world, plat);
        }

        private static FakeGame.Slime Stand(FakeGame game, FakeGame.Platform p, int player, F x)
        {
            var s = game.AddSlime(player, new FV2(x, F.Zero), grounded: true);
            s.Ground = p.Handle;
            return s;
        }

        private static CastCommand Cast(FakeGame.Slime caster) => new CastCommand
        {
            Kind = PowerKind.Contour, CasterKey = 1, PlayerId = caster.PlayerId, Team = caster.Team,
            SlimeHandle = caster.Handle, Position = caster.Pos, Aim = FV2.Right, Scale = F.One, Grounded = caster.Grounded,
        };

        [Fact]
        public void Wrap_and_signed_offset_respect_the_loop()
        {
            F p = F.FromInt(40);
            Assert.Equal(F.FromInt(5), ContourWave.Wrap(F.FromInt(45), p));
            Assert.Equal(F.FromInt(35), ContourWave.Wrap(F.FromInt(-5), p));
            Assert.Equal(F.FromInt(-10), ContourWave.SignedOffset(F.FromInt(30), F.FromInt(0), p));
            Assert.Equal(F.FromInt(10), ContourWave.SignedOffset(F.FromInt(5), F.FromInt(35), p));
            Assert.Equal(F.FromInt(20), ContourWave.SignedOffset(F.FromInt(20), F.FromInt(0), p)); // antipode: +P/2
        }

        [Fact]
        public void Ripple_launches_a_grounded_enemy_once_and_spares_the_caster()
        {
            var (game, world, plat) = Arena();
            var caster = Stand(game, plat, 0, F.FromInt(4));
            var enemy = Stand(game, plat, 1, F.FromInt(12));
            Assert.Equal(CastResult.Cooldown, world.Cast(Cast(caster)));
            int t = 0;
            while (enemy.Grounded && t++ < 200) game.StepGame(world);
            Assert.False(enemy.Grounded);
            // Thrown along the surface normal (up) and along the direction of travel (tangent is numerically derived).
            Assert.InRange((enemy.Vel.Y - Tuning.Contour.LaunchNormal).ToDouble(), -0.01, 0.01);
            Assert.InRange((enemy.Vel.X - Tuning.Contour.LaunchTangent).ToDouble(), -0.01, 0.01);
            // 8 u at 24 u/s: the front needs a third of a second (17 ticks of 1/50 s), give or take its width.
            Assert.InRange(t, 13, 18);
            for (int i = 0; i < 200 && world.Effects.Count > 0; i++) game.StepGame(world);
            Assert.Empty(world.Effects);
            Assert.True(caster.Grounded);
            Assert.Equal(F.Zero, caster.Vel.Y);
        }

        [Fact]
        public void Jumping_over_the_front_dodges_it()
        {
            var (game, world, plat) = Arena();
            var caster = Stand(game, plat, 0, F.FromInt(2));
            var enemy = Stand(game, plat, 1, F.FromInt(10));
            world.Cast(Cast(caster));
            // The enemy hops just before the front arrives (front speed 24 u/s, 8 u away: ~0.33 s).
            for (int i = 0; i < 12; i++) game.StepGame(world);
            enemy.Grounded = false; enemy.Ground = -1; enemy.Vel = new FV2(F.Zero, F.FromInt(15));
            for (int i = 0; i < 200 && world.Effects.Count > 0; i++) game.StepGame(world);
            Assert.True(enemy.Vel.Y < F.FromInt(15)); // only gravity acted on it
            Assert.DoesNotContain(world.Fx.Count > 0 ? Drain(world).Where(e => e.Cue == ContourWave.CueFling).Select(e => e.A.X).ToArray() : new F[0], x => x == enemy.Pos.X);
        }

        [Fact]
        public void Fronts_travel_both_ways_and_the_far_side_crest_also_throws_the_caster()
        {
            var (game, world, plat) = Arena(20); // perimeter 40, antipode of x=5 on top is x=15 on the bottom
            var caster = Stand(game, plat, 0, F.FromInt(5));
            var left = Stand(game, plat, 1, F.FromInt(1));
            world.Cast(Cast(caster));
            var wave = (ContourWave)world.Effects[0];
            game.StepGame(world);
            Assert.True(wave.Travel > F.Zero);
            for (int i = 0; i < 200 && world.Effects.Count > 0; i++) game.StepGame(world);
            Assert.True(wave.Crested);
            Assert.False(left.Grounded);
            Assert.True(left.Vel.X < F.Zero); // backward front pushes towards decreasing arc length
        }

        [Fact]
        public void Slimes_on_other_platforms_are_untouched()
        {
            var (game, world, plat) = Arena();
            var other = game.AddPlatform(F.FromInt(30), F.FromInt(40), F.FromInt(5));
            var caster = Stand(game, plat, 0, F.FromInt(4));
            var far = game.AddSlime(1, new FV2(F.FromInt(35), F.FromInt(5)), grounded: true);
            far.Ground = other.Handle;
            world.Cast(Cast(caster));
            for (int i = 0; i < 200 && world.Effects.Count > 0; i++) game.StepGame(world);
            Assert.True(far.Grounded);
        }

        [Fact]
        public void Resting_objects_are_dislodged_but_fast_projectiles_are_not()
        {
            var (game, world, plat) = Arena();
            var caster = Stand(game, plat, 0, F.FromInt(2));
            var mine = game.AddObject(new FV2(F.FromInt(8), F.Milli(300)), FV2.Zero, ObjectClass.Projectile);
            mine.Gravity = F.Zero;
            var arrow = game.AddObject(new FV2(F.FromInt(14), F.Milli(300)), new FV2(F.FromInt(-30), F.Zero), ObjectClass.Projectile);
            arrow.Gravity = F.Zero;
            world.Cast(Cast(caster));
            for (int i = 0; i < 200 && world.Effects.Count > 0; i++) game.StepGame(world);
            Assert.True(mine.Vel.Y > F.FromInt(10));
            Assert.Equal(F.Zero, arrow.Vel.Y);
        }

        [Fact]
        public void Casting_in_the_air_slams_the_platform_below_or_fizzles_with_a_refund()
        {
            var (game, world, plat) = Arena();
            var caster = game.AddSlime(0, new FV2(F.FromInt(6), F.FromInt(4)));
            var enemy = Stand(game, plat, 1, F.FromInt(10));
            Assert.Equal(CastResult.Cooldown, world.Cast(Cast(caster)));
            bool launched = false;
            for (int i = 0; i < 200 && world.Effects.Count > 0; i++) { game.StepGame(world); launched |= !enemy.Grounded; }
            Assert.True(launched);

            var (game2, world2, _) = Arena();
            var high = game2.AddSlime(0, new FV2(F.FromInt(6), F.FromInt(30)));
            Assert.Equal(CastResult.NoCooldown, world2.Cast(Cast(high)));
            Assert.Empty(world2.Effects);
            Assert.Single(game2.CooldownRefunds);
        }

        [Fact]
        public void Ripple_ends_when_its_platform_disappears()
        {
            var (game, world, plat) = Arena();
            var caster = Stand(game, plat, 0, F.FromInt(4));
            world.Cast(Cast(caster));
            game.StepGame(world);
            game.Platforms.Remove(plat);
            game.StepGame(world);
            Assert.Empty(world.Effects);
        }

        [Fact]
        public void Identical_inputs_give_identical_results()
        {
            string Run()
            {
                var (game, world, plat) = Arena(24);
                var caster = Stand(game, plat, 0, F.FromInt(3));
                Stand(game, plat, 1, F.FromInt(9));
                Stand(game, plat, 2, F.FromInt(20));
                world.Cast(Cast(caster));
                for (int i = 0; i < 300; i++) game.StepGame(world);
                return string.Join(";", game.SlimeList.Select(s => $"{s.Pos.X.Raw},{s.Pos.Y.Raw},{s.Vel.X.Raw},{s.Vel.Y.Raw}"));
            }
            Assert.Equal(Run(), Run());
        }

        private static System.Collections.Generic.List<FxEvent> Drain(PowerWorld w)
        {
            var list = new System.Collections.Generic.List<FxEvent>();
            while (w.Fx.TryPop(out var e)) list.Add(e);
            return list;
        }
    }
}
