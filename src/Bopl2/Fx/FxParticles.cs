using UnityEngine;

namespace Bopl2.Fx
{
    /// <summary>Size/alpha curve applied over a particle's life.</summary>
    internal enum FxCurve : byte
    {
        Linear = 0,
        /// <summary>Fast start, slow settle (impacts, puffs).</summary>
        OutCubic = 1,
        /// <summary>Grows past its target then settles (pops, landings).</summary>
        OutBack = 2,
        /// <summary>Slow start, fast end (charging, inhaling).</summary>
        InCubic = 3,
        /// <summary>Rises then falls (sparkles).</summary>
        Bell = 4,
    }

    /// <summary>One presentation particle. Floats and Unity time: never part of the simulation.</summary>
    internal struct Particle
    {
        public Vector2 Pos, Vel;
        public float Age, Life;
        public float Size0, Size1;
        public Color C0, C1;
        public float Angle, Spin;
        /// <summary>Fraction of velocity kept per second (1 = none lost).</summary>
        public float Keep;
        public float Gravity;
        /// <summary>Extra length along the velocity per unit of speed (motion streaks).</summary>
        public float Stretch;
        /// <summary>Aspect ratio (width / height) when not velocity-stretched.</summary>
        public float Aspect;
        public FxShape Shape;
        public FxLayer Layer;
        public FxCurve SizeCurve, AlphaCurve;
        /// <summary>If true the quad is rotated along the velocity instead of <see cref="Angle"/>.</summary>
        public bool AlignToVelocity;
    }

    /// <summary>Small allocation-free xorshift generator for visual variety (never touches Unity's or the game's RNG).</summary>
    internal struct FxRandom
    {
        private uint s;
        public FxRandom(uint seed) { s = seed == 0 ? 0x9E3779B9u : seed; }
        public uint Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return s; }
        public float Value => (Next() >> 8) * (1f / 16777216f);
        public float Range(float a, float b) => a + (b - a) * Value;
        public float Sign => (Next() & 1) == 0 ? -1f : 1f;
        public Vector2 OnCircle() { float a = Range(0f, Mathf.PI * 2f); return new Vector2(Mathf.Cos(a), Mathf.Sin(a)); }
        public Vector2 InCircle() => OnCircle() * Mathf.Sqrt(Value);
    }

    internal static class Ease
    {
        public static float OutCubic(float t) { t = 1f - Mathf.Clamp01(t); return 1f - t * t * t; }
        public static float InCubic(float t) { t = Mathf.Clamp01(t); return t * t * t; }
        public static float InOutSine(float t) => 0.5f - 0.5f * Mathf.Cos(Mathf.Clamp01(t) * Mathf.PI);
        public static float OutBack(float t, float k = 1.70158f)
        {
            t = Mathf.Clamp01(t) - 1f;
            return 1f + t * t * ((k + 1f) * t + k);
        }
        public static float OutElastic(float t)
        {
            t = Mathf.Clamp01(t);
            if (t <= 0f || t >= 1f) return t;
            return Mathf.Pow(2f, -10f * t) * Mathf.Sin((t * 10f - 0.75f) * (2f * Mathf.PI / 3f)) + 1f;
        }
        public static float Bell(float t) { t = Mathf.Clamp01(t); return 4f * t * (1f - t); }

        public static float Apply(FxCurve c, float t)
        {
            switch (c)
            {
                case FxCurve.OutCubic: return OutCubic(t);
                case FxCurve.OutBack: return OutBack(t);
                case FxCurve.InCubic: return InCubic(t);
                case FxCurve.Bell: return Bell(t);
                default: return Mathf.Clamp01(t);
            }
        }

        /// <summary>Critically damped spring toward a target (for smooth presentation-side followers).</summary>
        public static float Damp(float current, float target, float lambda, float dt)
            => Mathf.Lerp(current, target, 1f - Mathf.Exp(-lambda * dt));

        public static Vector2 Damp(Vector2 current, Vector2 target, float lambda, float dt)
            => Vector2.Lerp(current, target, 1f - Mathf.Exp(-lambda * dt));
    }

    /// <summary>
    /// Fixed-capacity particle pool. When full, new particles replace the oldest ones (an old spark is the least
    /// important thing on screen).
    /// </summary>
    internal sealed class FxParticles
    {
        public const int Capacity = 1536;
        private readonly Particle[] items = new Particle[Capacity];
        private int count;
        private int replaceCursor;
        private Particle scratch;

        public int Count => count;

        /// <summary>Returns a fresh particle to fill in. Defaults: no gravity, no drag, white, 0.5 s.</summary>
        public ref Particle Spawn(FxLayer layer, FxShape shape, Vector2 pos)
        {
            int i;
            if (count < Capacity) i = count++;
            else { i = replaceCursor; replaceCursor = (replaceCursor + 1) % Capacity; }
            ref var p = ref items[i];
            p = default;
            p.Pos = pos;
            p.Life = 0.5f;
            p.Size0 = 0.3f; p.Size1 = 0.3f;
            p.C0 = Color.white; p.C1 = new Color(1f, 1f, 1f, 0f);
            p.Keep = 1f;
            p.Aspect = 1f;
            p.Shape = shape;
            p.Layer = layer;
            p.SizeCurve = FxCurve.Linear;
            p.AlphaCurve = FxCurve.Linear;
            return ref p;
        }

        /// <summary>A throwaway particle used when effects are disabled (callers may still fill it in).</summary>
        public ref Particle Discard() { scratch = default; return ref scratch; }

        public void Update(float dt)
        {
            if (dt <= 0f) return;
            int w = 0;
            for (int i = 0; i < count; i++)
            {
                ref var p = ref items[i];
                p.Age += dt;
                if (p.Age >= p.Life) continue;
                if (p.Keep < 1f) p.Vel *= Mathf.Pow(Mathf.Max(p.Keep, 0f), dt);
                p.Vel.y -= p.Gravity * dt;
                p.Pos += p.Vel * dt;
                p.Angle += p.Spin * dt;
                if (w != i) items[w] = p;
                w++;
            }
            count = w;
            if (replaceCursor >= count) replaceCursor = 0;
        }

        public void Draw(FxBatch batch)
        {
            for (int i = 0; i < count; i++)
            {
                ref var p = ref items[i];
                float t = p.Age / p.Life;
                float size = Mathf.LerpUnclamped(p.Size0, p.Size1, Ease.Apply(p.SizeCurve, t));
                if (size <= 0f) continue;
                var col = Color.LerpUnclamped(p.C0, p.C1, Ease.Apply(p.AlphaCurve, t));
                if (p.AlignToVelocity || p.Stretch > 0f)
                {
                    float speed = p.Vel.magnitude;
                    float ang = speed > 1e-4f ? Mathf.Atan2(p.Vel.y, p.Vel.x) : p.Angle;
                    float len = size * p.Aspect + speed * p.Stretch;
                    batch.Quad(p.Layer, p.Shape, p.Pos, new Vector2(len, size), ang, col);
                }
                else
                {
                    batch.Quad(p.Layer, p.Shape, p.Pos, new Vector2(size * p.Aspect, size), p.Angle, col);
                }
            }
        }

        public void Clear() { count = 0; replaceCursor = 0; }
    }
}
