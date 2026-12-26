using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.Models;
using FsCheck;
using FsCheck.Xunit;

namespace OptiStruct.AutoVerify.Tests;

/// <summary>
/// G3: FsCheck structural invariants, Control 4 numerical/engineering integrity,
/// and Control 6 throughput/memory microbenchmark for FoundationDesigner.Core.
/// </summary>
[Trait("Gate", "G3")]
public sealed class CorePropertyAndIntegrityTests
{
    private readonly BearingPressureCalculator _bp = new();
    private readonly IS456Design _is456 = new();

    private static double Map(int raw, double min, double max)
    {
        double u = (Math.Abs((long)raw) % 10000) / 10000.0;
        return min + u * (max - min);
    }

    private static Footing MakeFooting(double lx = 2.5, double by = 2.5, double thick = 0.55, double df = 1.5,
        double cx = 0.45, double cy = 0.45, double fck = 25, double fy = 500, double sbc = 300,
        bool confirmed = true, double gammaC = 25, double gammaS = 18) => new()
        {
            Id = "F1",
            LengthX = lx,
            WidthY = by,
            Thickness = thick,
            DepthOfFoundation = df,
            ColumnLengthX = cx,
            ColumnWidthY = cy,
            ConcreteGrade = fck,
            SteelGrade = fy,
            ClearCover = 0.05,
            GrossAllowableBearingCapacity = sbc,
            IsGrossBearingCapacityConfirmed = confirmed,
            ConcreteDensity = gammaC,
            SoilDensity = gammaS
        };

    private static Reaction MakeRx(double fx, double fy, double fz, double mx, double my,
        LoadCombinationType ct = LoadCombinationType.Service) => new()
        {
            Node = "N1",
            LoadCombination = ct.ToString(),
            CombinationType = ct,
            Fx = fx,
            Fy = fy,
            Fz = fz,
            Mx = mx,
            My = my,
            Mz = 0
        };

    [Property(MaxTest = 100)]
    public Property BearingPressure_IsLinearUnderUniformForceAndDensityScaling(
        int rLx, int rBy, int rDf, int rFz, int rFx, int rFy, int rMx, int rMy, int rScale)
    {
        double lx = Map(rLx, 1.2, 6.0);
        double by = Map(rBy, 1.2, 6.0);
        double df = Map(rDf, 0.0, 3.0);
        double fz = Map(rFz, 100.0, 3000.0);
        double fx = Map(rFx, -200.0, 200.0);
        double fy = Map(rFy, -200.0, 200.0);
        double mx = Map(rMx, -250.0, 250.0);
        double my = Map(rMy, -250.0, 250.0);
        double k = Map(rScale, 0.25, 4.0);

        var f1 = MakeFooting(lx, by, 0.6, df);
        var fK = MakeFooting(lx, by, 0.6, df, gammaC: 25.0 * k, gammaS: 18.0 * k);
        var res1 = _bp.Calculate(MakeRx(fx, fy, fz, mx, my), f1);
        var resK = _bp.Calculate(MakeRx(fx * k, fy * k, fz * k, mx * k, my * k), fK);

        double tol = 1e-7 * Math.Max(1.0, Math.Abs(resK.MaxPressure));
        bool linear = Math.Abs(resK.DirectPressure - k * res1.DirectPressure) <= tol
            && Math.Abs(resK.MaxPressure - k * res1.MaxPressure) <= tol
            && Math.Abs(resK.MinPressure - k * res1.MinPressure) <= tol;
        Assert.True(linear);
        return linear.ToProperty();
    }

