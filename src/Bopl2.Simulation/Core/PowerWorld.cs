using System.Collections.Generic;

namespace Bopl2.Sim
{
    /// <summary>The rules of one power: its cooldown and what a fresh press does.</summary>
    public interface IPowerLogic
    {
        PowerKind Kind { get; }
        F Cooldown { get; }
        CastResult Cast(PowerWorld world, in CastCommand cmd);
    }

    /// <summary>
    /// Deterministic container of every Bopl² effect in the current round.
    ///
    /// Order of operations inside one game simulation tick:
    ///   1. the game steps its own objects; ability presses reach <see cref="Cast"/> from inside that step;
    ///   2. right after the game's tick, every live effect gets <see cref="Effect.EarlyStep"/> on the state the game
    ///      left, before any power moves anyone;
    ///   3. <see cref="Step"/> then advances every effect in creation order, reading and writing the game only
    ///      through <see cref="IGameView"/>;
    ///   4. every effect alive before step 3 gets <see cref="Effect.LateStep"/>, on the end-of-tick state;
    ///   5. effects created during step 3 join the list at the end of the tick (stable order).
    /// Nothing here depends on frame rate, wall-clock time, floating point, hash ordering or Unity, so every
    /// client of a lockstep match computes bit-identical results.
    /// </summary>
    public sealed class PowerWorld
    {
        public readonly IGameView View;
        public readonly FxQueue Fx = new FxQueue(512);

        private readonly List<Effect> effects = new List<Effect>(64);
        private readonly List<Effect> spawned = new List<Effect>(16);
        private readonly List<SlimeView> slimes = new List<SlimeView>(16);
        private readonly List<int> killedThisTick = new List<int>(8);
        private readonly List<int> writtenHandles = new List<int>(8);
        private readonly List<FV2> writtenVelocities = new List<FV2>(8);
        private readonly List<bool> writtenDetached = new List<bool>(8);
        private readonly IPowerLogic[] logics = new IPowerLogic[16];
        private int nextEffectId = 1;
        private long slimesTick = long.MinValue;
        private bool stepping;
        private bool staleSnapshot;

        public PowerWorld(IGameView view) { View = view; }

        /// <summary>Live effects in creation order. Read-only for the presentation layer.</summary>
        public IReadOnlyList<Effect> Effects => effects;

        /// <summary>Slime bodies as of the current tick (refreshed lazily once per tick). Simulation use only:
        /// presenters read live positions from the game instead.</summary>
        public List<SlimeView> Slimes { get { RefreshSlimes(); return slimes; } }

        public long Tick => View.Tick;

        /// <summary>
        /// Length of the current game simulation tick, read from the game for this very tick: a pure function of
        /// synchronized state, never a value remembered from an earlier tick or match (so a peer that just
        /// launched the game predicts exactly like one that has played for an hour).
        /// </summary>
        public F TickDt
        {
            get
            {
                F dt = View.TickDt;
                return dt > F.Zero ? dt : F.Ratio(1, 50);
            }
        }

        /// <summary>True while some effect suspends fate (a Soleil gaze): Fatum countdowns wait for it.</summary>
        public bool FateHeld { get; private set; }

        // ------------------------------------------------------------------ registration

        public void Register(IPowerLogic logic) { logics[(int)logic.Kind] = logic; }

        public IPowerLogic Logic(PowerKind kind)
        {
            int i = (int)kind;
            return i > 0 && i < logics.Length ? logics[i] : null;
        }

        public F CooldownOf(PowerKind kind)
        {
            var l = Logic(kind);
            return l != null ? l.Cooldown : F.FromInt(5);
        }

        // ------------------------------------------------------------------ casting

        public CastResult Cast(in CastCommand cmd)
        {
            var logic = Logic(cmd.Kind);
            if (logic == null) return CastResult.Cooldown;
            for (int i = effects.Count - 1; i >= 0; i--)
            {
                var e = effects[i];
                if (!e.Ended && e.CasterKey == cmd.CasterKey && e.Kind == cmd.Kind && e.AcceptsRecast)
                    return e.Recast(this, cmd);
            }
            return logic.Cast(this, cmd);
        }

        /// <summary>Adds an effect created by a cast (or by another effect). Its identity fields come from <paramref name="cmd"/>.</summary>
        public T Spawn<T>(T effect, in CastCommand cmd) where T : Effect
        {
            effect.Kind = cmd.Kind;
            effect.OwnerId = cmd.PlayerId;
            effect.OwnerTeam = cmd.Team;
            effect.CasterKey = cmd.CasterKey;
            effect.CasterSlime = cmd.SlimeHandle;
            effect.Slot = cmd.Slot;
            return Add(effect);
        }

