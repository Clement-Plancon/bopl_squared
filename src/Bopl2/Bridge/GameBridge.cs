using System;
using System.Collections.Generic;
using System.Reflection;
using Bopl2.Sim;
using BoplFixedMath;
using HarmonyLib;
using UnityEngine;

namespace Bopl2.Bridge
{
    /// <summary>
    /// The only place where Bopl² reads or writes game objects. Every call here uses members that are proven
    /// by published, working plugins (see docs/TECHNICAL.md, "Game hooks"), and every call is defensive: a
    /// destroyed or missing object is skipped, never thrown on.
    ///
    /// Determinism: every list returned here is ordered by simulation-assigned data (player number, then
    /// <c>MonoUpdatable.HierarchyNumber</c>), never by Unity instance ids or dictionary order, so all
    /// clients of a lockstep match iterate in the same order.
    /// </summary>
    internal static class GameBridge
    {
        private static PhysicsParent[] hitBuffer = new PhysicsParent[96];
        private static Explosion explosionPrefab;
        private static bool explosionSearched;

        // ------------------------------------------------------------------ players & slimes

        public static Player PlayerById(int id)
        {
            try { var h = PlayerHandler.Get(); return h != null ? h.GetPlayer(id) : null; }
            catch { return null; }
        }

        public static bool IsActive(SlimeController s)
        {
            return s != null && !s.IsDestroyed && s.gameObject.activeInHierarchy && s.HasSpawned
                   && s.body != null && s.body.simulated;
        }

        /// <summary>
        /// A body inside a native ability form (Dash, Roll, Rock, Drill, Meteor...): the controller is switched off
        /// while an ability object moves in its place. Detected the way published plugins do it
        /// (<c>SlimeController.isInAbility</c>; the form is reached through <c>GetActivePlayerCollision</c> or the
        /// active ability object), and only while that form actually exists: a switched-off body with no live form
        /// (dead, waiting to be revived) is not part of the round.
        /// </summary>
        public static bool IsInAbilityForm(SlimeController s)
        {
            try
            {
                return s != null && !s.IsDestroyed && s.HasSpawned && s.isInAbility && !IsActive(s)
                       && TryForm(s, out _, out _);
            }
            catch { return false; }
        }

        /// <summary>Part of the round right now: active, or inside an ability form.</summary>
        public static bool IsPresent(SlimeController s) => IsActive(s) || IsInAbilityForm(s);

        /// <summary>
        /// Where the form of a body in an ability is, and how fast it moves: the form's own PlayerBody if it has
        /// one, else the transform of the active ability object. False if no live form exists.
        /// </summary>
        public static bool TryForm(SlimeController s, out Vec2 position, out Vec2 velocity)
        {
            return ResolveForm(s, out position, out velocity, out _);
        }