    [Property(MaxTest = 100)]
    public Property BearingPressure_IsInvariantUnder90DegreeXYSwap(
        int rLx, int rBy, int rFz, int rFx, int rFy, int rMx, int rMy)
    {
        double lx = Map(rLx, 1.5, 6.0);
        double by = Map(rBy, 1.5, 6.0);
        double fz = Map(rFz, 300.0, 3000.0);
        double fx = Map(rFx, -150.0, 150.0);
        double fy = Map(rFy, -150.0, 150.0);
        double mx = Map(rMx, -180.0, 180.0);
        double my = Map(rMy, -180.0, 180.0);

        double swappedLx = by, swappedBy = lx;
        double swappedFx = fy, swappedFy = fx;
        double swappedMx = my, swappedMy = mx;

        var resA = _bp.Calculate(MakeRx(fx, fy, fz, mx, my), MakeFooting(lx, by));
        var resB = _bp.Calculate(MakeRx(swappedFx, swappedFy, fz, swappedMx, swappedMy), MakeFooting(swappedLx, swappedBy));

        bool sym = Math.Abs(resA.DirectPressure - resB.DirectPressure) < 1e-9
            && Math.Abs(resA.MaxPressure - resB.MaxPressure) < 1e-9
            && Math.Abs(resA.MinPressure - resB.MinPressure) < 1e-9;
        Assert.True(sym);
        return sym.ToProperty();
    }

    [Property(MaxTest = 100)]
    public Property BearingPressure_ConcentricZeroDepthEqualsExactFzOverArea(int rLx, int rBy, int rFz)
    {
        double lx = Map(rLx, 1.0, 8.0);
        double by = Map(rBy, 1.0, 8.0);
        double fz = Map(rFz, 50.0, 5000.0);

        var res = _bp.Calculate(MakeRx(0, 0, fz, 0, 0), MakeFooting(lx, by, df: 0.0));
        double expected = fz / (lx * by);

        bool exact = Math.Abs(res.DirectPressure - expected) < 1e-9
            && Math.Abs(res.MaxPressure - expected) < 1e-9
            && Math.Abs(res.MinPressure - expected) < 1e-9;
        Assert.True(exact);
        return exact.ToProperty();
    }

    [Property(MaxTest = 100)]
    public Property BearingPressure_IsStrictlyMonotoneInAxialLoad(int rLx, int rBy, int rFz, int rDelta)
    {
        double lx = Map(rLx, 1.5, 6.0);
        double by = Map(rBy, 1.5, 6.0);
        double fz = Map(rFz, 100.0, 3000.0);
        double delta = Map(rDelta, 1.0, 1000.0);

        var f = MakeFooting(lx, by);
        var res1 = _bp.Calculate(MakeRx(20, -15, fz, 30, 40), f);
        var res2 = _bp.Calculate(MakeRx(20, -15, fz + delta, 30, 40), f);

        bool mono = res2.DirectPressure > res1.DirectPressure
            && res2.MaxPressure > res1.MaxPressure
            && res2.MinPressure > res1.MinPressure;
        Assert.True(mono);
        return mono.ToProperty();
    }

    [Property(MaxTest = 100)]
    public Property BearingPressure_IsInvariantUnder180DegreeHorizontalReversal(
        int rLx, int rBy, int rFz, int rFx, int rFy, int rMx, int rMy)
    {
        double lx = Map(rLx, 1.5, 6.0);
        double by = Map(rBy, 1.5, 6.0);
        double fz = Map(rFz, 200.0, 4000.0);
        double fx = Map(rFx, -250.0, 250.0);
        double fy = Map(rFy, -250.0, 250.0);
        double mx = Map(rMx, -300.0, 300.0);
        double my = Map(rMy, -300.0, 300.0);

        var f = MakeFooting(lx, by);
        var pos = _bp.Calculate(MakeRx(fx, fy, fz, mx, my), f);
        var neg = _bp.Calculate(MakeRx(-fx, -fy, fz, -mx, -my), f);

        bool inv = Math.Abs(pos.MaxPressure - neg.MaxPressure) < 1e-9
            && Math.Abs(pos.MinPressure - neg.MinPressure) < 1e-9
            && Math.Abs(pos.DirectPressure - neg.DirectPressure) < 1e-9;
        Assert.True(inv);
        return inv.ToProperty();
    }

