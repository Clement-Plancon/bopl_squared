using Bopl2.Sim;
using Xunit;

namespace Bopl2.Simulation.Tests
{
    /// <summary>
    /// Equality up to the rounding of the game's outline coordinate (a fraction of the loop, converted to and from
    /// arc length): a few raw Q31.32 units, far below a visible or gameplay difference.
    /// </summary>
    internal static class Approx
    {
        private const long ToleranceRaw = 1 << 12; // ~1e-6 world units

        public static void Equal(F expected, F actual)
        {
            long d = expected.Raw - actual.Raw;
            Assert.True(d <= ToleranceRaw && d >= -ToleranceRaw, $"Expected {expected}, got {actual}");
        }

        public static void Equal(FV2 expected, FV2 actual)
        {
            long dx = expected.X.Raw - actual.X.Raw, dy = expected.Y.Raw - actual.Y.Raw;
            Assert.True(dx <= ToleranceRaw && dx >= -ToleranceRaw && dy <= ToleranceRaw && dy >= -ToleranceRaw,
                $"Expected {expected}, got {actual}");
        }
    }
}
