namespace Bopl2.Sim
{
    /// <summary>
    /// One press of a Bopl² ability, captured by the game bridge inside the game's simulation tick. Everything in
    /// it is simulation state (fixed-point, ids, handles), so every client of a lockstep match builds the same
    /// command.
    /// </summary>
    public struct CastCommand
    {
        public PowerKind Kind;
        /// <summary>Identity of the ability instance (one per slime and slot). Used only for lookups, never for
        /// ordering or randomness, so its numeric value may differ between clients.</summary>
        public int CasterKey;
        public int PlayerId;
        public int Team;
        /// <summary>Ability slot (0..2) that was pressed.</summary>
        public int Slot;
        /// <summary>Handle of the casting slime body (see <see cref="SlimeView.Handle"/>).</summary>
        public int SlimeHandle;
        public FV2 Position;
        /// <summary>Unit aim direction (falls back to facing direction).</summary>
        public FV2 Aim;
        public F Scale;
        public bool Grounded;
    }

    public enum CastResult : byte
    {
        /// <summary>The cast happened; the game starts the ability's normal cooldown.</summary>
        Cooldown = 0,
        /// <summary>The cast happened but the cooldown must not start yet (first press of a two-press power).
        /// The power is then responsible for calling <see cref="IGameView.StartCooldown"/> later.</summary>
        NoCooldown = 1,
    }
}
