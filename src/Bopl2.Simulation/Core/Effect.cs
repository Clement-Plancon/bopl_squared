namespace Bopl2.Sim
{
    /// <summary>Receives the exact gameplay shapes of an effect (local developer overlay and tests).</summary>
    public interface IDebugSink
    {
        void Circle(FV2 center, F radius);
        void Line(FV2 a, FV2 b);
    }

    public enum EndReason : byte
    {
        /// <summary>Its lifetime ran out.</summary>
        Expired = 0,
        /// <summary>It did what it was made for (detonated, released, ...).</summary>
        Resolved = 1,
        /// <summary>Something in the world cancelled it (its anchor vanished, its owner died, ...).</summary>
        Cancelled = 2,
        /// <summary>Round change, level load or restart: removed silently.</summary>
        Reset = 3,
    }

    /// <summary>
    /// A live, simulated thing created by a power (a field, a marker, a wave...). Effects hold all of Bopl²'s
    /// gameplay state; they are stepped in creation order inside the game's simulation tick and never read
    /// Unity, wall-clock time or floating point.
    ///
    /// The presentation layer may read the public state of effects every frame to draw them, but never writes it.
    /// </summary>
    public abstract class Effect
    {
        public int Id { get; internal set; }
        public PowerKind Kind { get; internal set; }
        public int OwnerId { get; internal set; }
        public int OwnerTeam { get; internal set; }
        public int CasterKey { get; internal set; }
        public int CasterSlime { get; internal set; }
        public int Slot { get; internal set; }
        public long BornTick { get; internal set; }

        /// <summary>Simulated seconds since creation (does not advance during time stop).</summary>
        public F Age { get; internal set; }
        public bool Ended { get; private set; }
        public EndReason EndedBy { get; private set; }

        /// <summary>True while this effect suspends Fatum countdowns (see <see cref="PowerWorld.FateHeld"/>).</summary>
        public virtual bool HoldsFate => false;

        /// <summary>True if a new press of the same ability slot must be routed to this effect.</summary>
        public virtual bool AcceptsRecast => false;

        /// <summary>
        /// Called once per tick before any effect steps (effects created during this tick's step excepted), on the
        /// slime snapshot exactly as the game's own tick left it: the place to judge what the game's physics did
        /// (a landing), so the verdict does not depend on whether another power, stepping earlier, already moved
        /// the body this tick. <see cref="Age"/> is not yet advanced: it becomes <c>Age + dt</c> for the step.
        /// </summary>
        public virtual void EarlyStep(PowerWorld world, F dt) { }

        /// <summary>Called once per simulation tick while not ended.</summary>
        public abstract void Step(PowerWorld world, F dt);

        /// <summary>
        /// Called once per tick after every effect has stepped (effects created during this tick excepted), with
        /// the slime snapshot re-read if any power moved a slime: the place to record end-of-tick state, so a
        /// rule never depends on which effect happened to step first.
        /// </summary>
        public virtual void LateStep(PowerWorld world) { }

        /// <summary>Second press of the same ability while this effect is alive (see <see cref="AcceptsRecast"/>).</summary>
        public virtual CastResult Recast(PowerWorld world, in CastCommand cmd) => CastResult.Cooldown;

        /// <summary>Describes the gameplay shapes (hit areas, fields) for the developer overlay.</summary>
        public virtual void DebugShapes(IDebugSink sink) { }

        /// <summary>Called exactly once when the effect ends, whatever the reason.</summary>
        protected virtual void OnEnd(PowerWorld world, EndReason reason) { }

        public void End(PowerWorld world, EndReason reason)
        {
            if (Ended) return;
            Ended = true;
            EndedBy = reason;
            OnEnd(world, reason);
        }
    }
}
