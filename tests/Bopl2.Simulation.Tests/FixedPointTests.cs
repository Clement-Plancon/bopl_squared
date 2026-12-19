using System;
using Bopl2.Sim;
using Xunit;

public class FixedPointTests
{
    static double D(F f) => f.ToDouble();

    [Fact]
    public void OneIsTwoToThe32_LikeTheGameFix() => Assert.Equal(4294967296L, F.One.Raw);

    [Theory]
    [InlineData(3.5, 2.25)]
    [InlineData(-7.125, 0.5)]
    [InlineData(1234.5, -0.001)]
    [InlineData(0.333, 0.333)]
    public void MulMatchesDouble(double a, double b)
    {
        var fa = F.FromRaw((long)Math.Round(a * F.OneRaw));
        var fb = F.FromRaw((long)Math.Round(b * F.OneRaw));
        Assert.Equal(a * b, D(fa * fb), 6);
    }

    [Theory]
    [InlineData(10, 3)]
    [InlineData(-10, 4)]
    [InlineData(1, -7)]
    [InlineData(12345, 17)]
    [InlineData(0.001, 1000)]
    public void DivMatchesDouble(double a, double b)
    {
        var fa = F.FromRaw((long)Math.Round(a * F.OneRaw));
        var fb = F.FromRaw((long)Math.Round(b * F.OneRaw));
        Assert.Equal(a / b, D(fa / fb), 6);
    }

    [Fact]
    public void DivByZeroSaturates()
    {
        Assert.Equal(F.MaxValue, F.One / F.Zero);
        Assert.Equal(F.MinValue, -F.One / F.Zero);
    }

    [Fact]
    public void RatioAndMilliAreExact()
    {
        Assert.Equal(F.Half, F.Ratio(1, 2));
        Assert.Equal(F.FromRaw(F.OneRaw * 5 / 4), F.Milli(1250));
    }

    [Theory]
    [InlineData(0.0001)]
    [InlineData(0.5)]
    [InlineData(2)]
    [InlineData(9)]
    [InlineData(1e6)]
    public void SqrtIsCorrectToTheLastBit(double v)
    {
        var f = F.FromRaw((long)Math.Round(v * F.OneRaw));
        var s = F.Sqrt(f);
        // floor(sqrt(raw * 2^32)) property: s^2 <= raw*2^32 < (s+1)^2
        var n = (System.Numerics.BigInteger)f.Raw << 32;
        var sr = (System.Numerics.BigInteger)s.Raw;
        Assert.True(sr * sr <= n);
        Assert.True((sr + 1) * (sr + 1) > n);
    }

    [Fact]
    public void SinCosAccurate()
    {
        for (int i = -720; i <= 720; i += 7)
        {
            double r = i * Math.PI / 180;
            var f = F.FromRaw((long)Math.Round(r * F.OneRaw));
            Assert.Equal(Math.Sin(r), D(F.Sin(f)), 5);
            Assert.Equal(Math.Cos(r), D(F.Cos(f)), 5);
        }
    }

    [Fact]
    public void RandomIsReproducibleAndSpread()
    {
        var a = DetRandom.FromParts(1234, 2, 7);
        var b = DetRandom.FromParts(1234, 2, 7);
        var c = DetRandom.FromParts(1235, 2, 7);
        var d = DetRandom.FromParts(99, 0, 0);
        int same = 0, buckets0 = 0;
        for (int i = 0; i < 1000; i++)
        {
            uint x = a.NextUInt();
            Assert.Equal(x, b.NextUInt());
            if (x == c.NextUInt()) same++;
            if (d.Range(0, 4) == 0) buckets0++;
        }
        Assert.True(same < 3);
        Assert.InRange(buckets0, 180, 320);
    }

    [Fact]
    public void VectorNormalizeAndRotate()
    {
        var v = new FV2(3, 4);
        Assert.Equal(5.0, D(v.Length), 6);
        var n = v.NormalizedOr(FV2.Zero);
        Assert.Equal(1.0, D(n.Length), 6);
        var r = FV2.Right.Rotate(FV2.FromAngle(F.HalfPi));
        Assert.Equal(0.0, D(r.X), 5);
        Assert.Equal(1.0, D(r.Y), 5);
        Assert.Equal(FV2.Zero, FV2.Zero.NormalizedOr(FV2.Zero));
    }
}
