using System;
using System.Collections.Generic;
using System.Linq;
using FoundationDesigner.Core.Models;

namespace FoundationDesigner.Core.Calculations
{
    public enum CheckOutcome
    {
        Pass,
        Fail,
        NotApplicable,
        NotChecked
    }

    public sealed class EngineeringCheckItem
    {
        public string Name { get; init; } = string.Empty;
        public string Clause { get; init; } = string.Empty;
        public string LoadCase { get; init; } = string.Empty;
        public string DemandDisplay { get; init; } = string.Empty;
        public string CapacityDisplay { get; init; } = string.Empty;
        public double Utilization { get; init; }
        public CheckOutcome Outcome { get; init; }
        public string Notes { get; init; } = string.Empty;
    }

    public sealed class FootingEvaluationResult
    {
        public Footing Footing { get; init; } = new();
        public DateTime EvaluatedUtc { get; init; } = DateTime.UtcNow;
        public string DesignStandard { get; init; } = "IS 456:2000 (LSM) & IS 1904:1986";
        public string DataOrigin { get; init; } = "Manual / Verified Input";
        public double GoverningServiceMaxPressureKpa { get; init; }
        public double GoverningServiceMinPressureKpa { get; init; }
        public double GoverningServiceAvgPressureKpa { get; init; }
        public string GoverningServiceCase { get; init; } = string.Empty;
        public double EffectiveDepthXMm { get; init; }
        public double EffectiveDepthYMm { get; init; }
        public double GoverningMomentXKnM { get; init; }
        public double GoverningMomentYKnM { get; init; }
        public double RequiredAstXMm2 { get; init; }
        public double RequiredAstYMm2 { get; init; }
        public string RebarCalloutX { get; init; } = string.Empty;
        public string RebarCalloutY { get; init; } = string.Empty;
        public double ProvidedAstXMm2 { get; init; }
        public double ProvidedAstYMm2 { get; init; }
        public double ConcreteVolumeM3 { get; init; }
        public double EstimatedSteelKg { get; init; }
        public double MaxUtilization { get; init; }
        public string GoverningCheck { get; init; } = string.Empty;
        public CheckOutcome OverallOutcome { get; init; }
        public List<EngineeringCheckItem> Checks { get; init; } = new();
        public List<string> Warnings { get; init; } = new();
        public List<string> Limitations { get; init; } = new();
    }

    /// <summary>
    /// Transparent IS 456:2000 &amp; IS 1904:1986 isolated footing evaluator producing
    /// traceable demand, capacity, utilization ratios, rebar callouts, and PASS/FAIL/NA flags.
    /// </summary>
    public class FootingDesignEvaluator
    {
        private readonly BearingPressureCalculator _bearing = new();
        private readonly IS456Design _is456 = new();

        /// <summary>IS 456:2000 Table 19 analytical formula for design shear strength tau_c (MPa).</summary>
        public static double CalculateTauC(double ptPercent, double fck)
        {
            if (!double.IsFinite(fck) || fck <= 0) return 0;
            double pt = Math.Clamp(ptPercent, 0.15, 3.0);
            double beta = Math.Max(0.8 * fck / (6.89 * pt), 1.0);
            double tc = 0.85 * Math.Sqrt(0.8 * fck) * (Math.Sqrt(1.0 + 5.0 * beta) - 1.0) / (6.0 * beta);
            return Math.Min(tc, CalculateTauCMax(fck));
        }

        /// <summary>IS 456:2000 Table 20 maximum shear stress tau_c,max (MPa).</summary>
        public static double CalculateTauCMax(double fck)
        {
            if (fck <= 15) return 2.5;
            if (fck <= 20) return 2.8;
            if (fck <= 25) return 3.1;
            if (fck <= 30) return 3.5;
            if (fck <= 35) return 3.7;
            return 4.0;
        }

