using System.Collections.Generic;
using Bopl2.Sim;
using Xunit;

namespace Bopl2.Simulation.Tests
{
    /// <summary>Rules of the effect container itself, independent of any one power.</summary>
    public class PowerWorldTests
    {
        private const PowerKind TestKind = (PowerKind)9;

        private sealed class CountingEffect : Effect
        {
            public int Steps;
            public int Ends;
            public F Life = F.FromInt(1);
            public bool Recastable;
            public int Recasts;
            public PowerWorld SpawnChildOnFirstStep;
            public override bool AcceptsRecast => Recastable;

            public override void Step(PowerWorld world, F dt)
            {
                Steps++;
                if (SpawnChildOnFirstStep != null && Steps == 1)
                    world.SpawnChild(new CountingEffect(), this);
                if (Age >= Life) End(world, EndReason.Expired);
            }

            public override CastResult Recast(PowerWorld world, in CastCommand cmd)
            {
                Recasts++;
                End(world, EndReason.Resolved);
                return CastResult.Cooldown;
            }

            protected override void OnEnd(PowerWorld world, EndReason reason) => Ends++;
        }

        private sealed class TestLogic : IPowerLogic
        {
            public readonly List<CountingEffect> Spawned = new List<CountingEffect>();
            public bool Recastable;
            public PowerKind Kind => TestKind;
            public F Cooldown => F.FromInt(3);

            public CastResult Cast(PowerWorld world, in CastCommand cmd)
            {
                var e = world.Spawn(new CountingEffect { Recastable = Recastable }, cmd);
                Spawned.Add(e);
                return Recastable ? CastResult.NoCooldown : CastResult.Cooldown;
            }
        }

        private static CastCommand Cmd(int key, int player = 0) =>
            new CastCommand { Kind = TestKind, CasterKey = key, PlayerId = player, Team = player, SlimeHandle = 1, Aim = FV2.Right, Scale = F.One };

        [Fact]
        public void Effects_age_and_expire_after_their_life()
        {
            var game = new FakeGame();
            var world = new PowerWorld(game);
            var logic = new TestLogic();
            world.Register(logic);
            world.Cast(Cmd(1));
            int ticks = 0;
            while (world.Effects.Count > 0 && ticks < 1000) { game.StepGame(world); ticks++; }
            // 1/50 s is not exact in Q31.32 (truncated), so 50 ticks sum to slightly less than 1 s: the effect ends
            // on tick 50 or 51, never earlier and never later.
            Assert.InRange(ticks, 50, 51);
            Assert.Equal(1, logic.Spawned[0].Ends);
            Assert.Equal(EndReason.Expired, logic.Spawned[0].EndedBy);
        }

        [Fact]
        public void Time_stop_freezes_effects()
        {
            var game = new FakeGame();
            var world = new PowerWorld(game);
            var logic = new TestLogic();
            world.Register(logic);
            world.Cast(Cmd(1));
            game.Stopped = true;
            for (int i = 0; i < 200; i++) game.StepGame(world);
            Assert.Equal(0, logic.Spawned[0].Steps);
            Assert.Equal(F.Zero, logic.Spawned[0].Age);
            game.Stopped = false;
            game.StepGame(world);
            Assert.Equal(1, logic.Spawned[0].Steps);
        }

        [Fact]
        public void Recast_is_routed_to_the_live_effect_of_the_same_caster_only()
        {
            var game = new FakeGame();
            var world = new PowerWorld(game);
            var logic = new TestLogic { Recastable = true };
            world.Register(logic);
            Assert.Equal(CastResult.NoCooldown, world.Cast(Cmd(1)));
            Assert.Equal(CastResult.NoCooldown, world.Cast(Cmd(2, player: 1))); // another caster: new effect
            Assert.Equal(2, logic.Spawned.Count);
            Assert.Equal(CastResult.Cooldown, world.Cast(Cmd(1)));            // same caster: recast
            Assert.Equal(1, logic.Spawned[0].Recasts);
            Assert.Equal(0, logic.Spawned[1].Recasts);
            game.StepGame(world);
            Assert.Single(world.Effects);
        }

        [Fact]
        public void Effects_spawned_during_a_step_join_after_it_in_creation_order()
        {
            var game = new FakeGame();
            var world = new PowerWorld(game);
            var logic = new TestLogic();
            world.Register(logic);
            world.Cast(Cmd(1));
            logic.Spawned[0].SpawnChildOnFirstStep = world;
            game.StepGame(world);
            Assert.Equal(2, world.Effects.Count);
            var child = (CountingEffect)world.Effects[1];
            Assert.Equal(0, child.Steps); // not stepped in the tick it was created
            Assert.True(world.Effects[0].Id < world.Effects[1].Id);
            Assert.Equal(world.Effects[0].OwnerId, child.OwnerId);
        }

