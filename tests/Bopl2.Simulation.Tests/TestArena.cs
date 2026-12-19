using System.Collections.Generic;
using Bopl2.Sim;
using Bopl2.Sim.Powers;

namespace Bopl2.Simulation.Tests
{
    /// <summary>A fake game with every Bopl² power registered, plus small helpers to stage scenes.</summary>
    public sealed class TestArena
    {
        public readonly FakeGame Game = new FakeGame();
        public readonly PowerWorld World;
        private int nextKey = 1;
        private readonly Dictionary<(int, PowerKind), int> keys = new Dictionary<(int, PowerKind), int>();

        public TestArena()
        {
            World = new PowerWorld(Game);
            World.Register(new ContourLogic());
            World.Register(new FatumLogic());
            World.Register(new SoleilLogic());
            World.Register(new CaramboleLogic());
            World.Register(new VerreLogic());
        }

        public FakeGame.Platform Platform(int x0, int x1, int y) => Game.AddPlatform(F.FromInt(x0), F.FromInt(x1), F.FromInt(y));

        /// <summary>A slime standing on top of <paramref name="p"/> at <paramref name="x"/>.</summary>
        public FakeGame.Slime Stand(FakeGame.Platform p, int player, F x, int team = -1)
        {
            var s = Game.AddSlime(player, new FV2(x, p.Y), team, grounded: true);
            s.Ground = p.Handle;
            return s;
        }

        public FakeGame.Slime Stand(FakeGame.Platform p, int player, int x, int team = -1) => Stand(p, player, F.FromInt(x), team);

        public FakeGame.Slime Fly(int player, FV2 pos, FV2 vel, int team = -1)
        {
            var s = Game.AddSlime(player, pos, team);
            s.Vel = vel;
            return s;
        }

        /// <summary>The ability key of a slime's power (stable per slime and power, like the game's component).</summary>
        public int Key(FakeGame.Slime s, PowerKind kind)
        {
            if (!keys.TryGetValue((s.Handle, kind), out int k)) { k = nextKey++; keys[(s.Handle, kind)] = k; }
            return k;
        }

        public CastCommand Command(FakeGame.Slime s, PowerKind kind, FV2 aim, int slot = 0) => new CastCommand
        {
            Kind = kind, CasterKey = Key(s, kind), PlayerId = s.PlayerId, Team = s.Team, Slot = slot,
            SlimeHandle = s.Handle, Position = s.Pos, Aim = aim, Scale = s.Scale, Grounded = s.Grounded,
        };

        public CastResult Cast(FakeGame.Slime s, PowerKind kind) => World.Cast(Command(s, kind, FV2.Right));
        public CastResult Cast(FakeGame.Slime s, PowerKind kind, FV2 aim) => World.Cast(Command(s, kind, aim));

        public void Step(int ticks = 1)
        {
            for (int i = 0; i < ticks; i++) Game.StepGame(World);
        }

        /// <summary>Steps until no effect is left (or the safety limit), returning the number of ticks.</summary>
        public int RunOut(int limit = 2000)
        {
            int t = 0;
            while (World.Effects.Count > 0 && t < limit) { Game.StepGame(World); t++; }
            return t;
        }

        public List<FxEvent> Drain()
        {
            var list = new List<FxEvent>();
            while (World.Fx.TryPop(out var e)) list.Add(e);
            return list;
        }

        public static F Seconds(double s) => F.Milli((long)System.Math.Round(s * 1000));
    }
}