        public static (string Callout, double ProvidedMm2) SelectBarsForWidth(double requiredTotalMm2, double widthM, int barDiaMm = 12)
        {
            double widthMm = Math.Max(widthM * 1000.0, 100.0);
            double barArea = Math.PI * barDiaMm * barDiaMm / 4.0;
            double reqPerM = requiredTotalMm2 / Math.Max(widthM, 0.1);
            int[] spacings = { 300, 250, 225, 200, 175, 150, 125, 100, 75 };
            foreach (int sp in spacings)
            {
                double provPerM = barArea * (1000.0 / sp);
                if (provPerM >= reqPerM - 1e-6)
                {
                    int nBars = (int)Math.Ceiling((widthMm - 100.0) / sp) + 1;
                    return ($"T{barDiaMm} @ {sp} mm c/c ({nBars} bars)", provPerM * widthM);
                }
            }
            // Fall back to 16 mm bars if 12 mm @ 75 mm is insufficient
            if (barDiaMm < 16) return SelectBarsForWidth(requiredTotalMm2, widthM, 16);
            if (barDiaMm < 20) return SelectBarsForWidth(requiredTotalMm2, widthM, 20);
            double fallbackProv = barArea * (1000.0 / 75.0) * widthM;
            return ($"T{barDiaMm} @ 75 mm c/c (REVIEW)", fallbackProv);
        }

