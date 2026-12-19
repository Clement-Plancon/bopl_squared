namespace Bopl2.Sim
{
    /// <summary>
    /// Small, fast, fully deterministic PRNG (SplitMix64 seeding + xoshiro128** core).
    /// Bopl² never uses UnityEngine.Random or System.Random in gameplay code: every random decision is
    /// drawn from a stream seeded by synchronized simulation data (tick, player id, slot), so every client
    /// in a lockstep match draws the same numbers in the same order — and the game's own RNG stream is
    /// left untouched.
    /// </summary>
    public struct DetRandom
    {
        private uint s0, s1, s2, s3;

        public DetRandom(ulong seed)
        {
            ulong z = seed;
            s0 = (uint)SplitMix(ref z); s1 = (uint)SplitMix(ref z);
            s2 = (uint)SplitMix(ref z); s3 = (uint)SplitMix(ref z);
            if ((s0 | s1 | s2 | s3) == 0) s0 = 1;
        }

        public static DetRandom FromParts(long tick, int playerId, int salt)
            => new DetRandom(((ulong)tick * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)playerId << 32) ^ (uint)salt);

        private static ulong SplitMix(ref ulong x)
        {
            ulong z = (x += 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        private static uint Rotl(uint x, int k) => (x << k) | (x >> (32 - k));

        public uint NextUInt()
        {
            uint result = Rotl(s1 * 5, 7) * 9;
            uint t = s1 << 9;
            s2 ^= s0; s3 ^= s1; s1 ^= s2; s0 ^= s3;
            s2 ^= t;
            s3 = Rotl(s3, 11);
            return result;
        }

        /// <summary>Uniform integer in [min, max).</summary>
        public int Range(int min, int max)
        {
            if (max <= min) return min;
            return min + (int)(NextUInt() % (uint)(max - min));
        }

        /// <summary>Uniform value in [0, 1).</summary>
        public F Next01() => F.FromRaw(NextUInt());

        public F Range(F min, F max) => min + (max - min) * Next01();
    }
}
