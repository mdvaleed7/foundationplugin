using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using ETABSv1;
using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.Models;
using FoundationDesigner.ETABS;
using FoundationDesigner.ETABS24;

namespace OptiStruct.AutoVerify.LiveCsiRunner;

/// <summary>
/// G7 Live Licensed CSI ETABS 24 Verification Runner for Foundation Designer (Controls 5 &amp; 6).
/// Exercises real production BoundEtabs24ReactionReader + ReadOnlyReactionImporter + BearingPressureCalculator
/// strictly on verified disposable model copies with STA affinity, Before==After fingerprints, and COM cleanup.
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private static readonly string[] AllowedCopyTokens =
        ["mcp-copy", "disposable", "autoverify", "benchmark", "test-copy"];

    private sealed record ModelFingerprint(
        string ModelPath,
        string DiskSha256,
        string EtabsVersion,
        string Units,
        bool Locked,
        int PointCount,
        int FrameCount,
        int AreaCount,
        int LoadPatternCount,
        int FinishedCaseCount);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 2 || !string.Equals(args[0], "--etabs-pid", StringComparison.Ordinal) || !int.TryParse(args[1], out int pid))
        {
            Console.Error.WriteLine("Usage: OptiStruct.AutoVerify.LiveCsiRunner --etabs-pid <ETABS 24 PID>");
            return 2;
        }

        if (OperatingSystem.IsWindows() && Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            Console.Error.WriteLine($"FAIL COM-STA • Expected STA thread affinity, found {Thread.CurrentThread.GetApartmentState()}.");
            return 1;
        }

        cHelper? helper = null;
        cOAPI? app = null;
        cSapModel? model = null;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!string.Equals(process.ProcessName, "ETABS", StringComparison.OrdinalIgnoreCase) ||
                process.MainModule?.FileVersionInfo.ProductMajorPart != 24)
            {
                Console.Error.WriteLine($"FAIL ProcessIdentity • PID {pid} is not ETABS 24.");
                return 1;
            }

            helper = new Helper();
            app = helper.GetObjectProcess("CSI.ETABS.API.ETABSObject", pid)
                ?? throw new InvalidOperationException($"Unable to attach to ETABS 24 PID {pid}.");
            model = app.SapModel;

            string rawModelPath = model.GetModelFilename(true) ?? "";
            string fileName = Path.GetFileName(rawModelPath);
            if (!Array.Exists(AllowedCopyTokens, tok => rawModelPath.Contains(tok, StringComparison.OrdinalIgnoreCase)))
            {
                Console.Error.WriteLine($"REFUSED NonCopyModel • Refused live CSI execution against non-copy model '{fileName}' (Trust Rule #6 / Control 5).");
                return 3;
            }

            var before = CaptureFingerprint(model, out HashSet<string> finished);
            Console.WriteLine($"OK ModelIdentity • ETABS {before.EtabsVersion} PID {pid} • {fileName} • SHA256={before.DiskSha256[..Math.Min(12, before.DiskSha256.Length)]} • units={before.Units} • locked={before.Locked}");
            Console.WriteLine($"OK ThreadAffinity • ApartmentState={Thread.CurrentThread.GetApartmentState()}");

            if (!before.Locked)
                throw new InvalidOperationException("Disposable ETABS copy must be analyzed and locked before read-only G7 verification.");

            string[] supportJoints = FindUzRestrainedSupports(model);
            if (supportJoints.Length == 0)
                throw new InvalidOperationException("No vertically restrained (UZ) base support joints found in ETABS copy.");

            var reader = new BoundEtabs24ReactionReader(model, rawModelPath);
            var requests = DiscoverSelectedRequests(model, reader, finished);
            if (requests.Count == 0)
                throw new InvalidOperationException("No finished LinearStatic case or LinearAdditive combo is selected for output.");

            var sw = Stopwatch.StartNew();
            var importer = new ReadOnlyReactionImporter(reader);
            var imported = importer.Import(rawModelPath, supportJoints, requests);
            sw.Stop();

            string firstCase = requests[0].Name;
            double sumFz = imported.Reactions.Where(r => r.SourceDefinition.Name == firstCase).Sum(r => r.FzCompressionKn);
            double baseFz = ReadIndependentBaseReactionFz(model, firstCase, before.Units);
            double fzDiff = Math.Abs(sumFz - baseFz);
            if (fzDiff > Math.Max(0.05, 1e-4 * Math.Abs(baseFz)))
                throw new InvalidDataException($"Equilibrium mismatch: sum Fz({firstCase})={sumFz:F3} kN vs BaseReact={baseFz:F3} kN (diff={fzDiff:F3} kN).");

            // End-to-end verification into FoundationDesigner.Core.Calculations.BearingPressureCalculator
            var calc = new BearingPressureCalculator();
            var trialFooting = new Footing
            {
                Id = "G7_TRIAL",
                LengthX = 2.5,
                WidthY = 2.5,
                Thickness = 0.55,
                DepthOfFoundation = 1.5,
                ColumnLengthX = 0.45,
                ColumnWidthY = 0.45,
                ConcreteGrade = 25,
                SteelGrade = 500,
                ClearCover = 0.05,
                GrossAllowableBearingCapacity = 300,
                IsGrossBearingCapacityConfirmed = true,
                ConcreteDensity = 25,
                SoilDensity = 18
            };
            double maxCorePressureKpa = 0.0;
            foreach (var r in imported.Reactions)
            {
                var bp = calc.Calculate(r.ToFoundationReaction(), trialFooting);
                if (!double.IsFinite(bp.MaxPressure) || !double.IsFinite(bp.MinPressure))
                    throw new InvalidDataException($"Nonfinite BearingPressureCalculator output for joint '{r.Joint}'.");
                maxCorePressureKpa = Math.Max(maxCorePressureKpa, bp.MaxPressure);
            }

            var after = CaptureFingerprint(model, out _);
            if (before != after)
                throw new InvalidOperationException($"Unintended model state drift! Before={before} After={after}");

            Console.WriteLine($"OK ProductionAdapterEquilibrium • {supportJoints.Length} supports, {imported.Reactions.Count} vectors via BoundEtabs24ReactionReader; sum Fz({firstCase})={sumFz:F2} kN vs BaseReact={baseFz:F2} kN (diff={fzDiff:F4} kN)");
            Console.WriteLine($"OK EndToEndCoreScreening • BearingPressureCalculator evaluated {imported.Reactions.Count} live vectors (max q={maxCorePressureKpa:F2} kPa)");
            Console.WriteLine($"OK ZeroCollateralMutation • Before==After fingerprint verified (Pts={after.PointCount}, Frames={after.FrameCount}, Areas={after.AreaCount}, Patterns={after.LoadPatternCount}, Finished={after.FinishedCaseCount})");
            Console.WriteLine($"OK Performance • extraction_ms={sw.Elapsed.TotalMilliseconds:F2}");

            string? telPath = Environment.GetEnvironmentVariable("OPTISTRUCT_CSI_TELEMETRY_OUT");
            if (!string.IsNullOrWhiteSpace(telPath))
            {
                string? dir = Path.GetDirectoryName(telPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var payload = new
                {
                    pid,
                    etabs_version = before.EtabsVersion,
                    model_file = fileName,
                    model_sha256 = before.DiskSha256,
                    units = before.Units,
                    locked = before.Locked,
                    sta_thread_verified = true,
                    before_after_fingerprint_equal = true,
                    point_count = after.PointCount,
                    frame_count = after.FrameCount,
                    area_count = after.AreaCount,
                    load_pattern_count = after.LoadPatternCount,
                    finished_case_count = after.FinishedCaseCount,
                    supports_count = supportJoints.Length,
                    reaction_vectors_count = imported.Reactions.Count,
                    verified_case = firstCase,
                    sum_fz_kn = Math.Round(sumFz, 4),
                    base_react_fz_kn = Math.Round(baseFz, 4),
                    fz_diff_kn = Math.Round(fzDiff, 6),
                    max_core_bearing_kpa = Math.Round(maxCorePressureKpa, 3),
                    extraction_ms = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                    com_released = true
                };
                File.WriteAllText(telPath, JsonSerializer.Serialize(payload, IndentedJson));
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FAIL LiveCsiRunner • {ex.Message}");
            return 1;
        }
        finally
        {
            ReleaseCom(model);
            ReleaseCom(app);
            ReleaseCom(helper);
        }
    }

    private static string[] FindUzRestrainedSupports(cSapModel model)
    {
        int n = 0; string[] names = [];
        if (model.PointObj.GetNameList(ref n, ref names) != 0 || n <= 0 || names?.Length != n)
            return [];
        var list = new List<string>();
        foreach (string pt in names)
        {
            bool[] r = [];
            if (model.PointObj.GetRestraint(pt, ref r) == 0 && r is { Length: 6 } && r[2])
                list.Add(pt);
        }
        return list.OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }

    private static List<EtabsResultRequest> DiscoverSelectedRequests(cSapModel model, BoundEtabs24ReactionReader reader, HashSet<string> finished)
    {
        var reqs = new List<EtabsResultRequest>();
        int n = 0; string[] names = [];
        if (model.LoadCases.GetNameList(ref n, ref names) == 0 && n > 0 && names?.Length == n)
        {
            foreach (string c in names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                if (!finished.Contains(c)) continue;
                var candidate = new EtabsResultRequest(c, EtabsResultKind.LinearStaticCase, LoadCombinationType.Service);
                if (reader.IsFinishedLinearSourceSelected(candidate))
                    reqs.Add(candidate);
                if (reqs.Count >= 4) break;
            }
        }
        n = 0; names = [];
        if (reqs.Count < 4 && model.RespCombo.GetNameList(ref n, ref names) == 0 && n > 0 && names?.Length == n)
        {
            foreach (string combo in names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var candidate = new EtabsResultRequest(combo, EtabsResultKind.LinearAdditiveCombination, LoadCombinationType.Ultimate);
                if (reader.IsFinishedLinearSourceSelected(candidate))
                    reqs.Add(candidate);
                if (reqs.Count >= 4) break;
            }
        }
        return reqs;
    }

    private static double ReadIndependentBaseReactionFz(cSapModel model, string caseName, string units)
    {
        int n = 0;
        string[] cases = [], stepTypes = [];
        double[] steps = [], fx = [], fy = [], fz = [], mx = [], my = [], mz = [];
        double gx = 0, gy = 0, gz = 0;
        int rc = model.Results.BaseReact(ref n, ref cases, ref stepTypes, ref steps,
            ref fx, ref fy, ref fz, ref mx, ref my, ref mz, ref gx, ref gy, ref gz);
        if (rc != 0 || n <= 0 || cases?.Length != n || fz?.Length != n)
            throw new InvalidOperationException($"ETABS Results.BaseReact failed (code {rc}).");

        double forceToKn = units.StartsWith("N_", StringComparison.Ordinal) ? 0.001 : 1.0;
        for (int i = 0; i < n; i++)
        {
            if (string.Equals(cases[i], caseName, StringComparison.Ordinal))
                return fz[i] * forceToKn;
        }
        throw new InvalidOperationException($"Case '{caseName}' not returned by ETABS Results.BaseReact.");
    }

    private static ModelFingerprint CaptureFingerprint(cSapModel model, out HashSet<string> finished)
    {
        string path = model.GetModelFilename(true) ?? "";
        string sha = ComputeDiskSha256(path);
        string ver = ""; double numVer = 0;
        if (model.GetVersion(ref ver, ref numVer) != 0) ver = "Unknown";
        string units = model.GetPresentUnits().ToString();
        bool locked = model.GetModelIsLocked();

        int pts = 0, frames = 0, areas = 0, pats = 0;
        string[] tmp = [];
        if (model.PointObj.GetNameList(ref pts, ref tmp) != 0) pts = -1;
        if (model.FrameObj.GetNameList(ref frames, ref tmp) != 0) frames = -1;
        if (model.AreaObj.GetNameList(ref areas, ref tmp) != 0) areas = -1;
        if (model.LoadPatterns.GetNameList(ref pats, ref tmp) != 0) pats = -1;

        int nCase = 0; string[] caseNames = []; int[] statuses = [];
        finished = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (model.Analyze.GetCaseStatus(ref nCase, ref caseNames, ref statuses) == 0 &&
            nCase > 0 && caseNames?.Length == nCase && statuses?.Length == nCase)
        {
            for (int i = 0; i < nCase; i++)
                if (statuses[i] == 4) finished.Add(caseNames[i]);
        }
        return new ModelFingerprint(path, sha, ver, units, locked, pts, frames, areas, pats, finished.Count);
    }

    private static string ComputeDiskSha256(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return "UNAVAILABLE";
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }
        catch (IOException)
        {
            return "LOCKED_ON_DISK";
        }
    }

    private static void ReleaseCom(object? obj)
    {
        try
        {
            if (obj != null && OperatingSystem.IsWindows() && Marshal.IsComObject(obj))
                Marshal.FinalReleaseComObject(obj);
        }
        catch (COMException)
        {
            // Best-effort COM RCW cleanup
        }
    }
}
