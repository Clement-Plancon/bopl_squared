using System.Collections.Generic;

namespace Bopl2.Sim
{
    /// <summary>Snapshot of one slime body (a player or one of its clones) at the start of a simulation tick.</summary>
    public struct SlimeView
    {
        /// <summary>Deterministic handle: the game's own update-order number of the slime. Never a Unity instance id.</summary>
        public int Handle;
        public int PlayerId;
        public int Team;
        public FV2 Position;
        public FV2 Velocity;
        public F Radius;
        public F Scale;
        public bool Grounded;
        /// <summary>Handle of the platform the slime stands on, or -1.</summary>
        public int GroundHandle;
        /// <summary>Unit normal of the ground under the slime (up when airborne).</summary>
        public FV2 GroundNormal;
        /// <summary>Arc length, along the ground platform's outline, of the point under the slime (when grounded).</summary>
        public F GroundParam;
        /// <summary>Ground speed along the outline (signed, same direction as increasing <see cref="GroundParam"/>).</summary>
        public F GroundSpeed;
        /// <summary>True while the game itself protects this body (spawn protection, ability states, ...).</summary>
        public bool Invulnerable;
        /// <summary>Downward speed the game adds to this slime every simulation tick while airborne
        /// (PlayerPhysics gravity_accel x gravity_modifier, halved on space levels).</summary>
        public F GravityPerTick;
        /// <summary>The slime's own terminal fall speed parameter (PlayerPhysics gravity_maxFallSpeed).</summary>
        public F MaxFallSpeed;
        /// <summary>The slime's own top running and air speed (PlayerPhysics maxSpeed).</summary>
        public F MaxAirSpeed;
        /// <summary>The slime's own jump speed, along the normal of the surface it jumps from (PlayerPhysics jumpStrength).</summary>
        public F JumpSpeed;
        /// <summary>
        /// True while the body is inside a native ability form (Dash, Roll, Rock, Drill, Meteor...). Position and
        /// velocity are then the form's; the game, not Bopl², moves it: velocity writes are ignored, but it can be
        /// killed and its cooldowns still apply. Never grounded.
        /// </summary>
        public bool InAbility;
    }

    /// <summary>Broad class of a free physics object, used by powers to decide how to treat it.</summary>
    public enum ObjectClass : byte
    {
        Unknown = 0,
        /// <summary>Arrows, grenades, missiles, mines in flight, thrown rocks: things that hurt on contact or detonate.</summary>
        Projectile = 1,
        /// <summary>Inert or utility objects (pickups, smoke, ...).</summary>
        Item = 2,
        /// <summary>Lethal terrain pieces that move freely (spikes, saws, black holes...).</summary>
        Hazard = 3,
    }

    /// <summary>Snapshot of one free physics object (never a platform, never a slime).</summary>
    public struct ObjectView
    {
        public int Handle;
        public FV2 Position;
        public FV2 Velocity;
        public F Radius;
        public ObjectClass Class;
        /// <summary>Gravity multiplier as the game applies it (0 for objects that float).</summary>
        public F GravityScale;
    }

    public struct RayHit
    {
        public FV2 Point;
        public FV2 Normal;
        public F Distance;
        public int PlatformHandle;
    }

    /// <summary>
    /// Everything the simulation core may know about, or do to, the game. Implemented by the game bridge in the
    /// plugin and by a fake world in the unit tests.
    ///
    /// Contract for implementers: every read is a deterministic function of the game's simulation state, every
    /// collection is filled in a deterministic order, and every write takes effect in the game's simulation (not
    /// only on screen). Writes to things that no longer exist are ignored.
    /// </summary>
    public interface IGameView
    {
        long Tick { get; }
        /// <summary>Length of the current simulation tick, as the game passes it to its own step (synchronized).</summary>
        F TickDt { get; }
        bool TimeStopped { get; }
        /// <summary>World height of the deadly water surface.</summary>
        F WaterHeight { get; }

        /// <summary>All live slime bodies, players and clones, in deterministic order.</summary>
        void CollectSlimes(List<SlimeView> into);

        /// <summary>Free physics objects whose collider overlaps the circle, in deterministic order.</summary>
        void CollectObjects(FV2 center, F radius, List<ObjectView> into);

        /// <summary>Kills one slime body, crediting <paramref name="killerId"/>. Returns true if the game accepted it.</summary>
        bool KillSlime(int handle, int killerId);

        /// <summary>Replaces a slime's velocity (detaching it from the ground). Ignored for a body in an ability form.</summary>
        void SetSlimeVelocity(int handle, FV2 velocity);

        /// <summary>Moves a slime body, detaching it from the ground, and sets its velocity. Ignored for a body in an ability form.</summary>
        void TeleportSlime(int handle, FV2 position, FV2 velocity);

        /// <summary>
        /// Sets a grounded slime's speed along its ground (signed like <see cref="SlimeView.GroundSpeed"/>) without
        /// detaching it, and clears any external push. Ignored for a body that is airborne or in an ability form.
        /// </summary>
        void SetGroundSpeed(int handle, F speedAlongArc);

        void SetObjectVelocity(int handle, FV2 velocity);
        void SetObjectPosition(int handle, FV2 position);

        /// <summary>Closest platform hit along a ray.</summary>
        bool RaycastPlatform(FV2 origin, FV2 direction, F distance, out RayHit hit);

        // ---- platform surfaces -------------------------------------------------------------------
        // A platform's outline (rounded rectangle) is parameterised by arc length in [0, perimeter), in the
        // platform's own frame, so a position expressed as (platform, arc length) follows the platform when it
        // springs back, rotates or is pushed.

        /// <summary>Outline length of a platform, or false if the platform no longer exists.</summary>
        bool SurfacePerimeter(int platform, out F perimeter);

        /// <summary>Arc length of the outline point closest to <paramref name="worldPos"/>.</summary>
        F SurfaceParam(int platform, FV2 worldPos);

        /// <summary>World point at arc length <paramref name="param"/>, lifted <paramref name="lift"/> along the outward normal.</summary>
        FV2 SurfacePoint(int platform, F param, F lift);

        /// <summary>Outward unit normal of the outline near <paramref name="worldPos"/>.</summary>
        FV2 SurfaceNormal(int platform, FV2 worldPos);

        /// <summary>Spawns the game's own explosion (Grenade's), owned by <paramref name="ownerId"/>.</summary>
        void SpawnExplosion(FV2 position, int ownerId, F scale);

        /// <summary>Restarts the full cooldown of an ability slot of a slime body (used by two-press powers). Reaches
        /// any body that still exists, including one hidden in an ability form or waiting to be revived.</summary>
        void StartCooldown(int slimeHandle, int slot);

        /// <summary>Sets how many seconds remain before an ability slot is ready again (fizzle refunds). Reaches any
        /// body that still exists, like <see cref="StartCooldown"/>.</summary>
        void SetCooldownRemaining(int slimeHandle, int slot, F remaining);
    }
}
