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
        private static readonly List<SlimeController> slimes = new List<SlimeController>();
        private static readonly List<SlimeController> scratch = new List<SlimeController>();
        private static PhysicsParent[] hitBuffer = new PhysicsParent[96];
        private static Explosion explosionPrefab;
        private static bool explosionSearched;

        // ------------------------------------------------------------------ players & slimes

        public static Player PlayerById(int id)
        {
            try { var h = PlayerHandler.Get(); return h != null ? h.GetPlayer(id) : null; }
            catch { return null; }
        }

        public static void RegisterSlime(SlimeController s)
        {
            if (s != null && !slimes.Contains(s)) slimes.Add(s);
        }

        /// <summary>All live slime bodies (players and their clones) in deterministic order.</summary>
        public static List<SlimeController> Slimes()
        {
            scratch.Clear();
            for (int i = slimes.Count - 1; i >= 0; i--)
            {
                var s = slimes[i];
                if (s == null || s.IsDestroyed) { slimes.RemoveAt(i); continue; }
                if (IsActive(s)) scratch.Add(s);
            }
            scratch.Sort((a, b) =>
            {
                int c = a.playerNumber.CompareTo(b.playerNumber);
                return c != 0 ? c : a.HierarchyNumber.CompareTo(b.HierarchyNumber);
            });
            return scratch;
        }

        public static bool IsActive(SlimeController s)
        {
            return s != null && !s.IsDestroyed && s.gameObject.activeInHierarchy && s.HasSpawned
                   && s.body != null && s.body.simulated;
        }

        public static SlimeController SlimeByHandle(int handle)
        {
            foreach (var s in Slimes()) if (s.HierarchyNumber == handle) return s;
            return null;
        }

        /// <summary>Lookup for drawing only: reads the registration list without touching any simulation cache.</summary>
        public static SlimeController SlimeByHandleForPresentation(int handle)
        {
            for (int i = 0; i < slimes.Count; i++)
            {
                var s = slimes[i];
                if (s != null && !s.IsDestroyed && s.HierarchyNumber == handle && IsActive(s)) return s;
            }
            return null;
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
            if (s == null || s.IsDestroyed) return false;
            try
            {
                var pc = s.GetActivePlayerCollision();
                if (pc == null || pc.IsDestroyed) return false;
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

        /// <summary>Fills a simulation snapshot of a slime body. Returns false if the body is not usable.</summary>
        public static bool Describe(SlimeController s, ref SlimeView v)
        {
            try
            {
                v.Handle = s.HierarchyNumber;
                v.PlayerId = s.GetPlayerId();
                var p = PlayerById(v.PlayerId);
                v.Team = p != null ? p.Team : v.PlayerId;
                v.Scale = p != null ? p.Scale.ToF() : F.One;
                v.Position = s.body.position.ToFV2();
                v.Velocity = SlimeVelocity(s);
                v.Radius = SlimeRadius(s);
                v.Grounded = false;
                v.GroundHandle = -1;
                v.GroundNormal = FV2.Up;
                if (s.playerPhysics != null && s.playerPhysics.IsGrounded())
                {
                    var g = s.playerPhysics.getAttachedGround();
                    if (g != null && !g.IsDestroyed)
                    {
                        v.Grounded = true;
                        v.GroundHandle = g.HierarchyNumber;
                        v.GroundNormal = g.currentNormal(s.body).ToFV2().NormalizedOr(FV2.Up);
                        v.GroundParam = g.LocalPlayerPosFromPos(s.body.position, Fix.Zero).ToF();
                        // groundedSpeed is signed along forwardsDirection(); express it along increasing arc length.
                        var fwd = g.forwardsDirection(s.body).ToFV2();
                        var tangent = SurfaceTangent(g, v.GroundParam);
                        F speed = s.playerPhysics.groundedSpeed.ToF();
                        v.GroundSpeed = FV2.Dot(fwd, tangent) >= F.Zero ? speed : -speed;
                    }
                }
                var pc = s.GetActivePlayerCollision();
                v.Invulnerable = pc != null && !pc.IsDestroyed && pc.IsInvulnerable;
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
            try
            {
                var pp = s.playerPhysics;
                if (pp == null) return;
                F g = (pp.gravity_accel * pp.gravity_modifier).ToF();
                if (Constants.isSpaceLevel) g = g / 2;
                v.GravityPerTick = g;
                F maxFall = pp.gravity_maxFallSpeed.ToF();
                if (maxFall > F.Zero) v.MaxFallSpeed = maxFall;
            }
            catch { }
        }

        /// <summary>Unit tangent of a platform outline at an arc length, pointing towards increasing arc length.</summary>
        public static FV2 SurfaceTangent(StickyRoundedRectangle g, F param)
        {
            F eps = F.Milli(50);
            var a = g.PositionFromLocalPlayerPos((param - eps).ToFix(), Fix.Zero).ToFV2();
            var b = g.PositionFromLocalPlayerPos((param + eps).ToFix(), Fix.Zero).ToFV2();
            return (b - a).NormalizedOr(FV2.Right);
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

    [HarmonyPatch(typeof(SlimeController), "Awake")]
    internal static class SlimeController_Awake_Patch
    {
        [HarmonyPostfix]
        private static void Postfix(SlimeController __instance) => GameBridge.RegisterSlime(__instance);
    }
}
