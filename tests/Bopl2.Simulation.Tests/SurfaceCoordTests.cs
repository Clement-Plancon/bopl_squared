using Bopl2.Sim;
using Bopl2.Simulation.Tests;
using Xunit;

/// <summary>
/// The game measures a point of a platform outline as a fraction of the loop in [0, 1); the simulation as an arc
/// length. These pin the conversion the bridge (and the fake game) go through.
/// </summary>
public class SurfaceCoordTests
{
    static readonly F Per = F.FromInt(40);

    [Fact]
    public void A_quarter_of_the_loop_is_a_quarter_of_the_perimeter()
    {
        Approx.Equal(F.FromInt(10), SurfaceCoord.ToArc(F.Milli(250), Per));
        Approx.Equal(F.Milli(250), SurfaceCoord.ToFraction(F.FromInt(10), Per));
    }

    [Fact]
    public void Arc_lengths_outside_the_loop_wrap_into_the_game_range()
    {
        Approx.Equal(F.Milli(250), SurfaceCoord.ToFraction(F.FromInt(50), Per));   // one lap + 10
        Approx.Equal(F.Milli(750), SurfaceCoord.ToFraction(F.FromInt(-10), Per));  // 10 before the seam
        var f = SurfaceCoord.ToFraction(Per, Per);
        Assert.True(f >= F.Zero && f < F.One);
        Assert.Equal(F.Zero, f);
    }

    [Fact]
    public void Game_fractions_outside_zero_one_wrap_too()
    {
        Approx.Equal(F.FromInt(30), SurfaceCoord.ToArc(F.Milli(-250), Per));
        Approx.Equal(F.FromInt(10), SurfaceCoord.ToArc(F.Milli(1250), Per));
        var arc = SurfaceCoord.ToArc(F.One, Per);
        Assert.True(arc >= F.Zero && arc < Per);
    }

    [Fact]
    public void Round_trip_is_exact_to_a_millionth_of_a_unit()
    {
        for (int i = -200; i <= 200; i++)
        {
            F arc = F.Milli(i * 437);
            F back = SurfaceCoord.ToArc(SurfaceCoord.ToFraction(arc, Per), Per);
            Approx.Equal(SurfaceCoord.Wrap(arc, Per), back);
        }
    }

    [Fact]
    public void A_degenerate_platform_gives_zero_rather_than_dividing_by_zero()
    {
        Assert.Equal(F.Zero, SurfaceCoord.ToFraction(F.FromInt(5), F.Zero));
        Assert.Equal(F.Zero, SurfaceCoord.ToArc(F.Milli(500), F.Zero));
    }
}
