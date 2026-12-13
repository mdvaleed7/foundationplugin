using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.Models;

namespace FoundationDesigner.Tests;

public class BearingPressureTests
{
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