        /// <summary>Adds an effect that inherits the identity of <paramref name="parent"/>.</summary>
        public T SpawnChild<T>(T effect, Effect parent) where T : Effect
        {
            effect.Kind = parent.Kind;
            effect.OwnerId = parent.OwnerId;
            effect.OwnerTeam = parent.OwnerTeam;
            effect.CasterKey = parent.CasterKey;
            effect.CasterSlime = parent.CasterSlime;
            effect.Slot = parent.Slot;
            return Add(effect);
        }

        private T Add<T>(T effect) where T : Effect
        {
            effect.Id = nextEffectId++;
            effect.BornTick = View.Tick;
            effect.Age = F.Zero;
            if (stepping) spawned.Add(effect); else effects.Add(effect);
            return effect;
        }

        // ------------------------------------------------------------------ stepping

        public void Step(F dt)
        {
            try { StepEffects(dt); }
            finally
            {
                // Writes are remembered for one tick: from the casts inside the game's tick to this late pass.
                writtenHandles.Clear();
                writtenVelocities.Clear();
                writtenDetached.Clear();
            }
        }

        private void StepEffects(F dt)
        {
            if (effects.Count == 0 && spawned.Count == 0) { FateHeld = false; return; }
            if (View.TimeStopped) return; // Bopl² effects freeze with the rest of the world.
            killedThisTick.Clear();
            // Always re-read: a cast earlier in this tick may have taken a snapshot while the game was still
            // stepping its slimes. The step itself must see the end-of-tick state, whoever cast what.
            InvalidateSlimes();
            RefreshSlimes();
            bool held = false;
            for (int i = 0; i < effects.Count; i++)
                if (!effects[i].Ended && effects[i].HoldsFate) { held = true; break; }
            FateHeld = held;
            stepping = true;
            try
            {
                for (int i = 0; i < effects.Count; i++)
                {
                    var e = effects[i];
                    if (!e.Ended) e.EarlyStep(this, dt);
                }
                if (staleSnapshot) { staleSnapshot = false; InvalidateSlimes(); }
                for (int i = 0; i < effects.Count; i++)
                {
                    var e = effects[i];
                    if (e.Ended) continue;
                    e.Age += dt;
                    e.Step(this, dt);
                    if (staleSnapshot) { staleSnapshot = false; InvalidateSlimes(); }
                }
                for (int i = 0; i < effects.Count; i++)
                {
                    var e = effects[i];
                    if (!e.Ended) e.LateStep(this);
                }
            }
            finally
            {
                stepping = false;
                staleSnapshot = false;
                Compact();
            }
        }

        private void Compact()
        {
            int w = 0;
            for (int i = 0; i < effects.Count; i++)
                if (!effects[i].Ended) effects[w++] = effects[i];
            effects.RemoveRange(w, effects.Count - w);
            for (int i = 0; i < spawned.Count; i++)
                if (!spawned[i].Ended) effects.Add(spawned[i]);
            spawned.Clear();
        }

        /// <summary>Ends every effect silently (round change, level load, restart).</summary>
        public void Reset()
        {
            for (int i = 0; i < effects.Count; i++) effects[i].End(this, EndReason.Reset);
            for (int i = 0; i < spawned.Count; i++) spawned[i].End(this, EndReason.Reset);
            effects.Clear();
            spawned.Clear();
            slimes.Clear();
            killedThisTick.Clear();
            writtenHandles.Clear();
            writtenVelocities.Clear();
            writtenDetached.Clear();
            slimesTick = long.MinValue;
            FateHeld = false;
            Fx.Clear();
        }

        // ------------------------------------------------------------------ helpers for effects

        /// <summary>
        /// True while the game is inside a simulation tick. Outside it (rendering, menus), the slime snapshot is
        /// never re-read: whatever the presentation layer looks at, the simulation sees exactly the same data on
        /// every client. The plugin closes the window after each tick; tests leave it open.
        /// </summary>
        public bool SimulationOpen { get; set; } = true;

        private void RefreshSlimes()
        {
            long t = View.Tick;
            if (t == slimesTick || !SimulationOpen) return;
            slimesTick = t;
            slimes.Clear();
            View.CollectSlimes(slimes);
        }

