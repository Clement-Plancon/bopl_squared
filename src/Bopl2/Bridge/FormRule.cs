namespace Bopl2.Bridge
{
    /// <summary>The game object that stands for a body inside a native ability form.</summary>
    internal enum FormSource : byte
    {
        /// <summary>No live form: the body is not part of the round right now.</summary>
        None = 0,
        /// <summary>The body's active collision (<c>GetActivePlayerCollision</c>), a live body of its own.</summary>
        ActiveCollision = 1,
        /// <summary>The active ability object (an <c>IAbilityComponent</c> with a <c>FixTransform</c>).</summary>
        AbilityObject = 2,
    }

    /// <summary>What the bridge reports and does for a body in an ability form.</summary>
    internal readonly struct FormVerdict
    {
        public readonly FormSource Source;
        /// <summary>True if the object the form was found in carries a collision the game kills through.</summary>
        public readonly bool Killable;

        public FormVerdict(FormSource source, bool killable)
        {
            Source = source;
            Killable = killable;
        }

        public bool Present => Source != FormSource.None;
    }

    /// <summary>
    /// The rule that picks the object standing for a body in a native ability form. Its position, its velocity,
    /// the collision the game kills it through and the protection that counts all come from that one object, so
    /// the simulation is never told a form can be killed when no kill can reach it (a power would then claim a
    /// kill the game refuses, or retry it every tick).
    ///
    /// Pure and free of Unity, so the unit tests check it without the game; <see cref="GameBridge"/> feeds it what
    /// it finds on the game objects.
    /// </summary>
    internal static class FormRule
    {
        /// <param name="collisionLive"><c>GetActivePlayerCollision()</c> exists, is not destroyed, is active and has a body.</param>
        /// <param name="collisionIsOwnBody">That collision's body is the switched-off controller's own body.</param>
        /// <param name="abilityFound">An active ability object with an <c>IAbilityComponent</c> and a <c>FixTransform</c> exists.</param>
        /// <param name="abilityHasCollision">That ability object carries a live <c>PlayerCollision</c>.</param>
        public static FormVerdict Decide(bool collisionLive, bool collisionIsOwnBody, bool abilityFound, bool abilityHasCollision)
        {
            if (collisionLive && !collisionIsOwnBody) return new FormVerdict(FormSource.ActiveCollision, true);
            if (abilityFound) return new FormVerdict(FormSource.AbilityObject, abilityHasCollision);
            return new FormVerdict(FormSource.None, false);
        }

        /// <summary>
        /// The protection reported to the simulation: a body no kill can reach is reported invulnerable, exactly
        /// like a protected one, so no power claims or retries a kill on it.
        /// </summary>
        public static bool ReportInvulnerable(bool killable, bool collisionInvulnerable) => !killable || collisionInvulnerable;
    }
}
