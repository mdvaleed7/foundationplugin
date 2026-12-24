using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Optimization;

namespace FoundationDesigner.Tests;

public sealed class DesignBasisSafetyTests
{
    private static Footing Trial(bool confirmed) => new()
    {
        LengthX = 3, WidthY = 3, Thickness = .55, ColumnLengthX = .45, ColumnWidthY = .45,
        ConcreteGrade = 25, SteelGrade = 500, ClearCover = .05, DepthOfFoundation = 1.5,
        SoilDensity = 18, GrossAllowableBearingCapacity = 200, IsGrossBearingCapacityConfirmed = confirmed
    };

    [Fact]
    public void UnconfirmedGrossBasisCannotPassBearingOrDesign()
    {
        var footing = Trial(false);
        var svc = new Reaction { LoadCombination = "Operating", CombinationType = LoadCombinationType.Service, Fz = 450 };
        var ult = new Reaction { LoadCombination = "ULS-01", CombinationType = LoadCombinationType.Ultimate, Fz = 675 };
        Assert.False(new BearingPressureCalculator().Calculate(svc, footing).IsSafe);
        Assert.Equal(CheckOutcome.NotChecked, new FootingDesignEvaluator().Evaluate(footing, [svc, ult], "test").OverallOutcome);
        Assert.Throws<ArgumentException>(() => new FootingSizer().SizeFooting([svc], footing));
    }

    [Fact]
    public void ArbitraryLabelsDoNotInferCombinationTypeOrSilentlySkipAnUntypedRow()
    {
        var footing = Trial(true);
        var svc = new Reaction { LoadCombination = "Operating", CombinationType = LoadCombinationType.Service, Fz = 450 };
        var ult = new Reaction { LoadCombination = "ULS-01", CombinationType = LoadCombinationType.Ultimate, Fz = 675 };
        var unknown = new Reaction { LoadCombination = "DL+0.9LL", Fz = 9999 };
        Assert.Equal(LoadCombinationType.Unknown, new LoadCombination("DL+0.9LL").Type);
        var evaluator = new FootingDesignEvaluator();
        Assert.Contains(evaluator.Evaluate(footing, [svc, ult], "test").Checks,
            c => c.LoadCase == "ULS-01");
        Assert.Equal(CheckOutcome.NotChecked, evaluator.Evaluate(footing, [svc, ult, unknown], "test").OverallOutcome);
        Assert.Throws<ArgumentException>(() => new FootingOptimizer().Optimize([svc, ult, unknown], footing, 1, 1));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    public void InvalidFootingGeometryCannotProduceACheckedResult(double length)
    {
        var footing = Trial(true);
        footing.LengthX = length;
        var typed = new Reaction { CombinationType = LoadCombinationType.Service, Fz = 450 };
        var evaluation = new FootingDesignEvaluator().Evaluate(footing, [typed], "test");
        Assert.Equal(CheckOutcome.Fail, evaluation.OverallOutcome);
        Assert.Empty(evaluation.Checks);
    }

    [Fact]
    public void GrossReferenceAndInvalidForceVectorCannotBeMistakenForAcceptance()
    {
        var footing = Trial(true);
        footing.GrossAllowableBearingCapacity = 80;
        // Independent: 450/9=50 kPa net structural reaction, plus 1.5*(25+18)/2=32.25.
        // An 80 kPa gross allowable fails against 82.25; comparing the 50 alone would pass.
        var service = new Reaction { LoadCombination = "Operating", CombinationType = LoadCombinationType.Service, Fz = 450 };
        var bearing = new BearingPressureCalculator().Calculate(service, footing);
        Assert.Equal(82.25, bearing.MaxPressure, 10);
        Assert.False(bearing.IsSafe);
        service.Mx = double.NaN;
        Assert.Throws<ArgumentException>(() => new BearingPressureCalculator().Calculate(service, footing));
        Assert.Equal(CheckOutcome.NotChecked, new FootingDesignEvaluator().Evaluate(footing, [service], "test").OverallOutcome);
    }
}
