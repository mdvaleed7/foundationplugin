using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.Models;

namespace OptiStruct.AutoVerify.Tests;

/// <summary>
/// G4: Human-Approved Engineering Benchmark Gate for FoundationDesigner.Core.
/// Enforces Trust Rule #3 &amp; #4: unapproved (DRAFT) benchmarks ALWAYS emit G4_BLOCKED_UNAPPROVED.
/// </summary>
[Trait("Gate", "G4")]
public sealed class ApprovedBenchmarkTests
{
    private readonly BearingPressureCalculator _bp = new();
    private readonly IS456Design _is456 = new();

    private sealed record BenchmarkSuite(
        [property: JsonPropertyName("schema_version")] string SchemaVersion,
        [property: JsonPropertyName("benchmarks")] BenchmarkCase[] Benchmarks);

    private sealed record BenchmarkCase(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("standard")] string Standard,
        [property: JsonPropertyName("edition")] string Edition,
        [property: JsonPropertyName("clause")] string Clause,
        [property: JsonPropertyName("units")] string Units,
        [property: JsonPropertyName("hand_calculation")] string HandCalculation,
        [property: JsonPropertyName("approval_status")] string ApprovalStatus,
        [property: JsonPropertyName("approved_by")] string ApprovedBy,
        [property: JsonPropertyName("approved_date_utc")] string ApprovedDateUtc,
        [property: JsonPropertyName("metric")] string Metric,
        [property: JsonPropertyName("expected_value")] double ExpectedValue,
        [property: JsonPropertyName("tolerance")] double Tolerance,
        [property: JsonPropertyName("tolerance_type")] string ToleranceType,
        [property: JsonPropertyName("inputs")] JsonElement Inputs);

    private static string LocateBenchmarkFile()
    {
        string? envOverride = Environment.GetEnvironmentVariable("OPTISTRUCT_BENCHMARK_FILE");
        if (!string.IsNullOrWhiteSpace(envOverride) && File.Exists(envOverride))
            return envOverride;

        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string candidate = Path.Combine(dir, "AutoVerify", "benchmarks", "foundation_designer_benchmarks.json");
            if (File.Exists(candidate)) return candidate;
            var parent = Directory.GetParent(dir);
            if (parent == null) break;
            dir = parent.FullName;
        }
        throw new FileNotFoundException("Could not locate AutoVerify/benchmarks/foundation_designer_benchmarks.json.");
    }

    private double EvaluateMetric(BenchmarkCase bm)
    {
        var inp = bm.Inputs;
        switch (bm.Metric)
        {
            case "bearing_q_max_kpa":
            case "bearing_q_min_kpa":
            {
                var f = new Footing
                {
                    Id = bm.Id,
                    LengthX = inp.GetProperty("length_x_m").GetDouble(),
                    WidthY = inp.GetProperty("width_y_m").GetDouble(),
                    Thickness = inp.GetProperty("thickness_m").GetDouble(),
                    DepthOfFoundation = inp.GetProperty("depth_of_foundation_m").GetDouble(),
                    ConcreteDensity = inp.GetProperty("concrete_density_kn_m3").GetDouble(),
                    SoilDensity = inp.GetProperty("soil_density_kn_m3").GetDouble(),
                    GrossAllowableBearingCapacity = inp.GetProperty("gross_sbc_kpa").GetDouble(),
                    IsGrossBearingCapacityConfirmed = true
                };
                var rx = new Reaction
                {
                    Node = bm.Id,
                    LoadCombination = "SLS",
                    CombinationType = LoadCombinationType.Service,
                    Fx = inp.GetProperty("fx_kn").GetDouble(),
                    Fy = inp.GetProperty("fy_kn").GetDouble(),
                    Fz = inp.GetProperty("fz_kn").GetDouble(),
                    Mx = inp.GetProperty("mx_knm").GetDouble(),
                    My = inp.GetProperty("my_knm").GetDouble()
                };
                var res = _bp.Calculate(rx, f);
                return bm.Metric == "bearing_q_max_kpa" ? res.MaxPressure : res.MinPressure;
            }

            case "is456_cantilever_mu_knm":
                return _is456.CalculateBendingMoment(
                    inp.GetProperty("q_factored_kpa").GetDouble(),
                    inp.GetProperty("length_m").GetDouble(),
                    inp.GetProperty("column_dim_m").GetDouble(),
                    inp.GetProperty("width_m").GetDouble());

            case "is456_required_ast_mm2":
                return _is456.CalculateRequiredAst(
                    inp.GetProperty("mu_knm").GetDouble(),
                    inp.GetProperty("width_m").GetDouble(),
                    inp.GetProperty("effective_depth_m").GetDouble(),
                    inp.GetProperty("fck_mpa").GetDouble(),
                    inp.GetProperty("fy_mpa").GetDouble());

            default:
                throw new NotSupportedException($"Unsupported benchmark metric '{bm.Metric}'.");
        }
    }

    [Fact]
    public void AllEngineeringBenchmarks_MustBeHumanApprovedAndWithinTolerance()
    {
        string path = LocateBenchmarkFile();
        var suite = JsonSerializer.Deserialize<BenchmarkSuite>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Benchmark suite deserialized to null.");
        Assert.NotEmpty(suite.Benchmarks);

        var unapproved = new List<string>();
        var failures = new List<string>();

        foreach (var bm in suite.Benchmarks)
        {
            Assert.False(string.IsNullOrWhiteSpace(bm.Standard), $"{bm.Id}: missing standard");
            Assert.False(string.IsNullOrWhiteSpace(bm.Edition), $"{bm.Id}: missing edition");
            Assert.False(string.IsNullOrWhiteSpace(bm.Clause), $"{bm.Id}: missing clause");
            Assert.False(string.IsNullOrWhiteSpace(bm.Units), $"{bm.Id}: missing units");
            Assert.False(string.IsNullOrWhiteSpace(bm.HandCalculation), $"{bm.Id}: missing hand_calculation");
            Assert.True(bm.Tolerance > 0 && double.IsFinite(bm.Tolerance), $"{bm.Id}: invalid tolerance");

            double actual = EvaluateMetric(bm);
            double diff = Math.Abs(actual - bm.ExpectedValue);
            double allowed = bm.ToleranceType.Equals("rel", StringComparison.OrdinalIgnoreCase)
                ? Math.Abs(bm.ExpectedValue) * bm.Tolerance
                : bm.Tolerance;

            if (!double.IsFinite(actual) || diff > allowed)
            {
                failures.Add(string.Format(CultureInfo.InvariantCulture,
                    "{0} ({1}): actual={2:G9}, expected={3:G9}, diff={4:G4} > allowed={5:G4} [{6}]",
                    bm.Id, bm.Title, actual, bm.ExpectedValue, diff, allowed, bm.Units));
            }

            if (!string.Equals(bm.ApprovalStatus, "APPROVED", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(bm.ApprovedBy) ||
                string.IsNullOrWhiteSpace(bm.ApprovedDateUtc))
            {
                unapproved.Add($"{bm.Id} ({bm.ApprovalStatus})");
            }
        }

        Assert.True(failures.Count == 0, "G4_NUMERICAL_FAIL:\n" + string.Join("\n", failures));
        Assert.True(unapproved.Count == 0,
            "G4_BLOCKED_UNAPPROVED: Human approval required before G4 can PASS. Unapproved: " +
            string.Join(", ", unapproved));
    }
}