        /// <summary>Live effects of one kind cast by one ability instance (newest last).</summary>
        public Effect FindLive(PowerKind kind, int casterKey)
        {
            for (int i = spawned.Count - 1; i >= 0; i--)
                if (!spawned[i].Ended && spawned[i].Kind == kind && spawned[i].CasterKey == casterKey) return spawned[i];
            for (int i = effects.Count - 1; i >= 0; i--)
                if (!effects[i].Ended && effects[i].Kind == kind && effects[i].CasterKey == casterKey) return effects[i];
            return null;
        }

        /// <summary>True if any live effect of <paramref name="kind"/> exists (any caster).</summary>
        public bool AnyLive(PowerKind kind)
        {
            for (int i = 0; i < effects.Count; i++) if (!effects[i].Ended && effects[i].Kind == kind) return true;
            for (int i = 0; i < spawned.Count; i++) if (!spawned[i].Ended && spawned[i].Kind == kind) return true;
            return false;
        }

        /// <summary>Forces the slime snapshot to be re-read at the next access.</summary>
        public void InvalidateSlimes() { slimesTick = long.MinValue; }

        public bool FindSlime(int handle, out SlimeView slime)
        {
            var list = Slimes;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Handle == handle) { slime = list[i]; return true; }
            slime = default;
            return false;
        }

        /// <summary>Kills a slime body at most once per tick. Returns true if the game accepted the kill.</summary>
        public bool Kill(int handle, int killerId)
        {
            if (killedThisTick.Contains(handle)) return false;
            killedThisTick.Add(handle);
            return View.KillSlime(handle, killerId);
        }

        public bool WasKilledThisTick(int handle) => killedThisTick.Contains(handle);

        // ------------------------------------------------------------------ moving slimes
        // Every power moves slimes through these, never through View directly: the world remembers what was
        // written this tick, so later effects and late steps judge the body by the velocity a power gave it, not
        // by a snapshot taken before (and independently of how the game reports a freshly written velocity).

        /// <summary>Launches a slime (detaching it from the ground). A body in an ability form is left alone.</summary>
        public void SetSlimeVelocity(in SlimeView s, FV2 velocity)
        {
            if (s.InAbility) return;
            View.SetSlimeVelocity(s.Handle, velocity);
            RecordWrite(s.Handle, velocity, true);
        }

        /// <summary>Sets a grounded slime's speed along its ground (<paramref name="tangent"/> = direction of
        /// increasing arc length) without detaching it.</summary>
        public void SetGroundSpeed(in SlimeView s, F speedAlongArc, FV2 tangent)
        {
            if (s.InAbility || !s.Grounded) return;
            View.SetGroundSpeed(s.Handle, speedAlongArc);
            RecordWrite(s.Handle, tangent * speedAlongArc, false);
        }

        /// <summary>
        /// Remembers the write; the snapshot is re-read before the next effect steps (an effect's own loop over
        /// <see cref="Slimes"/> is never refilled under it), or right away for a write made by a cast.
        /// </summary>
        private void RecordWrite(int handle, FV2 velocity, bool detached)
        {
            int i = writtenHandles.IndexOf(handle);
            if (i >= 0) { writtenVelocities[i] = velocity; writtenDetached[i] |= detached; }
            else { writtenHandles.Add(handle); writtenVelocities.Add(velocity); writtenDetached.Add(detached); }
            if (stepping) staleSnapshot = true; else InvalidateSlimes();
        }

        /// <summary>The last velocity a power gave this slime during the current tick, if any, and whether a
        /// power launched it off its ground this tick.</summary>
        public bool WrittenVelocity(int handle, out FV2 velocity, out bool detached)
        {
            int i = writtenHandles.IndexOf(handle);
            velocity = i >= 0 ? writtenVelocities[i] : FV2.Zero;
            detached = i >= 0 && writtenDetached[i];
            return i >= 0;
        }

        public static bool AreEnemies(int teamA, int playerA, int teamB, int playerB)
        {
            return playerA != playerB && teamA != teamB;
        }

        public void Emit(PowerKind power, byte cue, int effectId, int playerId, FV2 a, FV2 b, F value)
        {
            Fx.Push(new FxEvent
            {
                Power = power, Cue = cue, EffectId = effectId, PlayerId = playerId,
                A = a, B = b, Value = value, Tick = View.Tick,
            });
        }

        public void Emit(Effect e, byte cue, FV2 a, FV2 b, F value) => Emit(e.Kind, cue, e.Id, e.OwnerId, a, b, value);
        public void Emit(Effect e, byte cue, FV2 a) => Emit(e.Kind, cue, e.Id, e.OwnerId, a, FV2.Zero, F.Zero);
    }
}
