using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.FiniteElement;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Optimization;
using FoundationDesigner.Core.Selection;
using FoundationDesigner.Drawing;
using FoundationDesigner.ETABS;
using FoundationDesigner.Reporting;

namespace FoundationDesigner.UI.ViewModels
{
    public sealed class WinklerNodeRow
    {
        public int Node { get; init; }
        public double PositionM { get; init; }
        public double DeflectionMm { get; init; }
        public double SoilPressureKpa { get; init; }
        public double BendingMomentKnM { get; init; }
        public double ShearForceKn { get; init; }
    }

    public partial class MainViewModel : ObservableObject
    {
        private readonly FootingSizer _sizer = new();
        private readonly FootingOptimizer _optimizer = new();
        private readonly FootingDesignEvaluator _evaluator = new();
        private readonly FEEngine _feEngine = new();
        private readonly FoundationSelectionEngine _selector = new();
        private readonly EtabsService _demoService = new();

        public event EventHandler? EvaluationUpdated;

        [ObservableProperty]
        private string _windowTitle = "OptiStruct Foundation Designer (IS 456:2000 & IS 1904:1986) | Offline Manual / Demo Mode";

        [ObservableProperty]
        private string _dataOriginBanner = "MANUAL / DEMO INPUT — No live ETABS COM connection active";

        [ObservableProperty]
        private string _footingId = "F1";

        [ObservableProperty]
        private double _lengthX = 2.40;

        [ObservableProperty]
        private double _widthY = 2.40;

        [ObservableProperty]
        private double _thickness = 0.50;

        [ObservableProperty]
        private double _depthOfFoundation = 1.50;

        [ObservableProperty]
        private double _clearCoverMm = 50.0;

        [ObservableProperty]
        private double _columnLengthX = 0.45;

        [ObservableProperty]
        private double _columnWidthY = 0.45;

        [ObservableProperty]
        private double _concreteGrade = 25.0;

        [ObservableProperty]
        private double _steelGrade = 500.0;

        [ObservableProperty]
        private double _grossAllowableSbc = 200.0;

        [ObservableProperty]
        private bool _isGrossBearingCapacityConfirmed;

        partial void OnGrossAllowableSbcChanged(double value)
        {
            IsGrossBearingCapacityConfirmed = false;
            LatestEvaluation = null;
            OverallStatusText = "NOT CHECKED";
        }

        partial void OnIsGrossBearingCapacityConfirmedChanged(bool value)
        {
            LatestEvaluation = null;
            OverallStatusText = "NOT CHECKED";
        }

        [ObservableProperty]
        private double _soilDensity = 18.0;

        [ObservableProperty]
        private double _concreteUnitCost = 6500.0;

        [ObservableProperty]
        private double _steelUnitCost = 72.0;

        [ObservableProperty]
        private bool _forceSquare = false;

        [ObservableProperty]
        private double _subgradeModulusKnM3 = 20000.0;

        [ObservableProperty]
        private int _winklerDivisions = 16;

        [ObservableProperty]
        private string _statusMessage = "Ready. Edit geometry or reactions, then run Check / Auto-Size / Optimize.";

        [ObservableProperty]
        private string _overallStatusText = "NOT CHECKED";

        [ObservableProperty]
        private string _governingSummaryText = "—";

        [ObservableProperty]
        private string _reinforcementSummaryText = string.Empty;

        [ObservableProperty]
        private string _winklerSummaryText = string.Empty;

        [ObservableProperty]
        private Reaction? _selectedReaction;

        [ObservableProperty]
        private FootingEvaluationResult? _latestEvaluation;

        [ObservableProperty]
        private WinklerStripResult? _latestWinklerResult;

        public ObservableCollection<Reaction> Reactions { get; } = new();
        public ObservableCollection<EngineeringCheckItem> Checks { get; } = new();
        public ObservableCollection<string> Warnings { get; } = new();
        public ObservableCollection<string> Limitations { get; } = new();
        public ObservableCollection<WinklerNodeRow> WinklerRows { get; } = new();

        public MainViewModel()
        {
            LoadDemoReactions();
            RunFullCheck();
        }

        public Footing BuildFootingModel() => new()
        {
            Id = string.IsNullOrWhiteSpace(FootingId) ? "F1" : FootingId.Trim(),
            LengthX = LengthX,
            WidthY = WidthY,
            Thickness = Thickness,
            ColumnLengthX = ColumnLengthX,
            ColumnWidthY = ColumnWidthY,
            ConcreteGrade = ConcreteGrade,
            SteelGrade = SteelGrade,
            ClearCover = ClearCoverMm / 1000.0,
            GrossAllowableBearingCapacity = GrossAllowableSbc,
            IsGrossBearingCapacityConfirmed = IsGrossBearingCapacityConfirmed,
            SoilDensity = SoilDensity,
            ConcreteDensity = 25.0,
            DepthOfFoundation = DepthOfFoundation
        };

