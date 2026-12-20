using System.Collections.Generic;
using Bopl2.Sim;
using BoplFixedMath;

namespace Bopl2.Bridge
{
    /// <summary>
    /// <see cref="IGameView"/> over the real game. Slimes are enumerated from the game's own update list
    /// (<c>Updater.updatables</c>), which is the order the deterministic simulation steps them in — identical on
    /// every client — and which includes clones. Handles are <c>MonoUpdatable.HierarchyNumber</c>.
    ///
    /// A body inside a native ability form is reported (described by its form): powers can see and kill it,
    /// but velocity writes leave it to the game. Cooldown writes reach any body that still exists.
    /// </summary>
    internal sealed class BridgeView : IGameView
    {
        private readonly List<SlimeController> slimeObjs = new List<SlimeController>(16);
        private readonly List<int> slimeHandles = new List<int>(16);
        private readonly List<BoplBody> bodies = new List<BoplBody>(32);
        private readonly List<BoplBody> knownBodies = new List<BoplBody>(64);

        public long Tick => GameBridge.Tick();
        public F TickDt => GameBridge.TickDt();
        public bool TimeStopped => GameBridge.TimeStopped();
        public F WaterHeight => GameBridge.WaterHeight();

        public void CollectSlimes(List<SlimeView> into)
        {
            slimeObjs.Clear();
            slimeHandles.Clear();
            List<MonoUpdatable> ups;
            try { ups = Updater.updatables; } catch { return; }
            if (ups == null) return;
            for (int i = 0; i < ups.Count; i++)
            {
                var s = ups[i] as SlimeController;
                if (s == null || !GameBridge.IsPresent(s)) continue;
                var v = new SlimeView();
                if (!GameBridge.Describe(s, ref v)) continue;
                into.Add(v);
                slimeObjs.Add(s);
                slimeHandles.Add(v.Handle);
            }
        }

        /// <summary>A present body (active or in an ability form) by handle.</summary>
        private SlimeController Slime(int handle)
        {
            for (int i = 0; i < slimeHandles.Count; i++)
                if (slimeHandles[i] == handle)
                {
                    var s = slimeObjs[i];
                    return GameBridge.IsPresent(s) ? s : null;
                }
            // Not part of this tick's snapshot (e.g. spawned by the game after it was taken).
            var any = AnySlime(handle);
            return any != null && GameBridge.IsPresent(any) ? any : null;
        }

        /// <summary>Any body that still exists by handle, even switched off (waiting to be revived): its ability
        /// timers live on the controller.</summary>
        private static SlimeController AnySlime(int handle)
        {
            try
            {
                var ups = Updater.updatables;
                for (int i = 0; ups != null && i < ups.Count; i++)
                    if (ups[i] is SlimeController s && s.HierarchyNumber == handle && !s.IsDestroyed) return s;
            }
            catch { }
            return null;
        }

        public void CollectObjects(FV2 center, F radius, List<ObjectView> into)
        {
            GameBridge.BodiesNear(center, radius, bodies);
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                var v = new ObjectView();
                if (!GameBridge.Describe(b, ref v)) continue;
                into.Add(v);
                if (!knownBodies.Contains(b)) knownBodies.Add(b);
            }
        }

        private BoplBody Body(int handle)
        {
            for (int i = knownBodies.Count - 1; i >= 0; i--)
            {
                var b = knownBodies[i];
                if (b == null || b.IsDestroyed) { knownBodies.RemoveAt(i); continue; }
                if (b.HierarchyNumber == handle) return b;
            }
            return null;
        }

        public bool KillSlime(int handle, int killerId)
        {
            var s = Slime(handle);
            return s != null && GameBridge.Kill(s, killerId, 0);
        }

        public void SetSlimeVelocity(int handle, FV2 velocity)
        {
            var s = Slime(handle);
            if (s != null) GameBridge.Launch(s, velocity, FV2.Zero);
        }

        public void SetGroundSpeed(int handle, F speedAlongArc)
        {
            var s = Slime(handle);
            if (s != null) GameBridge.SetGroundSpeed(s, speedAlongArc);
        }

        public void TeleportSlime(int handle, FV2 position, FV2 velocity)
        {
            var s = Slime(handle);
            if (s != null) GameBridge.Teleport(s, position, velocity);
        }

        public void SetObjectVelocity(int handle, FV2 velocity)
        {
            var b = Body(handle);
            if (b != null) GameBridge.SetBodyVelocity(b, velocity);
        }

        public void SetObjectPosition(int handle, FV2 position)
        {
            var b = Body(handle);
            if (b != null) GameBridge.SetBodyPosition(b, position);
        }

        public bool RaycastPlatform(FV2 origin, FV2 direction, F distance, out RayHit hit)
        {
            hit = default;
            if (!GameBridge.RaycastPlatform(origin, direction, distance, out var p, out var n, out var handle)) return false;
            hit.Point = p;
            hit.Normal = n;
            hit.Distance = (p - origin).Length;
            hit.PlatformHandle = handle;
            return true;
        }

        public bool SurfacePerimeter(int platform, out F perimeter)
        {
            perimeter = F.Zero;
            var g = GameBridge.PlatformByHandle(platform);
            if (g == null) return false;
            try { perimeter = g.Circumference().ToF(); return perimeter > F.Zero; }
            catch { return false; }
        }

        public F SurfaceParam(int platform, FV2 worldPos)
        {
            var g = GameBridge.PlatformByHandle(platform);
            if (g == null) return F.Zero;
            try { return GameBridge.SurfaceArc(g, worldPos, g.Circumference().ToF()); }
            catch { return F.Zero; }
        }

        public FV2 SurfacePoint(int platform, F param, F lift)
        {
            var g = GameBridge.PlatformByHandle(platform);
            if (g == null) return FV2.Zero;
            try
            {
                var p = GameBridge.SurfacePoint(g, param, g.Circumference().ToF());
                if (lift == F.Zero) return p;
                var n = g.currentNormal(p.ToVec2()).ToFV2().NormalizedOr(FV2.Up);
                return p + n * lift;
            }
            catch { return FV2.Zero; }
        }

        public FV2 SurfaceNormal(int platform, FV2 worldPos)
        {
            var g = GameBridge.PlatformByHandle(platform);
            if (g == null) return FV2.Up;
            try { return g.currentNormal(worldPos.ToVec2()).ToFV2().NormalizedOr(FV2.Up); }
            catch { return FV2.Up; }
        }

        public void SpawnExplosion(FV2 position, int ownerId, F scale) => GameBridge.SpawnExplosion(position, ownerId, scale);

        public void StartCooldown(int slimeHandle, int slot)
        {
            var s = AnySlime(slimeHandle);
            if (s != null) GameBridge.RestartCooldown(s, slot);
        }

        public void SetCooldownRemaining(int slimeHandle, int slot, F remaining)
        {
            var s = AnySlime(slimeHandle);
            if (s != null) GameBridge.SetCooldownRemaining(s, slot, remaining);
        }

        /// <summary>Forgets every cached game object (level load).</summary>
        public void Clear()
        {
            slimeObjs.Clear();
            slimeHandles.Clear();
            bodies.Clear();
            knownBodies.Clear();
            GameBridge.ClearCaches();
        }
    }
}
