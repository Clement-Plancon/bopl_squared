using System;
using System.Runtime.CompilerServices;

namespace Bopl2.Sim
{
    /// <summary>
    /// Deterministic Q31.32 fixed-point number, bit-compatible with Bopl Battle's own
    /// <c>BoplFixedMath.Fix</c> (one unit = 2^32 raw). Conversion to and from the game type is an exact
    /// copy of the raw value, so the simulation core never rounds when it talks to the game.
    ///
    /// Every operation is pure integer arithmetic: results are identical on every machine, which is what
    /// lockstep multiplayer requires. Floats are only produced by <see cref="ToFloat"/>, for visuals.
    /// </summary>
    public readonly struct F : IEquatable<F>, IComparable<F>
    {
        public const int FractionBits = 32;
        public const long OneRaw = 1L << FractionBits;

        public readonly long Raw;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private F(long raw) { Raw = raw; }

        public static F FromRaw(long raw) => new F(raw);
        public static F FromInt(int v) => new F((long)v << FractionBits);

        /// <summary>Exact rational constant <paramref name="num"/>/<paramref name="den"/>, rounded toward zero.</summary>
        public static F Ratio(long num, long den) => Div(new F(num), new F(den));

        /// <summary>Thousandths, for readable tuning constants: <c>F.Milli(1250)</c> == 1.25.</summary>
        public static F Milli(long thousandths) => Ratio(thousandths, 1000);

        public static readonly F Zero = new F(0);
        public static readonly F One = new F(OneRaw);
        public static readonly F Two = new F(OneRaw * 2);
        public static readonly F Half = new F(OneRaw / 2);
        public static readonly F MinusOne = new F(-OneRaw);
        public static readonly F MaxValue = new F(long.MaxValue);
        public static readonly F MinValue = new F(long.MinValue + 1);
        /// <summary>Smallest positive value.</summary>
        public static readonly F Epsilon = new F(1);
        /// <summary>pi, correctly rounded to 32 fractional bits.</summary>
        public static readonly F Pi = new F(13493037705L);
        public static readonly F TwoPi = new F(26986075409L);
        public static readonly F HalfPi = new F(6746518852L);

        public float ToFloat() => Raw / (float)OneRaw;
        public double ToDouble() => Raw / (double)OneRaw;
        public int FloorToInt() => (int)(Raw >> FractionBits);
        public int RoundToInt() => (int)((Raw + (OneRaw >> 1)) >> FractionBits);

        public static implicit operator F(int v) => FromInt(v);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static F operator +(F a, F b) => new F(a.Raw + b.Raw);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static F operator -(F a, F b) => new F(a.Raw - b.Raw);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static F operator -(F a) => new F(-a.Raw);
        public static F operator *(F a, F b) => new F(MulRaw(a.Raw, b.Raw));
        public static F operator /(F a, F b) => Div(a, b);
        public static F operator %(F a, F b) => new F(a.Raw % b.Raw);
        public static bool operator ==(F a, F b) => a.Raw == b.Raw;
        public static bool operator !=(F a, F b) => a.Raw != b.Raw;
        public static bool operator <(F a, F b) => a.Raw < b.Raw;
        public static bool operator >(F a, F b) => a.Raw > b.Raw;
        public static bool operator <=(F a, F b) => a.Raw <= b.Raw;
        public static bool operator >=(F a, F b) => a.Raw >= b.Raw;

        /// <summary>
        /// 64x64 -> 128 bit product, keeping bits [32, 96). Truncates toward negative infinity, like the
        /// reference FixedMath.Net implementation the game's type derives from.
        /// </summary>
        public static long MulRaw(long x, long y)
        {
            ulong xlo = (ulong)(x & 0xFFFFFFFFL);
            long xhi = x >> 32;
            ulong ylo = (ulong)(y & 0xFFFFFFFFL);
            long yhi = y >> 32;

            ulong lolo = xlo * ylo;
            long lohi = (long)xlo * yhi;
            long hilo = xhi * (long)ylo;
            long hihi = xhi * yhi;

            return (long)(lolo >> 32) + lohi + hilo + (hihi << 32);
        }

        /// <summary>Division by shift-and-subtract on a 128-bit numerator. Rounds toward zero. x/0 saturates.</summary>
        public static F Div(F a, F b)
        {
            if (b.Raw == 0) return a.Raw >= 0 ? MaxValue : MinValue;
            bool negative = (a.Raw < 0) ^ (b.Raw < 0);
            ulong ua = Abs64(a.Raw), ub = Abs64(b.Raw);
            ulong hi = ua >> 32, lo = ua << 32;
            ulong q = 0, r = 0;
            for (int i = 127; i >= 0; i--)
            {
                ulong bit = i >= 64 ? (hi >> (i - 64)) & 1UL : (lo >> i) & 1UL;
                r = (r << 1) | bit;
                if (r >= ub)
                {
                    r -= ub;
                    if (i >= 63) return negative ? MinValue : MaxValue; // quotient overflow
                    q |= 1UL << i;
                }
            }
            long result = (long)q;
            return new F(negative ? -result : result);
        }

        private static ulong Abs64(long v) => v < 0 ? (ulong)(-(v + 1)) + 1UL : (ulong)v;

        public static F Abs(F a) => a.Raw < 0 ? new F(-a.Raw) : a;
        public static F Min(F a, F b) => a.Raw < b.Raw ? a : b;
        public static F Max(F a, F b) => a.Raw > b.Raw ? a : b;
        public static F Clamp(F v, F lo, F hi) => v.Raw < lo.Raw ? lo : v.Raw > hi.Raw ? hi : v;
        public static F Clamp01(F v) => Clamp(v, Zero, One);
        public static int Sign(F v) => v.Raw > 0 ? 1 : v.Raw < 0 ? -1 : 0;
        public static F Lerp(F a, F b, F t) => a + (b - a) * t;
        public static F Floor(F v) => new F(v.Raw & ~(OneRaw - 1));

        /// <summary>Moves <paramref name="current"/> toward <paramref name="target"/> by at most <paramref name="maxDelta"/>.</summary>
        public static F MoveTowards(F current, F target, F maxDelta)
        {
            F d = target - current;
            if (Abs(d) <= maxDelta) return target;
            return current + (d.Raw > 0 ? maxDelta : -maxDelta);
        }

        /// <summary>Square root, exact to the last bit (digit-by-digit integer square root of raw &lt;&lt; 32).</summary>
        public static F Sqrt(F v)
        {
            if (v.Raw <= 0) return Zero;
            // n = raw << 32 as a 128-bit number (hi:lo). We want floor(sqrt(n)).
            ulong nHi = (ulong)v.Raw >> 32, nLo = (ulong)v.Raw << 32;
            ulong res = 0;
            // Process two bits at a time from the top (bit pair 63 = bits 127..126).
            ulong remHi = 0, remLo = 0;
            for (int pair = 63; pair >= 0; pair--)
            {
                // rem = (rem << 2) | next two bits of n
                int shift = pair * 2;
                ulong two = shift >= 64 ? (nHi >> (shift - 64)) & 3UL : (nLo >> shift) & 3UL;
                remHi = (remHi << 2) | (remLo >> 62);
                remLo = (remLo << 2) | two;
                // trial = (res << 2) | 1  (fits 64 bits + 2; res < 2^63 here)
                ulong trialLo = (res << 2) | 1UL;
                ulong trialHi = res >> 62;
                res <<= 1;
                if (remHi > trialHi || (remHi == trialHi && remLo >= trialLo))
                {
                    ulong borrow = remLo < trialLo ? 1UL : 0UL;
                    remLo -= trialLo;
                    remHi = remHi - trialHi - borrow;
                    res |= 1UL;
                }
            }
            return new F((long)res);
        }

        /// <summary>Deterministic sine (radians). Range-reduced, odd 9th-order minimax polynomial; |error| &lt; 1e-6.</summary>
        public static F Sin(F x)
        {
            // Reduce to [-pi, pi]
            long tp = TwoPi.Raw;
            long r = x.Raw % tp;
            if (r > Pi.Raw) r -= tp; else if (r < -Pi.Raw) r += tp;
            F a = new F(r);
            // Reduce to [-pi/2, pi/2] using sin(pi - a) = sin(a)
            if (a > HalfPi) a = Pi - a; else if (a < -HalfPi) a = -Pi - a;
            F a2 = a * a;
            // Taylor/Horner: a(1 - a2/6(1 - a2/20(1 - a2/42(1 - a2/72(1 - a2/110)))))
            F t = One - a2 / 110;
            t = One - a2 / 72 * t;
            t = One - a2 / 42 * t;
            t = One - a2 / 20 * t;
            t = One - a2 / 6 * t;
            return a * t;
        }

        public static F Cos(F x) => Sin(x + HalfPi);

        public bool Equals(F other) => Raw == other.Raw;
        public override bool Equals(object obj) => obj is F f && f.Raw == Raw;
        public override int GetHashCode() => Raw.GetHashCode();
        public int CompareTo(F other) => Raw.CompareTo(other.Raw);
        public override string ToString() => ToDouble().ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
    }
}