        public FoundationDecision BuildFoundationDecision(Footing footing)
        {
            var col = new Column
            {
                Node = "C1",
                X = 0,
                Y = 0,
                LengthX = footing.ColumnLengthX,
                WidthY = footing.ColumnWidthY,
                Reactions = Reactions.ToList()
            };
            return _selector.SelectFoundationSystem(new List<Column> { col });
        }

        [RelayCommand]
        private void LoadDemoReactions()
        {
            _demoService.Connect();
            DataOriginBanner = _demoService.DataOrigin;
            Reactions.Clear();
            Reactions.Add(new Reaction { Node = "C1", LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 850, Fx = 15, Fy = 10, Mx = 35, My = 45 });
            Reactions.Add(new Reaction { Node = "C1", LoadCombination = "1.5(DL+LL)", CombinationType = LoadCombinationType.Ultimate, Fz = 1275, Fx = 22.5, Fy = 15, Mx = 52.5, My = 67.5 });
            Reactions.Add(new Reaction { Node = "C1", LoadCombination = "1.2(DL+LL+EQX)", CombinationType = LoadCombinationType.Ultimate, Fz = 1020, Fx = 55, Fy = 12, Mx = 42, My = 110 });
            StatusMessage = "Loaded sample demo reactions (offline mock provider; verify against actual ETABS export before design).";
            RunFullCheck();
        }

        [RelayCommand]
        private void AddReactionRow()
        {
            Reactions.Add(new Reaction { Node = "C1", LoadCombination = "1.5(DL+LL)", CombinationType = LoadCombinationType.Ultimate, Fz = 1000, Fx = 0, Fy = 0, Mx = 0, My = 0 });
            DataOriginBanner = "MANUAL USER INPUT — Reactions modified by user";
            StatusMessage = "Added reaction row. Re-run check to update results.";
        }

        [RelayCommand]
        private void RemoveSelectedReaction()
        {
            if (SelectedReaction != null && Reactions.Contains(SelectedReaction))
            {
                Reactions.Remove(SelectedReaction);
                DataOriginBanner = "MANUAL USER INPUT — Reactions modified by user";
                StatusMessage = "Removed selected reaction row.";
            }
        }

        [RelayCommand]
        private void AutoSizeFooting()
        {
            try
            {
                if (Reactions.Any(r => !r.HasExplicitCombinationType))
                    throw new ArgumentException("Classify every load combination as Service or Ultimate first.");
                var serviceList = Reactions.Where(r => r.CombinationType == LoadCombinationType.Service).ToList();
                var baseFooting = BuildFootingModel();
                var sized = _sizer.SizeFooting(serviceList, baseFooting, ForceSquare);
                LengthX = Math.Round(sized.LengthX, 3);
                WidthY = Math.Round(sized.WidthY, 3);
                StatusMessage = $"Auto-sized for service SBC: Lx = {LengthX:F2} m, Wy = {WidthY:F2} m (D = {Thickness:F2} m).";
                RunFullCheck();
            }
            catch (Exception ex)
            {
                StatusMessage = $"Auto-size failed: {ex.Message}";
            }
        }

        [RelayCommand]
        private void OptimizeFooting()
        {
            try
            {
                var baseFooting = BuildFootingModel();
                var opt = _optimizer.Optimize(Reactions.ToList(), baseFooting, ConcreteUnitCost, SteelUnitCost);
                LengthX = Math.Round(opt.LengthX, 3);
                WidthY = Math.Round(opt.WidthY, 3);
                Thickness = Math.Round(opt.Thickness, 3);
                StatusMessage = $"Cost-optimized size: {LengthX:F2} x {WidthY:F2} x {Thickness:F2} m.";
                RunFullCheck();
            }
            catch (Exception ex)
            {
                StatusMessage = $"Optimization failed: {ex.Message}";
            }
        }