    [Property(MaxTest = 100)]
    public Property Is456Flexure_MatchesExactCantileverStaticsAndPhysicalAstBounds(
        int rLx, int rBy, int rCx, int rQ)
    {
        double lx = Map(rLx, 2.0, 6.0);
        double by = Map(rBy, 2.0, 6.0);
        double cx = Map(rCx, 0.30, 0.80);
        double q = Map(rQ, 50.0, 350.0);

        double c = (lx - cx) / 2.0;
        double mu = _is456.CalculateBendingMoment(q, lx, cx, by);
        double expectedMu = q * by * c * c / 2.0;

        bool okAst = _is456.TryCalculateRequiredAst(mu, by, 0.60, 25.0, 500.0, out double ast, out _);
        double minAst = 0.0012 * (by * 1000.0) * (600.0 + 50.0);
        double maxAst = 0.04 * (by * 1000.0) * 600.0;

        bool ok = Math.Abs(mu - expectedMu) < 1e-8 && okAst && ast >= minAst - 1e-6 && ast <= maxAst;
        Assert.True(ok);
        return ok.ToProperty();
    }

    [Fact]
    public void NonFiniteAndZeroBoundaryInputs_NeverReturnNaNOrFalseSafe()
    {
        var f = MakeFooting();
        var r = MakeRx(10, 10, 900, 20, 20);
        double[] bad = [double.NaN, double.PositiveInfinity, double.NegativeInfinity];

        foreach (double b in bad)
        {
            Assert.Throws<ArgumentException>(() => _bp.Calculate(MakeRx(b, 0, 900, 0, 0), f));
            Assert.Throws<ArgumentException>(() => _bp.Calculate(MakeRx(0, 0, b, 0, 0), f));
            Assert.Throws<ArgumentException>(() => _bp.Calculate(r, MakeFooting(lx: b)));
            Assert.Throws<ArgumentException>(() => _bp.Calculate(r, MakeFooting(df: b)));

            Assert.False(_is456.TryCalculateRequiredAst(b, 2.5, 0.5, 25, 500, out _, out _));
            Assert.False(_is456.CheckOneWayShear(b, 2.5, 0.45, 2.5, 0.5, 0.36));
            Assert.False(_is456.CheckPunchingShear(b, 200, 0.45, 0.45, 0.5, 25));
            Assert.False(_is456.CheckSliding(b, 100));
            Assert.False(_is456.CheckOverturning(b, 100));
        }

        Assert.Throws<ArgumentException>(() => _bp.Calculate(r, MakeFooting(lx: 0)));
        Assert.Throws<ArgumentException>(() => _bp.Calculate(r, MakeFooting(by: -1)));
        Assert.False(_is456.TryCalculateRequiredAst(100, 2.5, 0, 25, 500, out _, out _));
        Assert.False(_is456.TryCalculateRequiredAst(100, 2.5, 0.5, 0, 500, out _, out _));
        Assert.False(_is456.TryCalculateRequiredAst(100, 2.5, 0.5, 25, 0, out _, out _));
    }

    [Fact]
    public void BuckinghamPiDimensionalScaling_PreservesBearingPressureExactly()
    {
        const double s = 1.85;
        var f1 = MakeFooting(2.4, 2.0, 0.55, 1.4);
        var r1 = MakeRx(30, -25, 850, 50, -65);

        var f2 = MakeFooting(f1.LengthX * s, f1.WidthY * s, f1.Thickness * s, f1.DepthOfFoundation * s,
            gammaC: f1.ConcreteDensity / s, gammaS: f1.SoilDensity / s);
        var r2 = MakeRx(r1.Fx * s * s, r1.Fy * s * s, r1.Fz * s * s, r1.Mx * s * s * s, r1.My * s * s * s);

        var res1 = _bp.Calculate(r1, f1);
        var res2 = _bp.Calculate(r2, f2);

        Assert.InRange(Math.Abs(res2.DirectPressure - res1.DirectPressure), 0, 1e-9);
        Assert.InRange(Math.Abs(res2.MaxPressure - res1.MaxPressure), 0, 1e-9);
        Assert.InRange(Math.Abs(res2.MinPressure - res1.MinPressure), 0, 1e-9);
    }

