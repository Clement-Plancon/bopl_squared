using System;

namespace Bopl2.Sim
{
    /// <summary>Deterministic 2D vector of <see cref="F"/>. Layout-compatible in meaning with the game's Vec2.</summary>
    public readonly struct FV2 : IEquatable<FV2>
    {
        public readonly F X;
        public readonly F Y;

        public FV2(F x, F y) { X = x; Y = y; }

        public static readonly FV2 Zero = new FV2(F.Zero, F.Zero);
        public static readonly FV2 Up = new FV2(F.Zero, F.One);
        public static readonly FV2 Down = new FV2(F.Zero, F.MinusOne);
        public static readonly FV2 Right = new FV2(F.One, F.Zero);
        public static readonly FV2 Left = new FV2(F.MinusOne, F.Zero);

        public static FV2 operator +(FV2 a, FV2 b) => new FV2(a.X + b.X, a.Y + b.Y);
        public static FV2 operator -(FV2 a, FV2 b) => new FV2(a.X - b.X, a.Y - b.Y);
        public static FV2 operator -(FV2 a) => new FV2(-a.X, -a.Y);
        public static FV2 operator *(FV2 a, F s) => new FV2(a.X * s, a.Y * s);
        public static FV2 operator *(F s, FV2 a) => new FV2(a.X * s, a.Y * s);
        public static FV2 operator /(FV2 a, F s) => new FV2(a.X / s, a.Y / s);
        public static bool operator ==(FV2 a, FV2 b) => a.X == b.X && a.Y == b.Y;
        public static bool operator !=(FV2 a, FV2 b) => !(a == b);

        public static F Dot(FV2 a, FV2 b) => a.X * b.X + a.Y * b.Y;
        /// <summary>z component of the 3D cross product.</summary>
        public static F Cross(FV2 a, FV2 b) => a.X * b.Y - a.Y * b.X;
        public F SqrLength => X * X + Y * Y;
        public F Length => F.Sqrt(SqrLength);
        /// <summary>Counter-clockwise perpendicular.</summary>
        public FV2 Perp => new FV2(-Y, X);

        public static F SqrDistance(FV2 a, FV2 b) => (a - b).SqrLength;
        public static F Distance(FV2 a, FV2 b) => (a - b).Length;

        /// <summary>Unit vector, or <paramref name="fallback"/> for (near) zero vectors.</summary>
        public FV2 NormalizedOr(FV2 fallback)
        {
            F len = Length;
            if (len.Raw < 64) return fallback; // ~1.5e-8 units
            return new FV2(X / len, Y / len);
        }

        public FV2 ClampLength(F max)
        {
            F sq = SqrLength;
            if (sq <= max * max) return this;
            return NormalizedOr(Zero) * max;
        }

        public static FV2 Lerp(FV2 a, FV2 b, F t) => a + (b - a) * t;

        /// <summary>Rotate by the unit complex number <paramref name="rot"/> (cos, sin).</summary>
        public FV2 Rotate(FV2 rot) => new FV2(X * rot.X - Y * rot.Y, X * rot.Y + Y * rot.X);
        public static FV2 FromAngle(F radians) => new FV2(F.Cos(radians), F.Sin(radians));

        public bool Equals(FV2 o) => this == o;
        public override bool Equals(object obj) => obj is FV2 o && this == o;
        public override int GetHashCode() => X.GetHashCode() * 397 ^ Y.GetHashCode();
        public override string ToString() => "(" + X + ", " + Y + ")";
    }
}