        [RelayCommand]
        private void RunFullCheck()
        {
            try
            {
                var footing = BuildFootingModel();
                var eval = _evaluator.Evaluate(footing, Reactions.ToList(), DataOriginBanner);
                LatestEvaluation = eval;

                Checks.Clear();
                foreach (var c in eval.Checks) Checks.Add(c);
                Warnings.Clear();
                foreach (var w in eval.Warnings) Warnings.Add(w);
                Limitations.Clear();
                foreach (var l in eval.Limitations) Limitations.Add(l);

                OverallStatusText = eval.OverallOutcome switch
                {
                    CheckOutcome.Pass => "PASS",
                    CheckOutcome.Fail => "FAIL",
                    CheckOutcome.NotApplicable => "N/A",
                    _ => "NOT CHECKED"
                };

                GoverningSummaryText = $"Max UR: {eval.MaxUtilization:F2} | Governing: {eval.GoverningCheck}";

                double estCost = eval.ConcreteVolumeM3 * ConcreteUnitCost + eval.EstimatedSteelKg * SteelUnitCost;
                ReinforcementSummaryText =
                    $"Effective Depths: dX = {eval.EffectiveDepthXMm:F0} mm, dY = {eval.EffectiveDepthYMm:F0} mm\n" +
                    $"X-Direction (parallel to Lx = {footing.LengthX:F2} m): Mu = {eval.GoverningMomentXKnM:F1} kN·m | Ast,req = {eval.RequiredAstXMm2:F0} mm² | {eval.RebarCalloutX}\n" +
                    $"Y-Direction (parallel to Wy = {footing.WidthY:F2} m): Mu = {eval.GoverningMomentYKnM:F1} kN·m | Ast,req = {eval.RequiredAstYMm2:F0} mm² | {eval.RebarCalloutY}\n" +
                    $"Service Bearing ({eval.GoverningServiceCase}): p_min = {eval.GoverningServiceMinPressureKpa:F1} kPa, p_avg = {eval.GoverningServiceAvgPressureKpa:F1} kPa, p_max = {eval.GoverningServiceMaxPressureKpa:F1} kPa (SBC = {footing.GrossAllowableBearingCapacity:F1} kPa)\n" +
                    $"Quantities: Concrete = {eval.ConcreteVolumeM3:F2} m³ | Est. Bottom Steel = {eval.EstimatedSteelKg:F1} kg | Est. Cost = {estCost:N0}";

                RunWinklerStripInternal(footing);
                StatusMessage = $"Evaluated at {eval.EvaluatedUtc:HH:mm:ss} UTC — Overall: {OverallStatusText} (Max UR {eval.MaxUtilization:F2}).";
                EvaluationUpdated?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Evaluation error: {ex.Message}";
            }
        }

        private void RunWinklerStripInternal(Footing footing)
        {
            WinklerRows.Clear();
            LatestWinklerResult = null;
            if (footing.LengthX <= 0 || footing.WidthY <= 0 || footing.Thickness <= 0 || SubgradeModulusKnM3 <= 0)
            {
                WinklerSummaryText = "Winkler strip skipped: positive geometry and subgrade modulus required.";
                return;
            }

            var svc = Reactions.Where(r => r.CombinationType == LoadCombinationType.Service && r.IsCompressive)
                               .OrderByDescending(r => r.Fz)
                               .FirstOrDefault();
            if (svc == null)
            {
                WinklerSummaryText = "Winkler strip skipped: no compressive service reaction available.";
                return;
            }

            int divs = Math.Clamp(WinklerDivisions, 4, 64);
            if (divs % 2 != 0) divs++;
            int nNodes = divs + 1;
            var loads = new double[nNodes];
            loads[divs / 2] = svc.Fz;

            double ecKpa = 5000.0 * Math.Sqrt(Math.Max(footing.ConcreteGrade, 15.0)) * 1000.0; // IS 456 Cl. 6.2.3.1 Ec = 5000*sqrt(fck) MPa -> kPa
            var res = _feEngine.SolveWinklerBeamStrip(footing.LengthX, footing.WidthY, footing.Thickness, ecKpa, SubgradeModulusKnM3, loads);
            LatestWinklerResult = res;

            for (int i = 0; i < nNodes; i++)
            {
                WinklerRows.Add(new WinklerNodeRow
                {
                    Node = i + 1,
                    PositionM = Math.Round(res.NodePositionsM[i], 3),
                    DeflectionMm = Math.Round(res.DisplacementsM[i] * 1000.0, 3),
                    SoilPressureKpa = Math.Round(res.SoilPressuresKpa[i], 2),
                    BendingMomentKnM = Math.Round(res.BendingMomentsKnM[i], 2),
                    ShearForceKn = Math.Round(res.ShearForcesKn[i], 2)
                });
            }

            double maxDeflMm = res.DisplacementsM.Max() * 1000.0;
            double maxQ = res.SoilPressuresKpa.Max();
            double maxM = res.BendingMomentsKnM.Max(Math.Abs);
            WinklerSummaryText =
                $"1D Euler-Bernoulli Strip ({svc.LoadCombination}, P = {svc.Fz:F1} kN, Ec = {ecKpa / 1e6:F2} GPa, ks = {SubgradeModulusKnM3:F0} kN/m³) | " +
                $"Max Settlement = {maxDeflMm:F2} mm | Peak Pressure = {maxQ:F1} kPa | Peak |M| = {maxM:F1} kN·m | " +
                $"Equilibrium Error |P - R| = {res.EquilibriumErrorKn:E2} kN";
        }

        public void ExportDxf(string filePath)
        {
            var footing = BuildFootingModel();
            var decision = BuildFoundationDecision(footing);
            var evaluation = _evaluator.Evaluate(footing, Reactions.ToList(), DataOriginBanner);
            new DrawingGenerator().GeneratePlan(decision, footing, filePath, evaluation);
            StatusMessage = $"Exported DXF plan to {filePath}";
        }

        public void ExportPdf(string filePath)
        {
            var footing = BuildFootingModel();
            var decision = BuildFoundationDecision(footing);
            var evaluation = _evaluator.Evaluate(footing, Reactions.ToList(), DataOriginBanner);
            new ReportGenerator().GenerateReport(footing, decision, filePath, evaluation);
            StatusMessage = $"Exported PDF calculation report to {filePath}";
        }
    }
}