        public FootingEvaluationResult Evaluate(Footing footing, List<Reaction> allReactions, string dataOrigin = "Manual / Verified Input")
        {
            var checks = new List<EngineeringCheckItem>();
            var warnings = new List<string>();
            var limitations = new List<string>
            {
                "Assumes rigid footing with linear elastic soil pressure distribution under full base contact.",
                "Partial-contact uplift, settlement, differential settlement, and seismic liquefaction are not checked automatically.",
                "Development length, dowel bearing (IS 456 Cl. 34.4), and central-band distribution (Cl. 34.3.1) require independent detailing verification.",
                "Overburden weight uses average density approximation ((gamma_c + gamma_s)/2) * Df."
            };

            static bool Positive(double value) => double.IsFinite(value) && value > 0;
            static bool Nonnegative(double value) => double.IsFinite(value) && value >= 0;
            if (!Positive(footing.LengthX) || !Positive(footing.WidthY) || !Positive(footing.Thickness) ||
                !Positive(footing.ColumnLengthX) || !Positive(footing.ColumnWidthY) ||
                footing.ColumnLengthX >= footing.LengthX || footing.ColumnWidthY >= footing.WidthY ||
                !Positive(footing.ConcreteGrade) || !Positive(footing.SteelGrade) ||
                !Positive(footing.GrossAllowableBearingCapacity) || !Nonnegative(footing.ClearCover) ||
                !Nonnegative(footing.DepthOfFoundation) || !Nonnegative(footing.SoilDensity) ||
                !Positive(footing.ConcreteDensity))
            {
                return new FootingEvaluationResult
                {
                    Footing = footing,
                    DataOrigin = dataOrigin,
                    OverallOutcome = CheckOutcome.Fail,
                    GoverningCheck = "Invalid geometry/material inputs",
                    Warnings = new List<string> { "Check finite geometry, positive footing projections, material grades, cover, densities and gross SBC." },
                    Limitations = limitations
                };
            }

            if (!footing.IsGrossBearingCapacityConfirmed || allReactions.Any(r => !r.HasExplicitCombinationType || !r.IsFiniteVector))
            {
                return new FootingEvaluationResult
                {
                    Footing = footing, DataOrigin = dataOrigin,
                    OverallOutcome = CheckOutcome.NotChecked,
                    GoverningCheck = "Unconfirmed design inputs",
                    Warnings = new List<string>
                    {
                        "Confirm a gross allowable bearing pressure and assign every reaction Service or Ultimate explicitly. Net pressure is not supported; all reaction components must be finite."
                    },
                    Limitations = limitations
                };
            }

            if (footing.Thickness < 0.15)
                warnings.Add($"Footing thickness {footing.Thickness * 1000:F0} mm is below IS 456 Cl. 34.1.2 minimum edge thickness (150 mm).");

            var serviceReactions = allReactions.Where(r => r.CombinationType == LoadCombinationType.Service).ToList();
            var ultimateReactions = allReactions.Where(r => r.CombinationType == LoadCombinationType.Ultimate).ToList();

            if (allReactions.Any(r => !r.IsCompressive))
            {
                warnings.Add("One or more reactions contain zero or upward (uplift) Fz; automatic compression-only design is NOT permitted.");
            }

            // ── 1. Service Bearing Pressure & Contact Check ──────────────────
            double maxSvcP = double.MinValue;
            double minSvcP = double.MaxValue;
            double avgSvcP = 0;
            string govSvcCase = "N/A";
            bool anyTension = false;
            bool anyUplift = false;

            if (serviceReactions.Count == 0)
            {
                checks.Add(new EngineeringCheckItem
                {
                    Name = "Service Bearing Pressure",
                    Clause = "IS 1904:1986",
                    LoadCase = "None",
                    DemandDisplay = "—",
                    CapacityDisplay = $"{footing.GrossAllowableBearingCapacity:F1} kPa",
                    Utilization = 0,
                    Outcome = CheckOutcome.NotChecked,
                    Notes = "No service load combinations supplied."
                });
                warnings.Add("No service load combinations provided; bearing pressure not checked.");
            }
            else
            {
                foreach (var s in serviceReactions)
                {
                    var bp = _bearing.Calculate(s, footing);
                    if (bp.MaxPressure > maxSvcP)
                    {
                        maxSvcP = bp.MaxPressure;
                        minSvcP = bp.MinPressure;
                        avgSvcP = bp.AveragePressure;
                        govSvcCase = s.LoadCombination;
                    }
                    if (bp.HasTension) anyTension = true;
                    if (bp.HasUplift || !s.IsCompressive) anyUplift = true;
                }

                double sbcUtil = maxSvcP / footing.GrossAllowableBearingCapacity;
                bool sbcPass = !anyUplift && !anyTension && sbcUtil <= 1.0;
                checks.Add(new EngineeringCheckItem
                {
                    Name = "Service Bearing Pressure (Max)",
                    Clause = "IS 1904:1986",
                    LoadCase = govSvcCase,
                    DemandDisplay = $"{maxSvcP:F1} kPa",
                    CapacityDisplay = $"{footing.GrossAllowableBearingCapacity:F1} kPa",
                    Utilization = Math.Max(0, sbcUtil),
                    Outcome = sbcPass ? CheckOutcome.Pass : CheckOutcome.Fail,
                    Notes = anyUplift ? "Net uplift/upward action present." : anyTension ? $"Edge tension (p_min = {minSvcP:F1} kPa < 0)." : $"Full contact (p_min = {minSvcP:F1} kPa)."
                });

                // Stability checks (Sliding & Overturning per IS 1904)
                double worstSlideUtil = 0;
                string worstSlideCase = "N/A";
                bool hasHorizontalShear = false;
                double worstOtUtil = 0;
                string worstOtCase = "N/A";
                bool hasOverturning = false;
                double area = footing.LengthX * footing.WidthY;
                double selfWt = area * footing.DepthOfFoundation * ((footing.ConcreteDensity + footing.SoilDensity) / 2.0);

                foreach (var s in serviceReactions)
                {
                    double totalV = s.Fz + selfWt;
                    double hShear = Math.Sqrt(s.Fx * s.Fx + s.Fy * s.Fy);
                    if (hShear > 1e-6)
                    {
                        hasHorizontalShear = true;
                        double resist = Math.Max(0, totalV * 0.5);
                        double fos = resist > 0 ? resist / hShear : 0;
                        double util = fos > 0 ? 1.5 / fos : 9.99;
                        if (util > worstSlideUtil) { worstSlideUtil = util; worstSlideCase = s.LoadCombination; }
                    }

                    double otX = Math.Abs(s.Mx) + Math.Abs(s.Fy * footing.DepthOfFoundation);
                    double otY = Math.Abs(s.My) + Math.Abs(s.Fx * footing.DepthOfFoundation);
                    double stabX = Math.Max(0, totalV) * (footing.WidthY / 2.0);
                    double stabY = Math.Max(0, totalV) * (footing.LengthX / 2.0);
                    if (otX > 1e-6)
                    {
                        hasOverturning = true;
                        double fos = stabX > 0 ? stabX / otX : 0;
                        double util = fos > 0 ? 1.5 / fos : 9.99;
                        if (util > worstOtUtil) { worstOtUtil = util; worstOtCase = s.LoadCombination; }
                    }
                    if (otY > 1e-6)
                    {
                        hasOverturning = true;
                        double fos = stabY > 0 ? stabY / otY : 0;
                        double util = fos > 0 ? 1.5 / fos : 9.99;
                        if (util > worstOtUtil) { worstOtUtil = util; worstOtCase = s.LoadCombination; }
                    }
                }

                checks.Add(new EngineeringCheckItem
                {
                    Name = "Sliding Stability (mu = 0.50)",
                    Clause = "IS 1904:1986 (FOS >= 1.5)",
                    LoadCase = hasHorizontalShear ? worstSlideCase : "N/A",
                    DemandDisplay = hasHorizontalShear ? $"FOS = {(worstSlideUtil > 0 ? 1.5 / worstSlideUtil : 0):F2}" : "H = 0 kN",
                    CapacityDisplay = "FOS >= 1.50",
                    Utilization = hasHorizontalShear ? worstSlideUtil : 0,
                    Outcome = !hasHorizontalShear ? CheckOutcome.NotApplicable : (worstSlideUtil <= 1.0 ? CheckOutcome.Pass : CheckOutcome.Fail),
                    Notes = hasHorizontalShear ? "Resultant shear sqrt(Fx^2 + Fy^2)." : "No horizontal base shear applied."
                });

                checks.Add(new EngineeringCheckItem
                {
                    Name = "Overturning Stability",
                    Clause = "IS 1904:1986 (FOS >= 1.5)",
                    LoadCase = hasOverturning ? worstOtCase : "N/A",
                    DemandDisplay = hasOverturning ? $"FOS = {(worstOtUtil > 0 ? 1.5 / worstOtUtil : 0):F2}" : "M = 0 kN-m",
                    CapacityDisplay = "FOS >= 1.50",
                    Utilization = hasOverturning ? worstOtUtil : 0,
                    Outcome = !hasOverturning ? CheckOutcome.NotApplicable : (worstOtUtil <= 1.0 ? CheckOutcome.Pass : CheckOutcome.Fail),
                    Notes = hasOverturning ? "Checked about both X and Y base edges." : "No overturning moment applied."
                });
            }

            // ── 2. Ultimate Structural Checks (IS 456:2000) ──────────────────
            double dX = footing.Thickness - footing.ClearCover - 0.008; // bottom layer (16mm/2)
            double dY = footing.Thickness - footing.ClearCover - 0.024; // orthogonal layer
            double dAvg = 0.5 * (dX + dY);

            double govMx = 0, govMy = 0, reqAstX = 0, reqAstY = 0;
            double worstFlexXUtil = 0, worstFlexYUtil = 0;
            double worstOneWayXUtil = 0, worstOneWayYUtil = 0;
            double worstPunchUtil = 0;
            string govFlexXCase = "N/A", govFlexYCase = "N/A", govOwXCase = "N/A", govOwYCase = "N/A", govPunchCase = "N/A";
            double govTauOwX = 0, govTcOwX = 0, govTauOwY = 0, govTcOwY = 0, govTauPunch = 0, govTcPunch = 0;
            double muLimX = 0, muLimY = 0;
            bool overReinfX = false, overReinfY = false;

            if (ultimateReactions.Count == 0 || dY <= 0)
            {
                checks.Add(new EngineeringCheckItem
                {
                    Name = "Ultimate Flexure & Shear Checks",
                    Clause = "IS 456:2000 Cl. 34 & Annex G",
                    LoadCase = "None",
                    DemandDisplay = "—",
                    CapacityDisplay = "—",
                    Utilization = 0,
                    Outcome = dY <= 0 ? CheckOutcome.Fail : CheckOutcome.NotChecked,
                    Notes = dY <= 0 ? "Thickness too small for clear cover and two bar layers." : "No ultimate load combinations supplied."
                });
                if (ultimateReactions.Count == 0) warnings.Add("No ultimate load combinations supplied; flexure, one-way shear, and punching shear were NOT CHECKED.");
            }
            else
            {
                double area = footing.LengthX * footing.WidthY;
                double zx = (footing.LengthX * Math.Pow(footing.WidthY, 2)) / 6.0;
                double zy = (footing.WidthY * Math.Pow(footing.LengthX, 2)) / 6.0;
                double xumaxD = footing.SteelGrade <= 250 ? 0.53 : footing.SteelGrade <= 415 ? 0.48 : footing.SteelGrade <= 500 ? 0.46 : 700.0 / (1100.0 + 0.87 * footing.SteelGrade);
                muLimX = 0.36 * xumaxD * (1.0 - 0.42 * xumaxD) * footing.ConcreteGrade * (footing.WidthY * 1000.0) * Math.Pow(dX * 1000.0, 2) / 1e6;
                muLimY = 0.36 * xumaxD * (1.0 - 0.42 * xumaxD) * footing.ConcreteGrade * (footing.LengthX * 1000.0) * Math.Pow(dY * 1000.0, 2) / 1e6;

                foreach (var u in ultimateReactions)
                {
                    if (!u.IsCompressive) continue;
                    double qNetAvg = u.Fz / area;
                    double totMx = Math.Abs(u.Mx) + Math.Abs(u.Fy * footing.DepthOfFoundation);
                    double totMy = Math.Abs(u.My) + Math.Abs(u.Fx * footing.DepthOfFoundation);
                    double qNetMax = qNetAvg + totMx / zx + totMy / zy;

                    // Flexure X (cantilever along LengthX, width WidthY)
                    double muX = _is456.CalculateBendingMoment(qNetMax, footing.LengthX, footing.ColumnLengthX, footing.WidthY);
                    if (!_is456.TryCalculateRequiredAst(muX, footing.WidthY, dX, footing.ConcreteGrade, footing.SteelGrade, out double astX, out _))
                    {
                        overReinfX = true;
                        astX = 0;
                    }
                    double utilFx = muLimX > 0 ? muX / muLimX : 9.99;
                    if (utilFx >= worstFlexXUtil) { worstFlexXUtil = utilFx; govMx = muX; govFlexXCase = u.LoadCombination; }
                    reqAstX = Math.Max(reqAstX, astX);

                    // Flexure Y (cantilever along WidthY, width LengthX)
                    double muY = _is456.CalculateBendingMoment(qNetMax, footing.WidthY, footing.ColumnWidthY, footing.LengthX);
                    if (!_is456.TryCalculateRequiredAst(muY, footing.LengthX, dY, footing.ConcreteGrade, footing.SteelGrade, out double astY, out _))
                    {
                        overReinfY = true;
                        astY = 0;
                    }
                    double utilFy = muLimY > 0 ? muY / muLimY : 9.99;
                    if (utilFy >= worstFlexYUtil) { worstFlexYUtil = utilFy; govMy = muY; govFlexYCase = u.LoadCombination; }
                    reqAstY = Math.Max(reqAstY, astY);

                    // One-way shear X (at dX from column face)
                    double ptX = astX > 0 ? 100.0 * astX / (footing.WidthY * 1000.0 * dX * 1000.0) : 0.15;
                    double tcX = CalculateTauC(ptX, footing.ConcreteGrade);
                    double shearLenX = Math.Max(0.0, (footing.LengthX - footing.ColumnLengthX) / 2.0 - dX);
                    double vuX = qNetMax * footing.WidthY * shearLenX;
                    double tauX = (vuX * 1000.0) / (footing.WidthY * 1000.0 * dX * 1000.0);
                    double utilOwX = tcX > 0 ? tauX / tcX : 9.99;
                    if (utilOwX >= worstOneWayXUtil) { worstOneWayXUtil = utilOwX; govTauOwX = tauX; govTcOwX = tcX; govOwXCase = u.LoadCombination; }

                    // One-way shear Y (at dY from column face)
                    double ptY = astY > 0 ? 100.0 * astY / (footing.LengthX * 1000.0 * dY * 1000.0) : 0.15;
                    double tcY = CalculateTauC(ptY, footing.ConcreteGrade);
                    double shearLenY = Math.Max(0.0, (footing.WidthY - footing.ColumnWidthY) / 2.0 - dY);
                    double vuY = qNetMax * footing.LengthX * shearLenY;
                    double tauY = (vuY * 1000.0) / (footing.LengthX * 1000.0 * dY * 1000.0);
                    double utilOwY = tcY > 0 ? tauY / tcY : 9.99;
                    if (utilOwY >= worstOneWayYUtil) { worstOneWayYUtil = utilOwY; govTauOwY = tauY; govTcOwY = tcY; govOwYCase = u.LoadCombination; }

                    // Two-way punching shear at dAvg/2 using net average factored upward pressure
                    double pX = footing.ColumnLengthX + dAvg;
                    double pY = footing.ColumnWidthY + dAvg;
                    double perim = 2.0 * (pX + pY);
                    double pArea = pX * pY;
                    double vp = Math.Max(0.0, u.Fz - qNetAvg * pArea);
                    double tauP = (vp * 1000.0) / (perim * 1000.0 * dAvg * 1000.0);
                    double betaC = Math.Min(footing.ColumnLengthX, footing.ColumnWidthY) / Math.Max(footing.ColumnLengthX, footing.ColumnWidthY);
                    double ks = Math.Min(1.0, 0.5 + betaC);
                    double tcP = ks * 0.25 * Math.Sqrt(footing.ConcreteGrade);
                    double utilP = tcP > 0 ? tauP / tcP : 9.99;
                    if (utilP >= worstPunchUtil) { worstPunchUtil = utilP; govTauPunch = tauP; govTcPunch = tcP; govPunchCase = u.LoadCombination; }
                }

                checks.Add(new EngineeringCheckItem
                {
                    Name = "Flexural Capacity (X-Direction)",
                    Clause = "IS 456:2000 Cl. 34.2.3 & Annex G",
                    LoadCase = govFlexXCase,
                    DemandDisplay = $"{govMx:F1} kN-m",
                    CapacityDisplay = $"Mu,lim = {muLimX:F1} kN-m",
                    Utilization = worstFlexXUtil,
                    Outcome = (!overReinfX && worstFlexXUtil <= 1.0) ? CheckOutcome.Pass : CheckOutcome.Fail,
                    Notes = overReinfX ? "Over-reinforced; increase footing thickness." : $"Ast,req = {reqAstX:F0} mm² (d = {dX * 1000:F0} mm)."
                });
                checks.Add(new EngineeringCheckItem
                {
                    Name = "Flexural Capacity (Y-Direction)",
                    Clause = "IS 456:2000 Cl. 34.2.3 & Annex G",
                    LoadCase = govFlexYCase,
                    DemandDisplay = $"{govMy:F1} kN-m",
                    CapacityDisplay = $"Mu,lim = {muLimY:F1} kN-m",
                    Utilization = worstFlexYUtil,
                    Outcome = (!overReinfY && worstFlexYUtil <= 1.0) ? CheckOutcome.Pass : CheckOutcome.Fail,
                    Notes = overReinfY ? "Over-reinforced; increase footing thickness." : $"Ast,req = {reqAstY:F0} mm² (d = {dY * 1000:F0} mm)."
                });
                checks.Add(new EngineeringCheckItem
                {
                    Name = "One-Way Shear (X-Direction at d)",
                    Clause = "IS 456:2000 Cl. 34.2.4.1(a) & Table 19",
                    LoadCase = govOwXCase,
                    DemandDisplay = $"{govTauOwX:F3} MPa",
                    CapacityDisplay = $"{govTcOwX:F3} MPa",
                    Utilization = worstOneWayXUtil,
                    Outcome = worstOneWayXUtil <= 1.0 ? CheckOutcome.Pass : CheckOutcome.Fail,
                    Notes = "Critical section at distance d from column face."
                });
                checks.Add(new EngineeringCheckItem
                {
                    Name = "One-Way Shear (Y-Direction at d)",
                    Clause = "IS 456:2000 Cl. 34.2.4.1(a) & Table 19",
                    LoadCase = govOwYCase,
                    DemandDisplay = $"{govTauOwY:F3} MPa",
                    CapacityDisplay = $"{govTcOwY:F3} MPa",
                    Utilization = worstOneWayYUtil,
                    Outcome = worstOneWayYUtil <= 1.0 ? CheckOutcome.Pass : CheckOutcome.Fail,
                    Notes = "Critical section at distance d from column face."
                });
                checks.Add(new EngineeringCheckItem
                {
                    Name = "Two-Way Punching Shear (at d/2)",
                    Clause = "IS 456:2000 Cl. 31.6.3.1",
                    LoadCase = govPunchCase,
                    DemandDisplay = $"{govTauPunch:F3} MPa",
                    CapacityDisplay = $"{govTcPunch:F3} MPa",
                    Utilization = worstPunchUtil,
                    Outcome = worstPunchUtil <= 1.0 ? CheckOutcome.Pass : CheckOutcome.Fail,
                    Notes = "Uses net average factored soil relief inside (c1+d)(c2+d) and beta_c = short/long."
                });
            }

            var (calloutX, provX) = reqAstX > 0 ? SelectBarsForWidth(reqAstX, footing.WidthY) : ("Not calculated", 0.0);
            var (calloutY, provY) = reqAstY > 0 ? SelectBarsForWidth(reqAstY, footing.LengthX) : ("Not calculated", 0.0);

            double concreteVol = footing.LengthX * footing.WidthY * footing.Thickness;
            double steelKg = ((provX * footing.LengthX + provY * footing.WidthY) / 1e6) * 7850.0;

            bool anyFail = checks.Any(c => c.Outcome == CheckOutcome.Fail) || allReactions.Any(r => !r.IsCompressive);
            bool anyNotChecked = checks.Any(c => c.Outcome == CheckOutcome.NotChecked);
            var activeChecks = checks.Where(c => c.Outcome is CheckOutcome.Pass or CheckOutcome.Fail).ToList();
            var governing = activeChecks.OrderByDescending(c => c.Utilization).FirstOrDefault();

            return new FootingEvaluationResult
            {
                Footing = footing,
                DataOrigin = dataOrigin,
                GoverningServiceMaxPressureKpa = maxSvcP == double.MinValue ? 0 : maxSvcP,
                GoverningServiceMinPressureKpa = minSvcP == double.MaxValue ? 0 : minSvcP,
                GoverningServiceAvgPressureKpa = avgSvcP,
                GoverningServiceCase = govSvcCase,
                EffectiveDepthXMm = dX * 1000.0,
                EffectiveDepthYMm = dY * 1000.0,
                GoverningMomentXKnM = govMx,
                GoverningMomentYKnM = govMy,
                RequiredAstXMm2 = reqAstX,
                RequiredAstYMm2 = reqAstY,
                RebarCalloutX = calloutX,
                RebarCalloutY = calloutY,
                ProvidedAstXMm2 = provX,
                ProvidedAstYMm2 = provY,
                ConcreteVolumeM3 = concreteVol,
                EstimatedSteelKg = steelKg,
                MaxUtilization = governing?.Utilization ?? 0,
                GoverningCheck = governing?.Name ?? "None",
                OverallOutcome = anyFail ? CheckOutcome.Fail : (anyNotChecked ? CheckOutcome.NotChecked : CheckOutcome.Pass),
                Checks = checks,
                Warnings = warnings,
                Limitations = limitations
            };
        }
    }
}