        [Fact]
        public void Reset_ends_everything_once_and_clears_cues()
        {
            var game = new FakeGame();
            var world = new PowerWorld(game);
            var logic = new TestLogic();
            world.Register(logic);
            world.Cast(Cmd(1));
            world.Cast(Cmd(2));
            world.Emit(TestKind, 1, 0, 0, FV2.Zero, FV2.Zero, F.Zero);
            world.Reset();
            Assert.Empty(world.Effects);
            Assert.Equal(0, world.Fx.Count);
            Assert.All(logic.Spawned, e => Assert.Equal(1, e.Ends));
            Assert.All(logic.Spawned, e => Assert.Equal(EndReason.Reset, e.EndedBy));
        }

        [Fact]
        public void A_slime_is_killed_at_most_once_per_tick()
        {
            var game = new FakeGame();
            var world = new PowerWorld(game);
            var s = game.AddSlime(1, new FV2(F.Zero, F.FromInt(5)));
            world.Register(new TestLogic());
            world.Cast(Cmd(1));
            game.StepGame(world);
            Assert.True(world.Kill(s.Handle, 0));
            Assert.False(world.Kill(s.Handle, 2));
            Assert.Equal(0, s.KilledBy);
        }

        [Fact]
        public void Fx_queue_drops_oldest_when_full()
        {
            var q = new FxQueue(4);
            for (int i = 0; i < 6; i++) q.Push(new FxEvent { Cue = (byte)i });
            Assert.Equal(4, q.Count);
            Assert.Equal(2, q.Dropped);
            Assert.True(q.TryPop(out var first));
            Assert.Equal(2, first.Cue);
        }

        [Fact]
        public void Unknown_power_casts_are_harmless()
        {
            var world = new PowerWorld(new FakeGame());
            Assert.Equal(CastResult.Cooldown, world.Cast(new CastCommand { Kind = (PowerKind)12 }));
            Assert.Empty(world.Effects);
        }

        [Fact]
        public void Slime_snapshots_are_only_refreshed_inside_a_game_tick()
        {
            // The presentation layer runs at the frame rate and may look at the world between game ticks: that must
            // never change what the simulation sees on its next tick.
            var a = new TestArena();
            var p = a.Platform(0, 20, 0);
            var s = a.Stand(p, 1, 5);
            a.Step();
            Assert.Equal(F.FromInt(5), a.World.Slimes[0].Position.X);

            a.World.SimulationOpen = false;          // between ticks
            a.Game.TickValue++;
            s.Pos = new FV2(F.FromInt(9), s.Pos.Y);
            Assert.Equal(F.FromInt(5), a.World.Slimes[0].Position.X);   // stale on purpose

            a.World.SimulationOpen = true;           // the next game tick
            Assert.Equal(F.FromInt(9), a.World.Slimes[0].Position.X);
        }

        [Fact]
        public void A_cast_inside_the_tick_never_freezes_the_snapshot_the_step_sees()
        {
            // Casts arrive while the game is still stepping its objects: a snapshot taken then may be half-updated.
            // The step that follows, in the same tick, must read the end-of-tick state.
            var a = new TestArena();
            var p = a.Platform(0, 30, 0);
            var caster = a.Stand(p, 0, 2);
            var target = a.Stand(p, 1, 8);
            a.Step();
            a.Cast(caster, PowerKind.Fatum);         // takes a snapshot at this tick
            target.Pos = new FV2(F.FromInt(11), target.Pos.Y); // the game moves the target later in the same tick
            a.World.Step(a.Game.Dt);                 // the post-tick step, same tick number
            Assert.True(a.World.FindSlime(target.Handle, out var seen));
            Assert.Equal(F.FromInt(11), seen.Position.X);
        }

        [Fact]
        public void The_tick_length_comes_from_the_game_for_this_tick_not_from_history()
        {
            var a = new TestArena();
            a.Game.Dt = F.Ratio(1, 60);
            // A fresh world that has never been stepped already predicts with the game's own tick length.
            Assert.Equal(F.Ratio(1, 60), a.World.TickDt);
        }

        [Fact]
        public void Velocity_writes_skip_bodies_in_a_native_form()
        {
            var a = new TestArena();
            var p = a.Platform(0, 30, 0);
            var s = a.Stand(p, 1, 8);
            s.InAbility = true; s.Grounded = false;
            a.Step();
            Assert.True(a.World.FindSlime(s.Handle, out var v));
            Assert.True(v.InAbility);
            a.World.SetSlimeVelocity(v, new FV2(F.Zero, F.FromInt(30)));
            Assert.DoesNotContain(a.Game.Log, l => l.StartsWith("ignored write"));
            Assert.False(a.World.WrittenVelocity(s.Handle, out _, out _));
        }
    }
}
