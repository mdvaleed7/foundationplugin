using FoundationDesigner.Core.FiniteElement;

namespace FoundationDesigner.Tests;

public sealed class RigidFootingContactTests
{
    [Fact]
    public void CenteredCompressionIsUniformAcrossBothAxes()
    {
        var r = RigidFootingContact.Solve(new(3, 2, 600, 0, 0, 20000));
        Assert.Equal(RigidContactStatus.FullContact, r.Status);
        Assert.Equal(100, r.Sample(0, 0).PressureKpa, 10);
        Assert.Equal(100, r.Sample(-1.5, 1).PressureKpa, 10);
        Assert.Equal(.005, r.Sample(1.5, -1).DownwardDisplacementM, 10);
        Assert.Equal(0, r.VerticalResidualKn, 10);
    }

    [Fact]
    public void BiaxialCornersAndIndependentCompositeMidpointEquilibrium()
    {
        // From N/A=100, Ix=2, Iy=4.5, required moments (40,-30):
        // q=100+20*y+(20/3)*x.
        var r = RigidFootingContact.Solve(new(3, 2, 600, 40, -30, 20000));
        Assert.Equal(RigidContactStatus.FullContact, r.Status);
        Assert.Equal(70, r.Sample(-1.5, -1).PressureKpa, 10);
        Assert.Equal(90, r.Sample(1.5, -1).PressureKpa, 10);
        Assert.Equal(110, r.Sample(-1.5, 1).PressureKpa, 10);
        Assert.Equal(130, r.Sample(1.5, 1).PressureKpa, 10);
        Assert.Equal(.0065, r.Sample(1.5, 1).DownwardDisplacementM, 10);
        Assert.Equal(0, r.MomentXResidualKnM, 10);
        Assert.Equal(0, r.MomentYResidualKnM, 10);
        // Different integration scheme to the implementation's exact Gauss rule.
        const int n = 160;
        double v = 0, mx = 0, my = 0;
        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++)
        {
            double x = -1.5 + (i + .5) * 3 / n, y = -1 + (j + .5) * 2 / n;
            double f = r.Sample(x, y).PressureKpa * 6 / (n * n);
            v += f;
            mx += f * y;
            my -= f * x;
        }
        Assert.InRange(v, 600 - 1e-7, 600 + 1e-7);
        Assert.InRange(mx, 40 - .002, 40 + .002);
        Assert.InRange(my, -30 - .002, -30 + .002);
        // Reversing both moments reverses the pressure gradient without changing extrema.
        var reversed = RigidFootingContact.Solve(new(3, 2, 600, -40, 30, 20000));
        Assert.Equal(130, reversed.Sample(-1.5, -1).PressureKpa, 10);
        Assert.Equal(70, reversed.Sample(1.5, 1).PressureKpa, 10);
    }

    [Theory]
    [InlineData(200, 0)]
    [InlineData(240, -20)]
    public void ZeroOrTensileElasticEdgeRejectsFullContact(double mx, double trialMin)
    {
        var r = RigidFootingContact.Solve(new(3, 2, 600, mx, 0, 20000));
        Assert.Equal(RigidContactStatus.ContactLoss, r.Status);
        Assert.Equal(trialMin, r.TrialMinPressureKpa, 10);
        Assert.Throws<InvalidOperationException>(() => r.Sample(0, 0));
    }

    [Theory]
    [InlineData(double.NaN, 2, 600, 20000)]
    [InlineData(3, 0, 600, 20000)]
    [InlineData(3, 2, -5, 20000)]
    [InlineData(3, 2, 600, 0)]
    [InlineData(1e200, 1e200, 600, 20000)]
    public void ImplausibleStateDoesNotReturnPressure(double l, double b, double n, double ks)
    {
        var r = RigidFootingContact.Solve(new(l, b, n, 0, 0, ks));
        Assert.Equal(RigidContactStatus.InvalidInput, r.Status);
        Assert.Throws<InvalidOperationException>(() => r.Sample(0, 0));
    }
}
