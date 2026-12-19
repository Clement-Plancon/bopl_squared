using System.Collections.Generic;
using Bopl2.Sim;

namespace Bopl2.Simulation.Tests
{
    /// <summary>
    /// A tiny deterministic stand-in for Bopl Battle: slimes and objects are points with velocity and gravity,
    /// platforms are horizontal segments, and every write the simulation core makes is recorded. It is not a
    /// physics engine; it exists to test the core's rules, ordering and bookkeeping without the game.
    /// </summary>
    public sealed class FakeGame : IGameView
    {
        public sealed class Slime
        {
            public int Handle, PlayerId, Team;
            public FV2 Pos, Vel;
            public F Radius = F.Milli(760);
            public F Scale = F.One;
            public bool Grounded;
            public int Ground = -1;
            public bool Alive = true;
            public bool Invulnerable;
            public int KilledBy = -1;
        }

        public sealed class Obj
        {
            public int Handle;
            public FV2 Pos, Vel;
            public F Radius = F.Milli(400);
            public ObjectClass Class = ObjectClass.Projectile;
            public F Gravity = F.One;
            public bool Alive = true;
        }

        public sealed class Platform
        {
            public int Handle;
            /// <summary>Top surface from (X0, Y) to (X1, Y); solid below down to Y - Thickness.</summary>
            public F X0, X1, Y, Thickness = F.FromInt(2);
        }

        public readonly List<Slime> SlimeList = new List<Slime>();
        public readonly List<Obj> Objects = new List<Obj>();
        public readonly List<Platform> Platforms = new List<Platform>();
        public readonly List<string> Log = new List<string>();
        public readonly List<FV2> Explosions = new List<FV2>();
        public readonly List<(int slime, int slot)> Cooldowns = new List<(int, int)>();

        public long TickValue;
        public bool Stopped;
        public F Water = F.FromInt(-20);
        public F Gravity = F.FromInt(40);
        public F Dt = F.Ratio(1, 50);
        private int nextHandle = 100;

        public long Tick => TickValue;
        public bool TimeStopped => Stopped;
        public F WaterHeight => Water;

        public Slime AddSlime(int playerId, FV2 pos, int team = -1, bool grounded = false)
        {
            var s = new Slime { Handle = nextHandle++, PlayerId = playerId, Team = team < 0 ? playerId : team, Pos = pos, Grounded = grounded };
            SlimeList.Add(s);
            return s;
        }

        public Obj AddObject(FV2 pos, FV2 vel, ObjectClass cls = ObjectClass.Projectile)
        {
            var o = new Obj { Handle = nextHandle++, Pos = pos, Vel = vel, Class = cls };
            Objects.Add(o);
            return o;
        }

        public Platform AddPlatform(F x0, F x1, F y)
        {
            var p = new Platform { Handle = nextHandle++, X0 = x0, X1 = x1, Y = y };
            Platforms.Add(p);
            return p;
        }

        /// <summary>Advances the fake world by one tick (simple ballistic motion), then the simulation core.</summary>
        public void StepGame(PowerWorld world)
        {
            if (!Stopped)
            {
                foreach (var s in SlimeList)
                {
                    if (!s.Alive) continue;
                    if (!s.Grounded) s.Vel = new FV2(s.Vel.X, s.Vel.Y - Gravity * Dt);
                    s.Pos += s.Vel * Dt;
                    if (s.Pos.Y < Water) { s.Alive = false; Log.Add($"drown {s.Handle}"); }
                }
                foreach (var o in Objects)
                {
                    if (!o.Alive) continue;
                    o.Vel = new FV2(o.Vel.X, o.Vel.Y - Gravity * o.Gravity * Dt);
                    o.Pos += o.Vel * Dt;
                }
            }
            TickValue++;
            world.Step(Dt);
        }

        public void CollectSlimes(List<SlimeView> into)
        {
            foreach (var s in SlimeList)
            {
                if (!s.Alive) continue;
                into.Add(new SlimeView
                {
                    Handle = s.Handle, PlayerId = s.PlayerId, Team = s.Team, Position = s.Pos, Velocity = s.Vel,
                    Radius = s.Radius, Scale = s.Scale, Grounded = s.Grounded, GroundHandle = s.Ground,
                    GroundNormal = FV2.Up, Invulnerable = s.Invulnerable,
                    GroundParam = s.Grounded ? SurfaceParam(s.Ground, s.Pos) : F.Zero,
                    GroundSpeed = s.Grounded ? s.Vel.X : F.Zero,
                });
            }
        }

