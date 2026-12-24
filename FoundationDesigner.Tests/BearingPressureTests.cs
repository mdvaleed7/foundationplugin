using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Optimization;
using FoundationDesigner.Core.Selection;

namespace FoundationDesigner.Tests;

public class BearingPressureTests
{
    [Theory]
    [InlineData(-150, -5, true)]
    [InlineData(-120, 0, false)]
    [InlineData(-60, 10, false)]
    [InlineData(60, 30, false)]
    public void SignedResultant(double fz, double pressure, bool uplift)
    {
        // 6 m2, 0.5 m each of concrete and soil: 75 + 45 = 120 kN.
        var footing = new Footing { LengthX = 3, WidthY = 2, DepthOfFoundation = 1,
            SoilDensity = 15, ConcreteDensity = 25, IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 100 };
        var result = new BearingPressureCalculator().Calculate(new Reaction { Fz = fz }, footing);
        Assert.Equal(pressure, result.MinPressure, 8);
        Assert.Equal(pressure, result.MaxPressure, 8);
        Assert.Equal(uplift, result.HasUplift);
        Assert.Equal(pressure < 0, result.HasTension);
        Assert.Equal(fz > 0, result.IsSafe);
    }

    [Fact]
    public void UpliftCannotBeSizedAsCompression()
    {
        var reactions = new List<Reaction> { new() { Fz = 600, CombinationType = LoadCombinationType.Service }, new() { Fz = -100, CombinationType = LoadCombinationType.Service } };
        var footing = new Footing { IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 150 };
        Assert.Throws<ArgumentException>(() => new FootingSizer().SizeFooting(reactions, footing));
        Assert.Throws<ArgumentException>(() => new FootingOptimizer().Optimize(reactions, footing, 1, 1));
        var columns = new List<Column> { new() { Reactions = reactions } };
        Assert.Throws<ArgumentException>(() => new AdvancedFootingOptimizer().OptimizeCombined(columns, footing, 1, 1));
        Assert.Equal(FoundationType.Unknown, new FoundationSelectionEngine().SelectFoundationSystem(columns).SelectedType);
    }

    [Fact]
    public void FailedSearchDoesNotReturnUncheckedDimensions()
    {
        // Estimated overburden alone is 20 kPa, greater than the 15 kPa input.
        var footing = new Footing { DepthOfFoundation = 1, SoilDensity = 15, IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 15 };
        var reactions = new List<Reaction> { new() { Fz = 600, CombinationType = LoadCombinationType.Service } };
        Assert.Throws<InvalidOperationException>(() => new FootingSizer().SizeFooting(reactions, footing));
    }

    [Fact]
    public void CompressiveResultantWithEdgeTensionRequiresReview()
    {
        // 600 / 6 = 100 kPa; Mx = 240 kN m over Zx = 2 m3 gives +/-120 kPa.
        var footing = new Footing { LengthX = 3, WidthY = 2, IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 300 };
        var result = new BearingPressureCalculator().Calculate(new Reaction { Fz = 600, Mx = 240 }, footing);
        Assert.Equal(-20, result.MinPressure, 8);
        Assert.Equal(220, result.MaxPressure, 8);
        Assert.True(result.HasTension);
        Assert.False(result.HasUplift);
        Assert.False(result.IsSafe);
    }

    [Fact]
    public void CenteredCompression_WithoutOverburden_GivesUniformPressure()
    {
        var footing = new Footing { LengthX = 3, WidthY = 2, DepthOfFoundation = 0 };
        var result = new BearingPressureCalculator().Calculate(new Reaction { Fz = 600 }, footing);
        // 600 kN / (3 m x 2 m) = 100 kPa. This does not test uplift.
        Assert.Equal(100.0, result.MinPressure, 8);
        Assert.Equal(100.0, result.MaxPressure, 8);
    }
}