        /// <summary>
        /// The live form of a body in an ability, chosen by <see cref="FormRule"/>: its position, its velocity and
        /// the collision through which the game kills it all come from the same object. <paramref name="collision"/>
        /// is null when that object has none (the form is then reported invulnerable, never claimed killed).
        /// </summary>
        private static bool ResolveForm(SlimeController s, out Vec2 position, out Vec2 velocity, out PlayerCollision collision)
        {
            position = Vec2.zero;
            velocity = Vec2.zero;
            collision = null;
            try
            {
                var pc = s.GetActivePlayerCollision();
                bool live = pc != null && !pc.IsDestroyed && pc.gameObject.activeInHierarchy && pc.body != null;
                bool own = live && pc.body == s.body;
                FixTransform ft = null;
                PlayerCollision formCollision = null;
                if (!live || own) FindAbilityForm(s, out ft, out formCollision);
                var verdict = FormRule.Decide(live, own, ft != null, formCollision != null);
                switch (verdict.Source)
                {
                    case FormSource.ActiveCollision:
                        position = pc.body.position;
                        velocity = pc.body.Velocity;
                        collision = pc;
                        return true;
                    case FormSource.AbilityObject:
                        position = ft.position;
                        collision = verdict.Killable ? formCollision : null;
                        return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>The first active ability object of a body (with an IAbilityComponent and a FixTransform), and
        /// the collision it carries (its <c>Ability.playerCol</c>, else its own PlayerCollision component).</summary>
        private static void FindAbilityForm(SlimeController s, out FixTransform ft, out PlayerCollision collision)
        {
            ft = null;
            collision = null;
            var list = s.abilities;
            for (int i = 0; list != null && i < list.Count; i++)
            {
                var a = list[i];
                if (a == null || a.IsDestroyed || !a.gameObject.activeInHierarchy) continue;
                if (a.GetComponent<IAbilityComponent>() == null) continue;
                var t = a.GetComponent<FixTransform>();
                if (t == null) continue;
                ft = t;
                PlayerCollision c = a is Ability ab ? ab.playerCol : null;
                if (c == null || c.IsDestroyed) c = a.GetComponent<PlayerCollision>();
                if (c != null && !c.IsDestroyed) collision = c;
                return;
            }
        }

        /// <summary>
        /// The collision through which the game kills this body right now, the one whose protection counts: the
        /// active collision while the body is active, the form's (see <see cref="ResolveForm"/>) inside an ability.
        /// Null if no kill can reach the body.
        /// </summary>
        public static PlayerCollision KillCollision(SlimeController s)
        {
            if (s == null || s.IsDestroyed) return null;
            try
            {
                if (IsActive(s))
                {
                    var pc = s.GetActivePlayerCollision();
                    return pc != null && !pc.IsDestroyed ? pc : null;
                }
                return ResolveForm(s, out _, out _, out var c) ? c : null;
            }
            catch { return null; }
        }

        /// <summary>Position of a present body for drawing: the form's while in an ability.</summary>
        public static Vec2 PresentPosition(SlimeController s)
        {
            if (IsActive(s)) return s.body.position;
            return TryForm(s, out var p, out _) ? p : s.body.position;
        }

        public static FV2 SlimeVelocity(SlimeController s)
        {
            try
            {
                if (s.playerPhysics != null && s.playerPhysics.IsGrounded())
                {
                    var g = s.playerPhysics.getAttachedGround();
                    if (g != null && !g.IsDestroyed)
                        return (g.forwardsDirection(s.body) * s.playerPhysics.groundedSpeed + s.body.externalVelocity).ToFV2();
                }
                return s.body.Velocity.ToFV2();
            }
            catch { return FV2.Zero; }
        }

        public static F SlimeRadius(SlimeController s)
        {
            try { return s.playerPhysics.radius.ToF(); } catch { return F.Milli(760); }
        }

        public static bool IsGrounded(SlimeController s)
        {
            try { return s.playerPhysics != null && s.playerPhysics.IsGrounded(); } catch { return false; }
        }

        /// <summary>Kills one slime body. Returns true if the game accepted the kill.</summary>
        public static bool Kill(SlimeController s, int killerId, int causeOfDeath)
        {
            var pc = KillCollision(s);
            if (pc == null) return false;
            try
            {
                return pc.killPlayer(killerId, true, false, (CauseOfDeath)causeOfDeath);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² kill failed: " + e.Message); return false; }
        }

        /// <summary>Sets a slime's velocity, detaching it from the ground so the change is not overwritten.</summary>
        public static void Launch(SlimeController s, FV2 selfVelocity, FV2 externalVelocity)
        {
            if (!IsActive(s)) return;
            try
            {
                if (s.playerPhysics.IsGrounded()) s.playerPhysics.UnGround(true, false);
                s.body.selfImposedVelocity = selfVelocity.ToVec2();
                s.body.externalVelocity = externalVelocity.ToVec2();
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² launch failed: " + e.Message); }
        }

        public static void Teleport(SlimeController s, FV2 position, FV2 velocity)
        {
            if (!IsActive(s)) return;
            try
            {
                if (s.playerPhysics.IsGrounded()) s.playerPhysics.UnGround(true, false);
                s.body.position = position.ToVec2();
                s.body.selfImposedVelocity = velocity.ToVec2();
                s.body.externalVelocity = Vec2.zero;
                s.transform.position = (Vector3)position.ToVec2();
                var col = s.GetComponent<IPhysicsCollider>();
                if (col != null) col.UpdatePhysicsPositions();
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² teleport failed: " + e.Message); }
        }

        // ------------------------------------------------------------------ physics objects

        private static LayerMask objectMask;
        private static bool maskReady;

        private static LayerMask ObjectMask()
        {
            if (!maskReady)
            {
                objectMask = LayerMask.GetMask("item", "Projectile", "LethalTerrain");
                maskReady = true;
            }
            return objectMask;
        }

        /// <summary>
        /// Free physics objects (arrows, grenades, mines, missiles, rocks, black holes, ...) whose collider
        /// overlaps the circle. Platforms, slimes and platform-attached objects are excluded. Deterministic
        /// order (hierarchy number).
        /// </summary>
        public static void BodiesNear(FV2 center, F radius, List<BoplBody> into)
        {
            into.Clear();
            DetPhysics dp;
            try { dp = DetPhysics.Get(); } catch { return; }
            if (dp == null) return;
            int n;
            try { n = dp.CircleCastAll(center.ToVec2(), radius.ToFix(), ObjectMask(), ref hitBuffer); }
            catch { return; }
            for (int i = 0; i < n && i < hitBuffer.Length; i++)
            {
                var ft = hitBuffer[i].fixTrans;
                if (ft == null || ft.IsDestroyed) continue;
                if (ft.GetComponent<SlimeController>() != null) continue;
                if (ft.GetComponent<StickyRoundedRectangle>() != null) continue;
                if (ft.GetComponent<IPlatformAttachable>() != null) continue;
                var b = ft.GetComponent<BoplBody>();
                if (b == null || b.IsDestroyed || into.Contains(b)) continue;
                into.Add(b);
            }
            into.Sort((a, b) => a.HierarchyNumber.CompareTo(b.HierarchyNumber));
        }

        /// <summary>
        /// Fills a simulation snapshot of a present slime body (see <see cref="IsPresent"/>). Returns false if the
        /// body is not usable. A body in an ability form is described by its form, never grounded.
        /// </summary>
        public static bool Describe(SlimeController s, ref SlimeView v)
        {
            try
            {
                v.Handle = s.HierarchyNumber;
                v.PlayerId = s.GetPlayerId();
                var p = PlayerById(v.PlayerId);
                v.Team = p != null ? p.Team : v.PlayerId;
                v.Scale = p != null ? p.Scale.ToF() : F.One;
                v.Radius = SlimeRadius(s);
                v.Grounded = false;
                v.GroundHandle = -1;
                v.GroundNormal = FV2.Up;
                v.InAbility = !IsActive(s);
                if (v.InAbility)
                {
                    if (!TryForm(s, out var fp, out var fv)) return false;
                    v.Position = fp.ToFV2();
                    v.Velocity = fv.ToFV2();
                }
                else
                {
                    v.Position = s.body.position.ToFV2();
                    v.Velocity = SlimeVelocity(s);
                }
                if (!v.InAbility && s.playerPhysics != null && s.playerPhysics.IsGrounded())
                {
                    var g = s.playerPhysics.getAttachedGround();
                    if (g != null && !g.IsDestroyed)
                    {
                        v.Grounded = true;
                        v.GroundHandle = g.HierarchyNumber;
                        v.GroundNormal = g.currentNormal(s.body).ToFV2().NormalizedOr(FV2.Up);
                        // The game measures the outline as a fraction of the loop; the simulation in arc length.
                        F perimeter = g.Circumference().ToF();
                        v.GroundParam = SurfaceCoord.ToArc(g.LocalPlayerPosFromPos(s.body.position, Fix.Zero).ToF(), perimeter);
                        // groundedSpeed is signed along forwardsDirection(); express it along increasing arc length.
                        var fwd = g.forwardsDirection(s.body).ToFV2();
                        var tangent = SurfaceTangent(g, v.GroundParam, perimeter);
                        F speed = s.playerPhysics.groundedSpeed.ToF();
                        v.GroundSpeed = FV2.Dot(fwd, tangent) >= F.Zero ? speed : -speed;
                    }
                }
                // Protected, or out of reach of any kill: either way no power may claim (or retry) a kill on it.
                var pc = KillCollision(s);
                v.Invulnerable = FormRule.ReportInvulnerable(pc != null, pc != null && pc.IsInvulnerable);
                ReadGravity(s, ref v);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// The slime's own gravity, exactly as PlayerPhysics.AddGravityFactor applies it each tick (the formula is
        /// reproduced by the OmniGravity and AntigravityMod plugins): <c>a = gravity_accel * gravity_modifier</c>,
        /// halved on space levels, then a drag of <c>a / gravity_maxFallSpeed</c> on the vertical speed.
        /// </summary>
        private static void ReadGravity(SlimeController s, ref SlimeView v)
        {
            v.GravityPerTick = F.Milli(1600);
            v.MaxFallSpeed = F.FromInt(27);
            v.MaxAirSpeed = F.FromInt(19);
            v.JumpSpeed = F.FromInt(30);
            try
            {
                var pp = s.playerPhysics;
                if (pp == null) return;
                if (pp.maxSpeed > Fix.Zero) v.MaxAirSpeed = pp.maxSpeed.ToF();
                if (pp.jumpStrength > Fix.Zero) v.JumpSpeed = pp.jumpStrength.ToF();
                F g = (pp.gravity_accel * pp.gravity_modifier).ToF();
                if (Constants.isSpaceLevel) g = g / 2;
                v.GravityPerTick = g;
                F maxFall = pp.gravity_maxFallSpeed.ToF();
                if (maxFall > F.Zero) v.MaxFallSpeed = maxFall;
            }
            catch { }
        }

        /// <summary>
        /// Sets a grounded body's speed along its ground (signed along increasing arc length, the convention of
        /// <see cref="Describe"/>) without detaching it, and clears its external push.
        /// </summary>
        public static void SetGroundSpeed(SlimeController s, F speedAlongArc)
        {
            if (!IsActive(s)) return;
            try
            {
                var pp = s.playerPhysics;
                if (pp == null || !pp.IsGrounded()) return;
                var g = pp.getAttachedGround();
                if (g == null || g.IsDestroyed) return;
                F perimeter = g.Circumference().ToF();
                F arc = SurfaceArc(g, s.body.position.ToFV2(), perimeter);
                var fwd = g.forwardsDirection(s.body).ToFV2();
                var tangent = SurfaceTangent(g, arc, perimeter);
                F along = FV2.Dot(fwd, tangent) >= F.Zero ? speedAlongArc : -speedAlongArc;
                pp.groundedSpeed = along.ToFix();
                s.body.externalVelocity = Vec2.zero;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² ground speed failed: " + e.Message); }
        }

        /// <summary>Unit tangent of a platform outline at an arc length, pointing towards increasing arc length.</summary>
        public static FV2 SurfaceTangent(StickyRoundedRectangle g, F param, F perimeter)
        {
            F eps = F.Milli(50);
            var a = SurfacePoint(g, param - eps, perimeter);
            var b = SurfacePoint(g, param + eps, perimeter);
            return (b - a).NormalizedOr(FV2.Right);
        }

        /// <summary>The point of a platform outline at an arc length (wrapped around the loop).</summary>
        public static FV2 SurfacePoint(StickyRoundedRectangle g, F arc, F perimeter)
        {
            return g.PositionFromLocalPlayerPos(SurfaceCoord.ToFraction(arc, perimeter).ToFix(), Fix.Zero).ToFV2();
        }

        /// <summary>The arc length of the outline point nearest to a world position.</summary>
        public static F SurfaceArc(StickyRoundedRectangle g, FV2 worldPos, F perimeter)
        {
            return SurfaceCoord.ToArc(g.LocalPlayerPosFromPos(worldPos.ToVec2(), Fix.Zero).ToF(), perimeter);
        }

        // ------------------------------------------------------------------ platforms

        private static readonly Dictionary<int, StickyRoundedRectangle> platformCache = new Dictionary<int, StickyRoundedRectangle>();

        /// <summary>
        /// A live platform by its hierarchy number. The cache only speeds up lookups: a miss always rescans, so
        /// the answer never depends on who asked before (simulation or presentation) — a requirement for
        /// lockstep determinism.
        /// </summary>
        public static StickyRoundedRectangle PlatformByHandle(int handle)
        {
            if (platformCache.TryGetValue(handle, out var cached) && cached != null && !cached.IsDestroyed) return cached;
            platformCache.Clear();
            try
            {
                var ups = Updater.updatables;
                for (int i = 0; ups != null && i < ups.Count; i++)
                    if (ups[i] is StickyRoundedRectangle srr && !srr.IsDestroyed) platformCache[srr.HierarchyNumber] = srr;
            }
            catch { }
            return platformCache.TryGetValue(handle, out cached) ? cached : null;
        }

        public static void ClearCaches()
        {
            platformCache.Clear();
        }

        /// <summary>Fills a simulation snapshot of a free physics object.</summary>
        public static bool Describe(BoplBody b, ref ObjectView v)
        {
            try
            {
                v.Handle = b.HierarchyNumber;
                v.Position = b.position.ToFV2();
                v.Velocity = b.velocity.ToFV2();
                v.GravityScale = b.gravityScale.ToF();
                var scale = b.Scale.ToF();
                v.Radius = F.Max(F.Milli(250), scale / 2);
                int layer = b.gameObject.layer;
                if (layer == ProjectileLayer()) v.Class = ObjectClass.Projectile;
                else if (layer == LethalLayer()) v.Class = ObjectClass.Hazard;
                else v.Class = ObjectClass.Item;
                return true;
            }
            catch { return false; }
        }

        private static int projectileLayer = -2, lethalLayer = -2;
        private static int ProjectileLayer() { if (projectileLayer == -2) projectileLayer = LayerMask.NameToLayer("Projectile"); return projectileLayer; }
        private static int LethalLayer() { if (lethalLayer == -2) lethalLayer = LayerMask.NameToLayer("LethalTerrain"); return lethalLayer; }

        public static void SetBodyVelocity(BoplBody b, FV2 velocity)
        {
            if (b == null || b.IsDestroyed) return;
            try { b.velocity = velocity.ToVec2(); } catch { }
        }

        /// <summary>
        /// Restarts the cooldown of one ability slot. The game counts a slot's timer up towards the ability's
        /// cooldown; zero means "just cast" (same convention as the published cooldown-editing mods).
        /// </summary>
        public static void RestartCooldown(SlimeController s, int slot)
        {
            try
            {
                var timers = s.abilityCooldownTimers;
                if (timers != null && slot >= 0 && slot < timers.Length) timers[slot] = Fix.Zero;
            }
            catch { }
        }

        /// <summary>Sets the time left on a slot's cooldown (timer = cooldown - remaining, clamped).</summary>
        public static void SetCooldownRemaining(SlimeController s, int slot, F remaining)
        {
            try
            {
                var timers = s.abilityCooldownTimers;
                if (timers == null || slot < 0 || slot >= timers.Length || s.abilities == null || slot >= s.abilities.Count) return;
                var ab = s.abilities[slot];
                if (ab == null) return;
                F cd = ab.GetCooldown().ToF();
                timers[slot] = F.Clamp(cd - remaining, F.Zero, cd).ToFix();
            }
            catch { }
        }

        public static void SetBodyPosition(BoplBody b, FV2 pos)
        {
            if (b == null || b.IsDestroyed) return;
            try
            {
                b.position = pos.ToVec2();
                var col = b.GetComponent<IPhysicsCollider>();
                if (col != null) col.UpdatePhysicsPositions();
            }
            catch { }
        }

        // ------------------------------------------------------------------ world queries

        public static F WaterHeight()
        {
            try { return SceneBounds.WaterHeight.ToF(); } catch { return F.FromInt(-30); }
        }

        public static bool TimeStopped()
        {
            try { return GameTime.IsTimeStopped(); } catch { return false; }
        }

        public static long Tick()
        {
            try { return Updater.SimulationTicks; } catch { return 0; }
        }

        /// <summary>The tick length the game passed to the simulation tick now running (captured on entry).</summary>
        public static F CurrentTickDt;

        public static F TickDt()
        {
            if (CurrentTickDt > F.Zero) return CurrentTickDt;
            try { return Updater.standardFixedDeltaTime.ToF(); } catch { return F.Zero; }
        }

        /// <summary>Closest platform hit along a ray (Platform, Spike, ice, ... any rounded rectangle).</summary>
        public static bool RaycastPlatform(FV2 origin, FV2 dir, F distance, out FV2 point, out FV2 normal)
            => RaycastPlatform(origin, dir, distance, out point, out normal, out _);

        public static bool RaycastPlatform(FV2 origin, FV2 dir, F distance, out FV2 point, out FV2 normal, out int handle)
        {
            point = FV2.Zero; normal = FV2.Up; handle = -1;
            try
            {
                var dp = DetPhysics.Get();
                if (dp == null) return false;
                var hit = dp.RaycastToClosestRoundedRect(origin.ToVec2(), dir.ToVec2(), distance.ToFix());
                if (!(bool)hit || hit.pp.fixTrans == null) return false;
                var srr = hit.pp.fixTrans.GetComponent<StickyRoundedRectangle>();
                if (srr == null) return false;
                point = hit.nearPos.ToFV2();
                normal = srr.currentNormal(hit.nearPos).ToFV2().NormalizedOr(-dir);
                handle = srr.HierarchyNumber;
                return true;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------ native prefabs

        /// <summary>The Grenade's explosion prefab, found through the ability list (no hard-coded asset path).</summary>
        public static Explosion ExplosionPrefab()
        {
            if (explosionPrefab != null || explosionSearched) return explosionPrefab;
            explosionSearched = true;
            try
            {
                var list = Registry.PowerRegistry.MasterList();
                if (list == null) { explosionSearched = false; return null; }
                foreach (var ns in list.sprites)
                {
                    if (ns.associatedGameObject == null) continue;
                    foreach (var ti in ns.associatedGameObject.GetComponentsInChildren<ThrowItem2>(true))
                    {
                        if (ti.ItemPrefab == null) continue;
                        var ge = ti.ItemPrefab.GetComponent<GrenadeExplode>();
                        if (ge != null && ge.explosion != null) { explosionPrefab = ge.explosion; return explosionPrefab; }
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl²: explosion prefab lookup failed: " + e.Message); }
            return explosionPrefab;
        }

        public static void SpawnExplosion(FV2 pos, int ownerId, F scale)
        {
            var prefab = ExplosionPrefab();
            if (prefab == null) return;
            try
            {
                var e = FixTransform.InstantiateFixed(prefab, pos.ToVec2());
                var col = e.GetComponent<IPhysicsCollider>();
                if (col != null) col.Scale = scale.ToFix();
                e.PlayerOwnerId = ownerId;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Bopl² explosion failed: " + ex.Message); }
        }

        // ------------------------------------------------------------------ presentation helpers (not sim)

        public static void Shake(float trauma)
        {
            if (!Bopl2Config.ScreenShake.Value) return;
            try
            {
                if (Settings.Get() != null && !Settings.Get().AllowScreenShake) return;
                var cam = GameObject.FindGameObjectWithTag("ShakableCamera");
                var sc = cam != null ? cam.GetComponent<ShakableCamera>() : null;
                if (sc != null) sc.AddTrauma(trauma);
            }
            catch { }
        }

        public static Color PlayerColor(int playerId)
        {
            try
            {
                var p = PlayerById(playerId);
                if (p != null && p.Color != null)
                {
                    if (p.Color.HasProperty("_ShadowColor")) return p.Color.GetColor("_ShadowColor");
                    if (p.Color.HasProperty("_Color")) return p.Color.GetColor("_Color");
                }
            }
            catch { }
            return new Color(1f, 0.92f, 0.4f);
        }
    }

}