        public void CollectObjects(FV2 center, F radius, List<ObjectView> into)
        {
            foreach (var o in Objects)
            {
                if (!o.Alive) continue;
                var r = radius + o.Radius;
                if (FV2.SqrDistance(o.Pos, center) > r * r) continue;
                into.Add(new ObjectView { Handle = o.Handle, Position = o.Pos, Velocity = o.Vel, Radius = o.Radius, Class = o.Class, GravityScale = o.Gravity });
            }
        }

        public Slime FindSlime(int handle) => SlimeList.Find(s => s.Handle == handle);
        public Obj FindObject(int handle) => Objects.Find(o => o.Handle == handle);

        public bool KillSlime(int handle, int killerId)
        {
            var s = FindSlime(handle);
            if (s == null || !s.Alive || s.Invulnerable) return false;
            s.Alive = false;
            s.KilledBy = killerId;
            Log.Add($"kill {handle} by {killerId}");
            return true;
        }

        public void SetSlimeVelocity(int handle, FV2 velocity)
        {
            var s = FindSlime(handle);
            if (s == null || !s.Alive) return;
            s.Grounded = false;
            s.Ground = -1;
            s.Vel = velocity;
        }

        public void TeleportSlime(int handle, FV2 position, FV2 velocity)
        {
            var s = FindSlime(handle);
            if (s == null || !s.Alive) return;
            s.Grounded = false;
            s.Ground = -1;
            s.Pos = position;
            s.Vel = velocity;
        }

        public void SetObjectVelocity(int handle, FV2 velocity)
        {
            var o = FindObject(handle);
            if (o != null && o.Alive) o.Vel = velocity;
        }

        public void SetObjectPosition(int handle, FV2 position)
        {
            var o = FindObject(handle);
            if (o != null && o.Alive) o.Pos = position;
        }

        public bool RaycastPlatform(FV2 origin, FV2 direction, F distance, out RayHit hit)
        {
            hit = default;
            bool found = false;
            F best = distance;
            foreach (var p in Platforms)
            {
                // Only the top surface, hit from above.
                if (direction.Y >= F.Zero || origin.Y < p.Y) continue;
                F t = (p.Y - origin.Y) / direction.Y;
                if (t < F.Zero || t > best) continue;
                F x = origin.X + direction.X * t;
                if (x < p.X0 || x > p.X1) continue;
                best = t;
                found = true;
                hit = new RayHit { Point = new FV2(x, p.Y), Normal = FV2.Up, Distance = t, PlatformHandle = p.Handle };
            }
            return found;
        }

        // Fake platforms are thin horizontal slabs; their outline runs along the top from X0 to X1, then back
        // along the bottom (a 2-sided loop is enough to test wrap-around logic).
        private Platform Plat(int handle) => Platforms.Find(p => p.Handle == handle);

        public bool SurfacePerimeter(int platform, out F perimeter)
        {
            var p = Plat(platform);
            perimeter = p == null ? F.Zero : (p.X1 - p.X0) * 2;
            return p != null;
        }

        public F SurfaceParam(int platform, FV2 worldPos)
        {
            var p = Plat(platform);
            if (p == null) return F.Zero;
            F x = F.Clamp(worldPos.X, p.X0, p.X1);
            bool top = worldPos.Y >= p.Y - p.Thickness / 2;
            return top ? x - p.X0 : (p.X1 - p.X0) + (p.X1 - x);
        }

        public FV2 SurfacePoint(int platform, F param, F lift)
        {
            var p = Plat(platform);
            if (p == null) return FV2.Zero;
            F len = p.X1 - p.X0;
            F s = param % (len * 2);
            if (s < F.Zero) s += len * 2;
            if (s <= len) return new FV2(p.X0 + s, p.Y + lift);
            return new FV2(p.X1 - (s - len), p.Y - p.Thickness - lift);
        }

        public FV2 SurfaceNormal(int platform, FV2 worldPos)
        {
            var p = Plat(platform);
            if (p == null) return FV2.Up;
            return worldPos.Y >= p.Y - p.Thickness / 2 ? FV2.Up : FV2.Down;
        }

        public void SpawnExplosion(FV2 position, int ownerId, F scale)
        {
            Explosions.Add(position);
            Log.Add($"explosion by {ownerId}");
        }

        public void StartCooldown(int slimeHandle, int slot)
        {
            Cooldowns.Add((slimeHandle, slot));
        }

        public readonly List<(int slime, int slot, F remaining)> CooldownRefunds = new List<(int, int, F)>();

        public void SetCooldownRemaining(int slimeHandle, int slot, F remaining)
        {
            CooldownRefunds.Add((slimeHandle, slot, remaining));
        }
    }
}
