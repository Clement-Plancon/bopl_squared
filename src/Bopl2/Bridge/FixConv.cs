using Bopl2.Sim;
using BoplFixedMath;

namespace Bopl2.Bridge
{
    /// <summary>Bit-exact conversions between the simulation core's types and the game's.</summary>
    internal static class FixConv
    {
        public static Fix ToFix(this F f) => Fix.FromRaw(f.Raw);
        public static F ToF(this Fix f) => F.FromRaw(f.m_rawValue);
        public static Vec2 ToVec2(this FV2 v) => new Vec2(Fix.FromRaw(v.X.Raw), Fix.FromRaw(v.Y.Raw));
        public static FV2 ToFV2(this Vec2 v) => new FV2(F.FromRaw(v.x.m_rawValue), F.FromRaw(v.y.m_rawValue));
        public static UnityEngine.Vector3 ToVector3(this FV2 v, float z = 0f) => new UnityEngine.Vector3(v.X.ToFloat(), v.Y.ToFloat(), z);
        public static UnityEngine.Vector2 ToVector2(this FV2 v) => new UnityEngine.Vector2(v.X.ToFloat(), v.Y.ToFloat());
    }
}