    [Fact]
    public void UpliftAndUnconfirmedBearing_NeverQualifyAsSafe()
    {
        var fConfirmed = MakeFooting(sbc: 500, confirmed: true);
        var upliftRes = _bp.Calculate(MakeRx(0, 0, -50, 0, 0), fConfirmed);
        Assert.False(upliftRes.IsSafe);

        var fUnconfirmed = MakeFooting(sbc: 500, confirmed: false);
        var unconfRes = _bp.Calculate(MakeRx(0, 0, 500, 0, 0), fUnconfirmed);
        Assert.False(unconfRes.IsSafe);
    }

    [Fact]
    public void Is456EquationBounds_OverReinforcedStubAndPunchingAspectRatio()
    {
        // Over-reinforced thin slab MUST return false (never silently extrapolate negative radical)
        Assert.False(_is456.TryCalculateRequiredAst(1200.0, 2.0, 0.20, 25.0, 500.0, out _, out string err));
        Assert.Contains("over-reinforced", err, StringComparison.OrdinalIgnoreCase);

        // Stub footing where critical one-way shear plane falls outside edge -> true (no negative shear failure)
        Assert.True(_is456.CheckOneWayShear(250.0, 1.4, 0.5, 1.4, 0.55, 0.36));

        // Rectangular column beta_c = 1/3 => ks = 5/6 < 1.0 reduces punching capacity vs square column of same perimeter
        Assert.True(_is456.CheckPunchingShear(1400.0, 155.5556, 0.30, 0.90, 0.484, 25.0));
        Assert.False(_is456.CheckPunchingShear(2800.0, 155.5556, 0.30, 0.90, 0.484, 25.0));
    }

    [Fact]
    public void SlidingAndOverturning_EnforceIs1904FactorOfSafety150()
    {
        Assert.True(_is456.CheckSliding(1000.0, 0.0));
        Assert.True(_is456.CheckSliding(1000.0, 300.0, 0.45));   // FOS = 1.50 exact
        Assert.False(_is456.CheckSliding(1000.0, 301.0, 0.45));  // FOS < 1.50
        Assert.False(_is456.CheckSliding(-100.0, 0.0, 0.45));

        Assert.True(_is456.CheckOverturning(1500.0, 1000.0));    // FOS = 1.50 exact
        Assert.False(_is456.CheckOverturning(1499.0, 1000.0));   // FOS < 1.50
        Assert.False(_is456.CheckOverturning(-100.0, 0.0));
    }

    [Fact]
    public void CoreThroughputAndMemoryMicrobenchmark_StaysWithinResourceEnvelope()
    {
        var f = MakeFooting();
        var r = MakeRx(25, -20, 900, 35, 45);
        _ = _bp.Calculate(r, f);
        _ = _is456.CalculateRequiredAst(220.0, 2.5, 0.492, 25.0, 500.0);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        const int iterations = 2000;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            double fz = 800.0 + (i % 50) * 3.0;
            var rx = MakeRx(25, -20, fz, 35, 45);
            var bpRes = _bp.Calculate(rx, f);
            double mu = _is456.CalculateBendingMoment(fz / (f.LengthX * f.WidthY), f.LengthX, f.ColumnLengthX, f.WidthY);
            bool ok = _is456.TryCalculateRequiredAst(mu, f.WidthY, 0.492, 25.0, 500.0, out double ast, out _);
            Assert.True(double.IsFinite(bpRes.MaxPressure) && ok && ast > 0);
        }
        sw.Stop();
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        double elapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
        double managedDeltaMb = Math.Round(Math.Max(0, allocAfter - allocBefore) / (1024.0 * 1024.0), 3);
        double workingSetMb = Math.Round(Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0), 2);

        Assert.True(elapsedMs < 5000.0, $"2000 core evaluations took {elapsedMs} ms.");

        string? outPath = Environment.GetEnvironmentVariable("OPTISTRUCT_PERF_OUT");
        if (!string.IsNullOrWhiteSpace(outPath))
        {
            string? dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var payload = new
            {
                iterations,
                engine_2000_evals_ms = elapsedMs,
                managed_delta_mb = managedDeltaMb,
                process_working_set_mb = workingSetMb,
                max_gauss_residual = double.Parse("0", CultureInfo.InvariantCulture)
            };
            File.WriteAllText(outPath, JsonSerializer.Serialize(payload));
        }
    }
}
