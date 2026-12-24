using Xunit.Abstractions;

namespace FoundationDesigner.Tests.Qualification;

public sealed class SimplySupportedPlateExperimentTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(4, 4)]
    [InlineData(6, 4)]
    public void CentreDisplacementConvergesToIndependentNavierReference(double l, double b)
    {
        var input = new SimplySupportedPlateExperiment.System(l, b, .2, 25e6, .2, 10);
        double expected = NavierCentre(input, 201);
        Assert.InRange(Math.Abs(NavierCentre(input, 101) - expected), 0, 1e-10);
        var mesh = new[] { 8, 16, 32, 64 };
        var results = mesh.Select(n => SimplySupportedPlateExperiment.Solve(input, n)).ToArray();
        var errors = results.Select(x => Math.Abs(x.CentreDownM - expected)).ToArray();
        Assert.True(errors[0] > errors[1] && errors[1] > errors[2] && errors[2] > errors[3]);
        Assert.InRange(errors[3] / expected, 0, .00015);
        for (int i = 1; i < errors.Length; i++) Assert.InRange(errors[i] / errors[i - 1], .15, .40);
        for (int i = 0; i < results.Length; i++)
        {
            Assert.InRange(results[i].FirstResidual, 0, 5e-10);
            Assert.InRange(results[i].SecondResidual, 0, 5e-10);
            output.WriteLine($"{l} x {b} m: Navier={expected * 1000:F9} mm; cells={mesh[i]}; centre={results[i].CentreDownM * 1000:F9} mm; error={errors[i] / expected:P6}");
        }
    }

    [Fact]
    public void OutOfScopeThicknessAndNonConvergenceAreRejected()
    {
        var input = new SimplySupportedPlateExperiment.System(4, 4, .2, 25e6, .2, 10);
        Assert.Throws<InvalidOperationException>(() => SimplySupportedPlateExperiment.Solve(input, 16, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SimplySupportedPlateExperiment.Solve(input with { ThicknessM = .3 }, 16));
        Assert.Throws<ArgumentOutOfRangeException>(() => SimplySupportedPlateExperiment.Solve(input, 17));
    }

    // Continuous Navier series for uniform q, distinct from the discrete two-Poisson implementation.
    private static double NavierCentre(SimplySupportedPlateExperiment.System p, int oddLimit)
    {
        double sum = 0;
        for (int oddM = 1; oddM <= oddLimit; oddM += 2)
        for (int oddN = 1; oddN <= oddLimit; oddN += 2)
        {
            double sign = (oddM + oddN - 2) % 4 == 0 ? 1 : -1;
            double wave = Math.Pow(oddM / p.LengthM, 2) + Math.Pow(oddN / p.WidthM, 2);
            sum += sign / (oddM * oddN * wave * wave);
        }
        double d = p.ModulusKpa * Math.Pow(p.ThicknessM, 3) / (12 * (1 - p.Poisson * p.Poisson));
        return 16 * p.LoadKpa * sum / (Math.Pow(Math.PI, 6) * d);
    }
}
